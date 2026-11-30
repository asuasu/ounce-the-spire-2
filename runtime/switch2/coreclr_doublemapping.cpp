#include <kaihen.h>
#include <minipal.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

namespace {
struct Mapping {
    Jit jit;
    size_t offset;
    size_t size;
    Mapping *next;
};

struct Mapper {
    Mapping *mappings;
    size_t reserved;
    size_t count;
    // Highest capacity level already reported (index into CapacityLevels).
    int reportedLevel;
};

Mapper g_mapper;
constexpr size_t MaxCodeSize = 512ULL * 1024 * 1024;
// kaiHEN's RO service holds at most this many JIT mappings; each reservation is one.
constexpr size_t MaxMappings = 512;
constexpr unsigned CapacityLevels[] = { 50, 75, 90 };

// Guards g_mapper. CoreCLR changes and maps blocks under its executable-allocator lock,
// but VirtualQuery and the RW-address lookups read the list from any thread.
Mutex g_mapperLock;

struct MapperLock {
    MapperLock() { mutexLock(&g_mapperLock); }
    ~MapperLock() { mutexUnlock(&g_mapperLock); }
};

// Filled under the lock, printed after it is released.
struct CapacityReport {
    unsigned level = 0;
    size_t count = 0;
    size_t reserved = 0;

    void Print() const
    {
        if (level)
            fprintf(stderr, "STS2 JIT: capacity %u%% mappings=%zu/%zu reserved=%zu/%zu MiB\n",
                    level, count, MaxMappings, reserved >> 20, MaxCodeSize >> 20);
    }
};

// Reports each capacity level once per process, the first time either limit reaches it.
void CheckCapacityLocked(CapacityReport *report)
{
    const size_t byCount = g_mapper.count * 100 / MaxMappings;
    const size_t bySize = g_mapper.reserved * 100 / MaxCodeSize;
    const size_t used = byCount > bySize ? byCount : bySize;
    int level = g_mapper.reportedLevel;
    while (level < static_cast<int>(sizeof(CapacityLevels) / sizeof(CapacityLevels[0])) && used >= CapacityLevels[level])
        level++;
    if (level == g_mapper.reportedLevel)
        return;
    g_mapper.reportedLevel = level;
    report->level = CapacityLevels[level - 1];
    report->count = g_mapper.count;
    report->reserved = g_mapper.reserved;
}

// Cumulative cost of the kaiHEN JIT calls, read by switch2_jit_stats() for the stall log.
// Ticks are the CPU's system counter (cntpct_el0).
struct JitStat {
    uint64_t count;
    uint64_t ticks;
    uint64_t bytes;
    uint64_t maxBytes;
};
JitStat g_publishStat;
JitStat g_mapStat;
JitStat g_createStat;
JitStat g_closeStat;

inline uint64_t SystemTick()
{
    uint64_t tick;
    __asm__ __volatile__("mrs %0, cntpct_el0" : "=r"(tick));
    return tick;
}

inline uint64_t SystemTickFrequency()
{
    uint64_t frequency;
    __asm__ __volatile__("mrs %0, cntfrq_el0" : "=r"(frequency));
    return frequency;
}

void RecordStat(JitStat &stat, uint64_t start, uint64_t bytes = 0)
{
    const uint64_t ticks = SystemTick() - start;
    __atomic_fetch_add(&stat.count, 1, __ATOMIC_RELAXED);
    __atomic_fetch_add(&stat.ticks, ticks, __ATOMIC_RELAXED);
    __atomic_fetch_add(&stat.bytes, bytes, __ATOMIC_RELAXED);
    uint64_t seen = __atomic_load_n(&stat.maxBytes, __ATOMIC_RELAXED);
    while (bytes > seen && !__atomic_compare_exchange_n(&stat.maxBytes, &seen, bytes, true, __ATOMIC_RELAXED, __ATOMIC_RELAXED)) {
    }
}

Mapping *FindMapping(void *mapperHandle, const void *address, size_t size)
{
    if (mapperHandle != &g_mapper || !address)
        return nullptr;
    MapperLock lock;

    const uint8_t *start = static_cast<const uint8_t *>(address);
    for (Mapping *mapping = g_mapper.mappings; mapping; mapping = mapping->next) {
        const uint8_t *rx = static_cast<const uint8_t *>(jitGetRxAddr(&mapping->jit));
        const uint8_t *rw = static_cast<const uint8_t *>(jitGetRwAddr(&mapping->jit));
        if ((start >= rx && static_cast<size_t>(start - rx) <= mapping->jit.size &&
             size <= mapping->jit.size - static_cast<size_t>(start - rx)) ||
            (start >= rw && static_cast<size_t>(start - rw) <= mapping->jit.size &&
             size <= mapping->jit.size - static_cast<size_t>(start - rw)))
            return mapping;
    }
    return nullptr;
}
}

bool VMToOSInterface::CreateDoubleMemoryMapper(void **pHandle, size_t *pMaxExecutableCodeSize)
{
    *pHandle = &g_mapper;
    *pMaxExecutableCodeSize = MaxCodeSize;
    return true;
}

void VMToOSInterface::DestroyDoubleMemoryMapper(void *mapperHandle)
{
    if (mapperHandle != &g_mapper)
        return;

    Mapping *mapping;
    {
        MapperLock lock;
        mapping = g_mapper.mappings;
        g_mapper.mappings = nullptr;
        g_mapper.reserved = 0;
        g_mapper.count = 0;
    }
    while (mapping) {
        Mapping *next = mapping->next;
        jitClose(&mapping->jit);
        free(mapping);
        mapping = next;
    }
}

void *VMToOSInterface::ReserveDoubleMappedMemory(void *mapperHandle, size_t offset, size_t size,
                                                  const void *rangeStart, const void *rangeEnd)
{
    if (mapperHandle != &g_mapper)
        return nullptr;
    {
        MapperLock lock;
        if (size > MaxCodeSize - g_mapper.reserved)
            return nullptr;
    }

    CapacityReport capacity;
    Mapping *mapping = static_cast<Mapping *>(calloc(1, sizeof(*mapping)));
    if (!mapping)
        return nullptr;
    const uint64_t createStart = SystemTick();
    Result createResult = jitCreate(&mapping->jit, size);
    RecordStat(g_createStat, createStart, size);
    if (R_FAILED(createResult)) {
        size_t count;
        size_t reserved;
        {
            MapperLock lock;
            count = g_mapper.count;
            reserved = g_mapper.reserved;
        }
        fprintf(stderr, "STS2 JIT: jitCreate size=%zu failed rc=0x%08x mappings=%zu/%zu reserved=%zu MiB\n",
                size, createResult, count, MaxMappings, reserved >> 20);
        free(mapping);
        return nullptr;
    }
    uint8_t *rx = static_cast<uint8_t *>(jitGetRxAddr(&mapping->jit));
    bool inRange = !rangeStart && !rangeEnd;
    if (!inRange && rangeStart == rangeEnd) {
        inRange = rx == rangeStart;
    } else if (!inRange) {
        const uint8_t *start = static_cast<const uint8_t *>(rangeStart);
        const uint8_t *end = static_cast<const uint8_t *>(rangeEnd);
        inRange = (!start || rx >= start) && (!end || rx + size <= end);
    }
    if (!inRange) {
        jitClose(&mapping->jit);
        free(mapping);
        return nullptr;
    }

    mapping->offset = offset;
    mapping->size = size;
    {
        MapperLock lock;
        mapping->next = g_mapper.mappings;
        g_mapper.mappings = mapping;
        g_mapper.reserved += mapping->jit.size;
        g_mapper.count++;
        CheckCapacityLocked(&capacity);
    }
    capacity.Print();
    return rx;
}

void *VMToOSInterface::CommitDoubleMappedMemory(void *pStart, size_t size, bool isExecutable)
{
    (void)isExecutable;
    return pStart;
}

bool VMToOSInterface::ReleaseDoubleMappedMemory(void *mapperHandle, void *pStart, size_t offset, size_t size)
{
    if (mapperHandle != &g_mapper)
        return false;

    Mapping *found = nullptr;
    {
        MapperLock lock;
        Mapping **link = &g_mapper.mappings;
        while (*link) {
            Mapping *mapping = *link;
            if (jitGetRxAddr(&mapping->jit) == pStart && mapping->offset == offset && mapping->size == size) {
                *link = mapping->next;
                g_mapper.reserved -= mapping->jit.size;
                g_mapper.count--;
                found = mapping;
                break;
            }
            link = &mapping->next;
        }
    }
    if (!found)
        return false;
    const uint64_t closeStart = SystemTick();
    const Result rc = jitClose(&found->jit);
    RecordStat(g_closeStat, closeStart, size);
    free(found);
    return R_SUCCEEDED(rc);
}

void *VMToOSInterface::GetRWMapping(void *mapperHandle, void *pStart, size_t offset, size_t size)
{
    const uint64_t start = SystemTick();
    struct Recorder {
        uint64_t start;
        size_t size;
        ~Recorder() { RecordStat(g_mapStat, start, size); }
    } recorder{start, size};
    Mapping *mapping = FindMapping(mapperHandle, pStart, size);
    if (!mapping || mapping->offset > offset || offset - mapping->offset > mapping->jit.size)
        return nullptr;
    if (R_FAILED(jitTransitionToWritable(&mapping->jit)))
        return nullptr;

    uint8_t *rx = static_cast<uint8_t *>(jitGetRxAddr(&mapping->jit));
    uint8_t *rw = static_cast<uint8_t *>(jitGetRwAddr(&mapping->jit));
    void *result = rw + (static_cast<uint8_t *>(pStart) - rx);
    return result;
}

bool VMToOSInterface::ReleaseRWMapping(void *pStart, size_t size)
{
    const uint64_t start = SystemTick();
    struct Recorder {
        uint64_t start;
        size_t size;
        ~Recorder() { RecordStat(g_publishStat, start, size); }
    } recorder{start, size};
    Mapping *mapping = FindMapping(&g_mapper, pStart, size);
    if (!mapping)
        return false;

    uint8_t *rw = static_cast<uint8_t *>(jitGetRwAddr(&mapping->jit));
    const KaihenJitRange range = {
        static_cast<u64>(static_cast<uint8_t *>(pStart) - rw),
        size,
    };
    Result rc = kaihenJitPublishRanges(&mapping->jit, &range, 1);
    if (R_FAILED(rc))
        fprintf(stderr, "STS2 JIT: publish rw=%p size=%zu rc=0x%08x\n", pStart, size, rc);
    return R_SUCCEEDED(rc);
}

extern "C" void *switch2_get_jit_rw_address(const void *address)
{
    const uint8_t *start = static_cast<const uint8_t *>(address);
    MapperLock lock;
    for (Mapping *mapping = g_mapper.mappings; mapping; mapping = mapping->next) {
        const uint8_t *rx = static_cast<const uint8_t *>(jitGetRxAddr(&mapping->jit));
        const uint8_t *rw = static_cast<const uint8_t *>(jitGetRwAddr(&mapping->jit));
        if (start >= rx && static_cast<size_t>(start - rx) < mapping->jit.size) {
            return const_cast<uint8_t *>(rw) + (start - rx);
        }
    }
    return nullptr;
}

extern "C" int switch2_query_jit_mapping(const void *address, void **base, size_t *length)
{
    const uint8_t *start = static_cast<const uint8_t *>(address);
    MapperLock lock;
    for (Mapping *mapping = g_mapper.mappings; mapping; mapping = mapping->next) {
        const uint8_t *rx = static_cast<const uint8_t *>(jitGetRxAddr(&mapping->jit));
        if (start >= rx && static_cast<size_t>(start - rx) < mapping->jit.size) {
            *base = const_cast<uint8_t *>(rx);
            *length = mapping->jit.size;
            return 1;
        }
    }
    return 0;
}

// Fills out[0..count) with cumulative kaiHEN JIT costs since start:
//   0 tick frequency (Hz)
//   1..4  publish (ReleaseRWMapping: RO copy of staged bytes, cache maintenance): count, ticks, bytes, largest
//   5..8  map (GetRWMapping): count, ticks, bytes, largest
//   9..12 create (jitCreate of a new reservation): count, ticks, bytes, largest
//   13..16 close (jitClose): count, ticks, bytes, largest
//   17 live mappings
// Returns the number of values written.
extern "C" int switch2_jit_stats(uint64_t *out, int count)
{
    const JitStat *stats[] = { &g_publishStat, &g_mapStat, &g_createStat, &g_closeStat };
    uint64_t values[18];
    values[0] = SystemTickFrequency();
    for (int i = 0; i < 4; i++) {
        values[1 + i * 4] = __atomic_load_n(&stats[i]->count, __ATOMIC_RELAXED);
        values[2 + i * 4] = __atomic_load_n(&stats[i]->ticks, __ATOMIC_RELAXED);
        values[3 + i * 4] = __atomic_load_n(&stats[i]->bytes, __ATOMIC_RELAXED);
        values[4 + i * 4] = __atomic_load_n(&stats[i]->maxBytes, __ATOMIC_RELAXED);
    }
    {
        MapperLock lock;
        values[17] = g_mapper.count;
    }
    int written = 0;
    for (; out && written < count && written < 18; written++)
        out[written] = values[written];
    return written;
}

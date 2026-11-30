typedef struct CoreClrMapping {
    void *allocation;
    void *backing;
    void *address;
    size_t length;
    bool service_mapped;
    struct CoreClrMapping *next;
} CoreClrMapping;

static CoreClrMapping *coreclr_mappings;
static Mutex coreclr_mappings_lock;

static CoreClrMapping *coreclr_find_mapping(void *address, size_t length)
{
    const uintptr_t start = (uintptr_t)address;
    for (CoreClrMapping *mapping = coreclr_mappings; mapping; mapping = mapping->next) {
        const uintptr_t base = (uintptr_t)mapping->address;
        if (start >= base && start - base <= mapping->length && length <= mapping->length - (start - base))
            return mapping;
    }
    return NULL;
}

void *mmap(void *address, size_t length, int protection, int flags, int fd, off_t offset)
{
    (void)protection;
    if (!length) {
        errno = EINVAL;
        return MAP_FAILED;
    }

    mutexLock(&coreclr_mappings_lock);
    if (flags & MAP_FIXED) {
        CoreClrMapping *mapping = coreclr_find_mapping(address, length);
        if (!mapping) {
            mutexUnlock(&coreclr_mappings_lock);
            errno = ENOMEM;
            return MAP_FAILED;
        }
        if (!(flags & MAP_ANONYMOUS)) {
            ssize_t result = pread(fd, address, length, offset);
            if (result < 0) {
                mutexUnlock(&coreclr_mappings_lock);
                return MAP_FAILED;
            }
        } else {
            // A fixed anonymous map replaces the pages with zero-filled ones (Linux semantics).
            // The GC (GCToOSInterface::VirtualDecommit) and the PAL (VirtualFree MEM_DECOMMIT)
            // decommit this way, and both rely on recommitted pages reading as zero: the GC
            // hands out memory above a region's "used" mark without clearing it. Our memory is
            // always backed and commit (mprotect) is a no-op, so without this a recommitted page
            // still held old objects, and a new object or array there (e.g. a ConcurrentDictionary
            // bucket array on a reused large-object region) started with stale references.
            memset(address, 0, length);
        }
        mutexUnlock(&coreclr_mappings_lock);
        return address;
    }

    if (address) {
        CoreClrMapping *mapping = calloc(1, sizeof(*mapping));
        if (!mapping) {
            mutexUnlock(&coreclr_mappings_lock);
            return MAP_FAILED;
        }
        uint8_t *allocation = malloc(length + 4095);
        if (!allocation) {
            free(mapping);
            mutexUnlock(&coreclr_mappings_lock);
            return MAP_FAILED;
        }
        void *backing = (void *)(((uintptr_t)allocation + 4095) & ~(uintptr_t)4095);
        memset(backing, 0, length);
        Result rc = svcMapMemory(address, backing, length);
        if (R_FAILED(rc)) {
            fprintf(stderr, "STS2 mmap: fixed map address=%p length=%zu rc=0x%08x\n", address, length, rc);
            free(allocation);
            free(mapping);
            mutexUnlock(&coreclr_mappings_lock);
            errno = ENOMEM;
            return MAP_FAILED;
        }
        if (!(flags & MAP_ANONYMOUS)) {
            ssize_t result = pread(fd, address, length, offset);
            if (result < 0) {
                svcUnmapMemory(address, backing, length);
                free(allocation);
                free(mapping);
                mutexUnlock(&coreclr_mappings_lock);
                return MAP_FAILED;
            }
        }
        mapping->allocation = allocation;
        mapping->backing = backing;
        mapping->address = address;
        mapping->length = length;
        mapping->service_mapped = true;
        mapping->next = coreclr_mappings;
        coreclr_mappings = mapping;
        mutexUnlock(&coreclr_mappings_lock);
        return address;
    }

    CoreClrMapping *mapping = calloc(1, sizeof(*mapping));
    if (!mapping) {
        mutexUnlock(&coreclr_mappings_lock);
        return MAP_FAILED;
    }
    uint8_t *allocation = malloc(length + 4095);
    if (!allocation) {
        free(mapping);
        mutexUnlock(&coreclr_mappings_lock);
        return MAP_FAILED;
    }
    void *mapped = (void *)(((uintptr_t)allocation + 4095) & ~(uintptr_t)4095);
    memset(mapped, 0, length);
    if (!(flags & MAP_ANONYMOUS)) {
        ssize_t result = pread(fd, mapped, length, offset);
        if (result < 0) {
            free(allocation);
            free(mapping);
            mutexUnlock(&coreclr_mappings_lock);
            return MAP_FAILED;
        }
    }
    mapping->allocation = allocation;
    mapping->backing = mapped;
    mapping->address = mapped;
    mapping->length = length;
    mapping->next = coreclr_mappings;
    coreclr_mappings = mapping;
    mutexUnlock(&coreclr_mappings_lock);
    return mapped;
}

int munmap(void *address, size_t length)
{
    mutexLock(&coreclr_mappings_lock);
    CoreClrMapping **link = &coreclr_mappings;
    while (*link) {
        CoreClrMapping *mapping = *link;
        if (mapping->address == address && mapping->length == length) {
            *link = mapping->next;
            if (mapping->service_mapped) {
                Result rc = svcUnmapMemory(mapping->address, mapping->backing, mapping->length);
                if (R_FAILED(rc))
                    fprintf(stderr, "STS2 mmap: fixed unmap address=%p length=%zu rc=0x%08x\n", mapping->address, mapping->length, rc);
            }
            free(mapping->allocation);
            free(mapping);
            mutexUnlock(&coreclr_mappings_lock);
            return 0;
        }
        link = &mapping->next;
    }
    mutexUnlock(&coreclr_mappings_lock);
    return 0;
}

int mprotect(void *address, size_t length, int protection)
{
    (void)address;
    (void)length;
    (void)protection;
    return 0;
}

int madvise(void *address, size_t length, int advice)
{
    (void)address;
    (void)length;
    (void)advice;
    return 0;
}

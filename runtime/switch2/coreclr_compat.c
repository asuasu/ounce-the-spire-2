#undef read
#undef write
#undef close
#undef poll

#include <errno.h>
#include <fcntl.h>
#include <dlfcn.h>
#include <link.h>
#include <math.h>
#include <pthread.h>
#include <stdbool.h>
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/mman.h>
#include <sys/types.h>
#include <unistd.h>
#include <switch.h>
#include <sys/resource.h>
#include <syslog.h>
#include <string.h>
#include <poll.h>
#include <sys/file.h>
#include <sys/stat.h>
#include <sys/wait.h>

#include "coreclr_compat.h"

static bool switch2_coreclr_trace_enabled = false;

void switch2_coreclr_set_trace(int enabled)
{
    switch2_coreclr_trace_enabled = enabled != 0;
}

int switch2_coreclr_trace(FILE *stream, const char *format, ...)
{
    if (!switch2_coreclr_trace_enabled)
        return 0;
    va_list arguments;
    va_start(arguments, format);
    int result = vfprintf(stream, format, arguments);
    va_end(arguments);
    fflush(stream);
    return result;
}

static pthread_key_t s_coreclr_tls_key;
static pthread_once_t s_coreclr_tls_once = PTHREAD_ONCE_INIT;
static int s_coreclr_tls_key_result = -1;
static Switch2CoreClrTlsDestructor s_coreclr_tls_destructors[SWITCH2_CORECLR_TLS_SLOT_COUNT];

void switch2_coreclr_tls_set_destructor(Switch2CoreClrTlsSlot slot, Switch2CoreClrTlsDestructor destructor)
{
    if (slot < 0 || slot >= SWITCH2_CORECLR_TLS_SLOT_COUNT)
        abort();
    s_coreclr_tls_destructors[slot] = destructor;
}

static void switch2_coreclr_tls_destroy(void *value)
{
    void **slots = value;
    if (!slots)
        return;

    if (pthread_setspecific(s_coreclr_tls_key, slots) != 0)
        abort();
    // The runtime's thread shutdown runs first, as the thread_local destruction monitor
    // does on Linux: it still uses the other slots (EventPipe holder, exception state).
    const int first = SWITCH2_CORECLR_TLS_DESTRUCTION_MONITOR;
    if (slots[first] && s_coreclr_tls_destructors[first]) {
        s_coreclr_tls_destructors[first](slots[first]);
        slots[first] = NULL;
    }
    for (int i = 0; i < SWITCH2_CORECLR_TLS_SLOT_COUNT; i++) {
        if (slots[i] && s_coreclr_tls_destructors[i]) {
            s_coreclr_tls_destructors[i](slots[i]);
            slots[i] = NULL;
        }
    }

    for (int i = 0; i < SWITCH2_CORECLR_TLS_SLOT_COUNT; i++) {
        switch (i) {
        case SWITCH2_CORECLR_TLS_PENDING_TYPE_LOAD:
        case SWITCH2_CORECLR_TLS_LOAD_LEVEL_LIMITER:
        case SWITCH2_CORECLR_TLS_NATIVE_EXCEPTION_HOLDER:
        case SWITCH2_CORECLR_TLS_JIT:
        case SWITCH2_CORECLR_TLS_STACKING_ALLOCATOR:
        case SWITCH2_CORECLR_TLS_STRESS_LOG:
            continue;
        default:
            free(slots[i]);
        }
    }
    pthread_setspecific(s_coreclr_tls_key, NULL);
    free(slots);
}

static void switch2_coreclr_tls_make_key(void)
{
    s_coreclr_tls_key_result = pthread_key_create(&s_coreclr_tls_key, switch2_coreclr_tls_destroy);
}

unsigned int switch2_coreclr_tls_initialize(void)
{
    pthread_once(&s_coreclr_tls_once, switch2_coreclr_tls_make_key);
    if (s_coreclr_tls_key_result != 0)
        abort();
    return (unsigned int)s_coreclr_tls_key;
}

void **switch2_coreclr_tls_slot(Switch2CoreClrTlsSlot slot)
{
    if (slot < 0 || slot >= SWITCH2_CORECLR_TLS_SLOT_COUNT)
        abort();

    pthread_once(&s_coreclr_tls_once, switch2_coreclr_tls_make_key);
    if (s_coreclr_tls_key_result != 0) {
        fprintf(stderr, "STS2 TLS: shared key creation failed rc=%d\n", s_coreclr_tls_key_result);
        abort();
    }

    void **slots = pthread_getspecific(s_coreclr_tls_key);
    if (!slots) {
        slots = calloc(SWITCH2_CORECLR_TLS_SLOT_COUNT, sizeof(*slots));
        if (!slots || pthread_setspecific(s_coreclr_tls_key, slots) != 0)
            abort();
    }
    return &slots[slot];
}

ssize_t getline(char **lineptr, size_t *n, FILE *stream)
{
    if (!lineptr || !n || !stream) {
        errno = EINVAL;
        return -1;
    }

    if (!*lineptr || *n == 0) {
        *n = 128;
        *lineptr = malloc(*n);
        if (!*lineptr) {
            *n = 0;
            return -1;
        }
    }

    size_t length = 0;
    int c;
    while ((c = fgetc(stream)) != EOF) {
        if (length + 1 >= *n) {
            size_t capacity = *n * 2;
            char *buffer = realloc(*lineptr, capacity);
            if (!buffer)
                return -1;
            *lineptr = buffer;
            *n = capacity;
        }
        (*lineptr)[length++] = (char)c;
        if (c == '\n')
            break;
    }

    if (length == 0)
        return -1;

    (*lineptr)[length] = '\0';
    return (ssize_t)length;
}

void *dlopen(const char *filename, int flags)
{
    (void)flags;
    return filename ? NULL : (void *)1;
}

int dlclose(void *handle)
{
    (void)handle;
    return 0;
}

void *dlsym(void *handle, const char *symbol)
{
    (void)handle;
    (void)symbol;
    return NULL;
}

int dladdr(const void *address, Dl_info *info)
{
    (void)address;
    if (!info)
        return 0;
    info->dli_fname = "romfs:/managed/ManagedSmoke.dll";
    info->dli_fbase = NULL;
    info->dli_sname = NULL;
    info->dli_saddr = NULL;
    return 1;
}

char *dlerror(void)
{
    static char message[] = "dynamic loading is unavailable on Switch 2";
    return message;
}

void openlog(const char *ident, int option, int facility)
{
    (void)ident;
    (void)option;
    (void)facility;
}

void closelog(void)
{
}

void syslog(int priority, const char *format, ...)
{
    (void)priority;
    (void)format;
}

int getrlimit(int resource, struct rlimit *limit)
{
    if (limit && resource == RLIMIT_STACK) {
        limit->rlim_cur = 8 * 1024 * 1024;
        limit->rlim_max = 8 * 1024 * 1024;
        return 0;
    }
    errno = ENOSYS;
    return -1;
}

int setrlimit(int resource, const struct rlimit *limit)
{
    (void)resource;
    (void)limit;
    errno = ENOSYS;
    return -1;
}

int pthread_getattr_np(pthread_t thread, pthread_attr_t *attr)
{
    // Only the calling thread's stack is known here (PAL only asks about itself).
    // Report other threads as unsupported rather than describing the wrong stack.
    if (!pthread_equal(thread, pthread_self()))
        return ENOTSUP;
    Thread *native = threadGetSelf();
    if (!native || !native->stack_mirror || !native->stack_sz)
        return ENOSYS;
    int result = pthread_attr_init(attr);
    if (result != 0)
        return result;
    return pthread_attr_setstack(attr, native->stack_mirror, native->stack_sz);
}

int pthread_getschedparam(pthread_t thread, int *policy, struct sched_param *param)
{
    (void)thread;
    if (policy)
        *policy = SCHED_OTHER;
    if (param)
        param->sched_priority = 0;
    return 0;
}

int pthread_setschedparam(pthread_t thread, int policy, const struct sched_param *param)
{
    (void)thread;
    (void)policy;
    (void)param;
    return 0;
}

int sched_get_priority_max(int policy)
{
    (void)policy;
    errno = ENOSYS;
    return -1;
}

int sched_get_priority_min(int policy)
{
    (void)policy;
    errno = ENOSYS;
    return -1;
}

int sigaction(int signal, const struct sigaction *action, struct sigaction *old_action)
{
    (void)signal;
    (void)action;
    (void)old_action;
    return 0;
}

int sigprocmask(int operation, const sigset_t *set, sigset_t *old_set)
{
    (void)operation;
    (void)set;
    (void)old_set;
    return 0;
}

int pthread_sigmask(int operation, const sigset_t *set, sigset_t *old_set)
{
    (void)operation;
    (void)set;
    (void)old_set;
    return 0;
}

int sigsuspend(const sigset_t *set)
{
    (void)set;
    errno = ENOSYS;
    return -1;
}

int flock(int fd, int operation)
{
    (void)fd;
    (void)operation;
    return 0;
}

pid_t waitpid(pid_t pid, int *status, int options)
{
    (void)pid;
    (void)status;
    (void)options;
    errno = ECHILD;
    return -1;
}

pid_t getsid(pid_t pid)
{
    return pid == 0 ? getpid() : pid;
}

int sigaltstack(const stack_t *stack, stack_t *old_stack)
{
    (void)stack;
    if (old_stack)
        memset(old_stack, 0, sizeof(*old_stack));
    return 0;
}

int pthread_kill(pthread_t thread, int signal)
{
    (void)thread;
    (void)signal;
    return 0;
}

int getpagesize(void)
{
    return 4096;
}

uid_t geteuid(void)
{
    return 0;
}

gid_t getegid(void)
{
    return 0;
}

int mkfifo(const char *path, mode_t mode)
{
    (void)path;
    (void)mode;
    errno = ENOSYS;
    return -1;
}

ssize_t switch2_read(int fd, void *buffer, size_t count);

ssize_t pread(int fd, void *buffer, size_t count, off_t offset)
{
    off_t saved = lseek(fd, 0, SEEK_CUR);
    if (saved < 0 || lseek(fd, offset, SEEK_SET) < 0)
        return -1;
    ssize_t result = switch2_read(fd, buffer, count);
    int saved_errno = errno;
    lseek(fd, saved, SEEK_SET);
    errno = saved_errno;
    return result;
}

// The kernel thread ID: unique for the life of the process and small enough for the
// 32-bit IDs PAL hands out. pthread_self() is the address of a record that is freed
// when a detached thread is reaped and then reused for the next thread.
static __thread size_t s_native_thread_id;

size_t switch2_get_native_thread_id(void)
{
    size_t id = s_native_thread_id;
    if (id == 0) {
        u64 kernel_id = 0;
        if (R_SUCCEEDED(svcGetThreadId(&kernel_id, CUR_THREAD_HANDLE)) && kernel_id != 0)
            id = (size_t)kernel_id;
        else
            id = (size_t)pthread_self();
        s_native_thread_id = id;
    }
    return id;
}

void sincos(double x, double *sin_value, double *cos_value)
{
    *sin_value = sin(x);
    *cos_value = cos(x);
}

void sincosf(float x, float *sin_value, float *cos_value)
{
    *sin_value = sinf(x);
    *cos_value = cosf(x);
}

int asprintf(char **strp, const char *format, ...)
{
    va_list args;
    va_start(args, format);
    va_list copy;
    va_copy(copy, args);
    int length = vsnprintf(NULL, 0, format, copy);
    va_end(copy);
    if (length < 0) {
        va_end(args);
        return -1;
    }

    char *buffer = malloc((size_t)length + 1);
    if (!buffer) {
        va_end(args);
        return -1;
    }
    int result = vsnprintf(buffer, (size_t)length + 1, format, args);
    va_end(args);
    if (result < 0) {
        free(buffer);
        return -1;
    }
    *strp = buffer;
    return result;
}

int dl_iterate_phdr(int (*callback)(struct dl_phdr_info *, size_t, void *), void *data)
{
    extern char _start;
    extern char __rodata_start;
    extern char __relro_start;
    extern char __end__;
    extern char __eh_frame_hdr_start;
    extern char __eh_frame_hdr_end;

    uintptr_t base = (uintptr_t)&_start;
    ElfW(Phdr) phdrs[4];
    memset(phdrs, 0, sizeof(phdrs));

    phdrs[0].p_type = PT_LOAD;
    phdrs[0].p_flags = PF_R | PF_X;
    phdrs[0].p_vaddr = 0;
    phdrs[0].p_filesz = (uintptr_t)&__rodata_start - base;
    phdrs[0].p_memsz = phdrs[0].p_filesz;
    phdrs[0].p_align = 0x1000;

    phdrs[1].p_type = PT_LOAD;
    phdrs[1].p_flags = PF_R;
    phdrs[1].p_vaddr = (uintptr_t)&__rodata_start - base;
    phdrs[1].p_filesz = (uintptr_t)&__relro_start - (uintptr_t)&__rodata_start;
    phdrs[1].p_memsz = phdrs[1].p_filesz;
    phdrs[1].p_align = 0x1000;

    phdrs[2].p_type = PT_LOAD;
    phdrs[2].p_flags = PF_R | PF_W;
    phdrs[2].p_vaddr = (uintptr_t)&__relro_start - base;
    phdrs[2].p_filesz = (uintptr_t)&__end__ - (uintptr_t)&__relro_start;
    phdrs[2].p_memsz = phdrs[2].p_filesz;
    phdrs[2].p_align = 0x1000;

    phdrs[3].p_type = PT_GNU_EH_FRAME;
    phdrs[3].p_flags = PF_R;
    phdrs[3].p_vaddr = (uintptr_t)&__eh_frame_hdr_start - base;
    phdrs[3].p_filesz = (uintptr_t)&__eh_frame_hdr_end - (uintptr_t)&__eh_frame_hdr_start;
    phdrs[3].p_memsz = phdrs[3].p_filesz;
    phdrs[3].p_align = 8;

    struct dl_phdr_info info;
    memset(&info, 0, sizeof(info));
    info.dlpi_addr = base;
    info.dlpi_name = "sts2.nro";
    info.dlpi_phdr = phdrs;
    info.dlpi_phnum = sizeof(phdrs) / sizeof(phdrs[0]);
    return callback(&info, sizeof(info), data);
}

int posix_madvise(void *address, size_t length, int advice)
{
    (void)address;
    (void)length;
    (void)advice;
    return 0;
}

long sysconf(int name)
{
#ifdef _SC_NPROCESSORS_CONF
    if (name == _SC_NPROCESSORS_CONF)
        return 4;
#endif
#ifdef _SC_NPROCESSORS_ONLN
    if (name == _SC_NPROCESSORS_ONLN)
        return 4;
#endif
#ifdef _SC_PHYS_PAGES
    if (name == _SC_PHYS_PAGES)
        return 8LL * 1024 * 1024 * 1024 / 4096;
#endif
#ifdef _SC_AVPHYS_PAGES
    if (name == _SC_AVPHYS_PAGES)
        return 8LL * 1024 * 1024 * 1024 / 4096;
#endif
#ifdef _SC_PAGE_SIZE
    if (name == _SC_PAGE_SIZE)
        return 4096;
#endif
#ifdef _SC_PAGESIZE
    if (name == _SC_PAGESIZE)
        return 4096;
#endif
    errno = ENOSYS;
    return -1;
}

int mlock(const void *address, size_t length)
{
    (void)address;
    (void)length;
    return 0;
}

int munlock(const void *address, size_t length)
{
    (void)address;
    (void)length;
    return 0;
}

// Nothing to write back, but libunwind's address validator relies on msync failing with
// ENOMEM for unmapped memory before it reads the address, so report that honestly.
int msync(void *address, size_t length, int flags)
{
    (void)flags;
    uintptr_t at = (uintptr_t)address & ~(uintptr_t)0xFFF;
    const uintptr_t end = (uintptr_t)address + (length ? length : 1);
    while (at < end) {
        MemoryInfo info;
        u32 page_info;
        if (R_FAILED(svcQueryMemory(&info, &page_info, at)) || info.type == MemType_Unmapped ||
                !(info.perm & Perm_R) || info.addr + info.size <= at) {
            errno = ENOMEM;
            return -1;
        }
        at = (uintptr_t)(info.addr + info.size);
    }
    return 0;
}

#include "coreclr_mmap.inc"
#include "coreclr_pipes.inc"

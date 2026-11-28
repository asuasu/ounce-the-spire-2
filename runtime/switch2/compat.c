#include <dlfcn.h>
#include <errno.h>
#include <glib.h>
#include <pthread.h>
#include <stdarg.h>
#include <sys/resource.h>
#include <syslog.h>
#include <switch.h>
#include <unistd.h>

void *dlopen(const char *filename, int flags)
{
    (void)filename;
    (void)flags;
    return 0;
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
    return 0;
}

int dladdr(const void *address, Dl_info *info)
{
    (void)address;
    (void)info;
    return 0;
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
    if (resource == RLIMIT_STACK && limit) {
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

void mono_threads_platform_get_stack_bounds(guint8 **staddr, size_t *stsize)
{
    Thread *thread = threadGetSelf();
    if (thread) {
        *staddr = thread->stack_mirror;
        *stsize = thread->stack_sz;
    } else {
        *staddr = NULL;
        *stsize = 0;
    }
}

guint64 mono_native_thread_os_id_get(void)
{
    u64 id = 0;
    if (R_FAILED(svcGetThreadId(&id, threadGetCurHandle())))
        return (guint64)threadGetCurHandle();
    return id;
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

void mono_setmmapjit(int flag)
{
    (void)flag;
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

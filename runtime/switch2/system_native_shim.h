#pragma once

#include <errno.h>
#include <fcntl.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <sys/file.h>
#include <sys/stat.h>
#include <sys/time.h>
#include <unistd.h>
#include <switch.h>

#ifdef __cplusplus
extern "C" const void *CompressionResolveDllImport(const char *name);
#endif

#ifdef __cplusplus
namespace switch2_pal {
#endif
#include "../../work/dotnet-runtime/src/native/libs/Common/pal_error_common.h"
#ifdef __cplusplus
}
#endif

#ifndef SWITCH2_WORKING_DIRECTORY
#define SWITCH2_WORKING_DIRECTORY "romfs:/managed"
#endif

static int32_t switch2_system_native_return_zero(void)
{
    return 0;
}

static int32_t switch2_system_native_return_one(void)
{
    return 1;
}

static void switch2_system_native_set_errno(int32_t error_code)
{
    errno = error_code;
}

static int32_t switch2_system_native_get_errno(void)
{
    return errno;
}

static intptr_t switch2_system_native_dup(intptr_t oldfd)
{
    return (intptr_t)dup((int)oldfd);
}

static int32_t switch2_system_native_convert_error(int32_t error_code)
{
#ifdef __cplusplus
    return switch2_pal::ConvertErrorPlatformToPal(error_code);
#else
    return ConvertErrorPlatformToPal(error_code);
#endif
}

static void *switch2_system_native_pseudo_handle(void)
{
    return (void *)1;
}

static int32_t switch2_system_native_initialize_terminal(void)
{
    return 1;
}

static int32_t switch2_system_native_is_a_tty(intptr_t fd)
{
    (void)fd;
    return 0;
}

static const char *switch2_system_native_strerror(int32_t error_code)
{
    return strerror(error_code);
}

static void *switch2_system_native_load_library(const char *name)
{
    (void)name;
    return (void *)1;
}

static void switch2_system_native_free_library(void *handle)
{
    (void)handle;
}

static void *switch2_system_native_get_load_library_error(void)
{
    return NULL;
}

typedef struct {
    int32_t flags;
    int32_t mode;
    uint32_t uid;
    uint32_t gid;
    int64_t size;
    int64_t atime;
    int64_t atime_nsec;
    int64_t mtime;
    int64_t mtime_nsec;
    int64_t ctime;
    int64_t ctime_nsec;
    int64_t birth_time;
    int64_t birth_time_nsec;
    int64_t dev;
    int64_t rdev;
    int64_t ino;
    uint32_t user_flags;
} Switch2FileStatus;

static void switch2_system_native_convert_file_status(const struct stat *source, Switch2FileStatus *output)
{
    memset(output, 0, sizeof(*output));
    output->mode = (int32_t)source->st_mode;
    output->uid = source->st_uid;
    output->gid = source->st_gid;
    output->size = source->st_size;
    output->atime = source->st_atime;
    output->mtime = source->st_mtime;
    output->ctime = source->st_ctime;
    output->dev = (int64_t)source->st_dev;
    output->rdev = (int64_t)source->st_rdev;
    output->ino = (int64_t)source->st_ino;
}

static int32_t switch2_system_native_stat(const char *path, Switch2FileStatus *output)
{
    struct stat result;
    int status = stat(path, &result);
    if (status == 0)
        switch2_system_native_convert_file_status(&result, output);
    return status;
}

static int32_t switch2_system_native_lstat(const char *path, Switch2FileStatus *output)
{
    struct stat result;
    int status = lstat(path, &result);
    if (status == 0)
        switch2_system_native_convert_file_status(&result, output);
    return status;
}

static int32_t switch2_system_native_fstat(intptr_t fd, Switch2FileStatus *output)
{
    struct stat result;
    int status = fstat((int)fd, &result);
    if (status == 0)
        switch2_system_native_convert_file_status(&result, output);
    return status;
}

static intptr_t switch2_system_native_open(const char *path, int32_t flags, int32_t mode)
{
    int32_t native_flags = flags & 0x000f;
#ifdef O_CLOEXEC
    if (flags & 0x0010)
        native_flags |= O_CLOEXEC;
#endif
    if (flags & 0x0020)
        native_flags |= O_CREAT;
    if (flags & 0x0040)
        native_flags |= O_EXCL;
    if (flags & 0x0080)
        native_flags |= O_TRUNC;
    if (flags & 0x0100)
        native_flags |= O_SYNC;
#ifdef O_NOFOLLOW
    if (flags & 0x0200)
        native_flags |= O_NOFOLLOW;
#endif
    return (intptr_t)open(path, native_flags, (mode_t)mode);
}

static int32_t switch2_system_native_close(intptr_t fd)
{
    return close((int)fd);
}

static uint32_t switch2_system_native_get_file_system_type(intptr_t fd)
{
    (void)fd;
    return 19780;
}

static int32_t switch2_system_native_fsync(intptr_t fd)
{
    return fsync((int)fd);
}

static int32_t switch2_system_native_unlink(const char *path)
{
    return unlink(path);
}

static int32_t switch2_system_native_flock(intptr_t fd, int32_t operation)
{
    return flock((int)fd, operation);
}

static int32_t switch2_system_native_ftruncate(intptr_t fd, int64_t length)
{
    return ftruncate((int)fd, (off_t)length);
}

static int64_t switch2_system_native_lseek(intptr_t fd, int64_t offset, int32_t whence)
{
    return (int64_t)lseek((int)fd, (off_t)offset, whence);
}

static int32_t switch2_system_native_read(intptr_t fd, void *buffer, int32_t buffer_size)
{
    return (int32_t)read((int)fd, buffer, (size_t)buffer_size);
}

static int32_t switch2_system_native_write(intptr_t fd, const void *buffer, int32_t buffer_size)
{
    return (int32_t)write((int)fd, buffer, (size_t)buffer_size);
}

static int32_t switch2_system_native_pread(intptr_t fd, void *buffer, int32_t buffer_size, int64_t file_offset)
{
    return (int32_t)pread((int)fd, buffer, (size_t)buffer_size, (off_t)file_offset);
}

static int32_t switch2_system_native_pwrite(intptr_t fd, const void *buffer, int32_t buffer_size, int64_t file_offset)
{
    static pthread_mutex_t mutex = PTHREAD_MUTEX_INITIALIZER;
    pthread_mutex_lock(&mutex);
    off_t current_offset = lseek((int)fd, 0, SEEK_CUR);
    if (current_offset < 0 || lseek((int)fd, (off_t)file_offset, SEEK_SET) < 0) {
        pthread_mutex_unlock(&mutex);
        return -1;
    }
    int32_t result = (int32_t)write((int)fd, buffer, (size_t)buffer_size);
    int saved_errno = errno;
    lseek((int)fd, current_offset, SEEK_SET);
    errno = saved_errno;
    pthread_mutex_unlock(&mutex);
    return result;
}

static void switch2_globalization_noop(void)
{
}

static int32_t switch2_globalization_is_predefined_locale(const uint16_t *locale_name)
{
    (void)locale_name;
    return 1;
}

static int32_t switch2_globalization_set_ascii(uint16_t *value, int32_t value_length, const char *text)
{
    if (!value || value_length <= 0)
        return 0;
    int32_t index = 0;
    while (text[index] && index + 1 < value_length) {
        value[index] = (uint16_t)text[index];
        index++;
    }
    value[index] = 0;
    return 1;
}

static int32_t switch2_globalization_get_locale_name(const uint16_t *locale_name, uint16_t *value, int32_t value_length)
{
    if (!value || value_length <= 0)
        return 0;
    if (!locale_name || !locale_name[0])
        return switch2_globalization_set_ascii(value, value_length, "en_US");
    int32_t index = 0;
    while (locale_name[index] && index + 1 < value_length) {
        uint16_t c = locale_name[index];
        value[index] = c == '-' ? '_' : c;
        index++;
    }
    value[index] = 0;
    return 1;
}

static int32_t switch2_globalization_get_default_locale_name(uint16_t *value, int32_t value_length)
{
    return switch2_globalization_set_ascii(value, value_length, "en_US");
}

static int32_t switch2_globalization_get_sort_handle(const char *locale_name, void **sort_handle)
{
    (void)locale_name;
    *sort_handle = (void *)1;
    return 0;
}

static void switch2_globalization_close_sort_handle(void *sort_handle)
{
    (void)sort_handle;
}

static uint16_t switch2_globalization_fold_ascii(uint16_t c, int32_t options)
{
    if ((options & 1) && c >= 'A' && c <= 'Z')
        return (uint16_t)(c + ('a' - 'A'));
    return c;
}

static int32_t switch2_globalization_compare_string(void *sort_handle, const uint16_t *first, int32_t first_length, const uint16_t *second, int32_t second_length, int32_t options)
{
    (void)sort_handle;
    int32_t length = first_length < second_length ? first_length : second_length;
    for (int32_t i = 0; i < length; i++) {
        uint16_t a = switch2_globalization_fold_ascii(first[i], options);
        uint16_t b = switch2_globalization_fold_ascii(second[i], options);
        if (a < b)
            return -1;
        if (a > b)
            return 1;
    }
    if (first_length < second_length)
        return -1;
    if (first_length > second_length)
        return 1;
    return 0;
}

static int32_t switch2_globalization_starts_with(void *sort_handle, const uint16_t *target, int32_t target_length, const uint16_t *source, int32_t source_length, int32_t options, int32_t *matched_length)
{
    if (target_length > source_length)
        return 0;
    for (int32_t i = 0; i < target_length; i++) {
        if (switch2_globalization_fold_ascii(target[i], options) != switch2_globalization_fold_ascii(source[i], options))
            return 0;
    }
    if (matched_length)
        *matched_length = target_length;
    return 1;
}

static int32_t switch2_globalization_ends_with(void *sort_handle, const uint16_t *target, int32_t target_length, const uint16_t *source, int32_t source_length, int32_t options, int32_t *matched_length)
{
    if (target_length > source_length)
        return 0;
    int32_t offset = source_length - target_length;
    for (int32_t i = 0; i < target_length; i++) {
        if (switch2_globalization_fold_ascii(target[i], options) != switch2_globalization_fold_ascii(source[offset + i], options))
            return 0;
    }
    if (matched_length)
        *matched_length = target_length;
    return 1;
}

static int32_t switch2_globalization_iana_to_windows(const uint16_t *iana_id, uint16_t *windows_id, int32_t windows_id_length)
{
    (void)iana_id;
    if (!windows_id || windows_id_length < 4)
        return 0;
    windows_id[0] = 'U';
    windows_id[1] = 'T';
    windows_id[2] = 'C';
    windows_id[3] = 0;
    return 3;
}

static int32_t switch2_globalization_get_locale_info_string(const uint16_t *locale_name, int32_t data, uint16_t *value, int32_t value_length, const uint16_t *ui_locale_name)
{
    (void)ui_locale_name;
    switch (data) {
        case 0x02:
        case 0x72:
        case 0x73:
        case 0x6f:
        case 0x1001:
        case 0x04:
            return switch2_globalization_set_ascii(value, value_length, "English");
        case 0x1002:
        case 0x08:
            return switch2_globalization_set_ascii(value, value_length, "United States");
        case 0x0e:
        case 0x16:
            return switch2_globalization_set_ascii(value, value_length, ".");
        case 0x0f:
        case 0x17:
            return switch2_globalization_set_ascii(value, value_length, ",");
        case 0x13:
            return switch2_globalization_set_ascii(value, value_length, "0123456789");
        case 0x14:
        case 0x15:
            return switch2_globalization_set_ascii(value, value_length, "$");
        case 0x1007:
        case 0x1008:
            return switch2_globalization_set_ascii(value, value_length, "US Dollar");
        case 0x28:
            return switch2_globalization_set_ascii(value, value_length, "AM");
        case 0x29:
            return switch2_globalization_set_ascii(value, value_length, "PM");
        case 0x50:
            return switch2_globalization_set_ascii(value, value_length, "+");
        case 0x51:
            return switch2_globalization_set_ascii(value, value_length, "-");
        case 0x59:
            return switch2_globalization_set_ascii(value, value_length, "en");
        case 0x67:
            return switch2_globalization_set_ascii(value, value_length, "eng");
        case 0x5a:
            return switch2_globalization_set_ascii(value, value_length, "US");
        case 0x68:
            return switch2_globalization_set_ascii(value, value_length, "USA");
        case 0x69:
            return switch2_globalization_set_ascii(value, value_length, "NaN");
        case 0x6a:
            return switch2_globalization_set_ascii(value, value_length, "Infinity");
        case 0x6b:
            return switch2_globalization_set_ascii(value, value_length, "-Infinity");
        case 0x76:
            return switch2_globalization_set_ascii(value, value_length, "%");
        case 0x77:
            return switch2_globalization_set_ascii(value, value_length, "‰");
        case 0x6d:
            if (locale_name && locale_name[0] && !locale_name[1])
                return switch2_globalization_set_ascii(value, value_length, "en");
            return switch2_globalization_set_ascii(value, value_length, "");
        default:
            return switch2_globalization_set_ascii(value, value_length, "");
    }
}

static char *switch2_system_native_get_cwd(char *buffer, int32_t buffer_size)
{
    if (!buffer || buffer_size <= 0) {
        errno = EINVAL;
        return NULL;
    }
    snprintf(buffer, (size_t)buffer_size, "%s", SWITCH2_WORKING_DIRECTORY);
    return buffer;
}

static int32_t switch2_system_native_sched_get_cpu(void)
{
    return (int32_t)svcGetCurrentProcessorNumber();
}

static uint64_t switch2_system_native_get_thread_id(void)
{
    uint64_t thread_id = 0;
    svcGetThreadId(&thread_id, threadGetCurHandle());
    return thread_id;
}

static uint32_t switch2_system_native_try_get_thread_id32(void)
{
    uint64_t thread_id = switch2_system_native_get_thread_id();
    return thread_id <= UINT32_MAX ? (uint32_t)thread_id : UINT32_MAX;
}

static uint64_t switch2_system_native_get_timestamp(void)
{
    const uint64_t ticks = armGetSystemTick();
    const uint64_t frequency = armGetSystemTickFreq();
    return (ticks / frequency) * 1000000000ULL + (ticks % frequency) * 1000000000ULL / frequency;
}

static void switch2_system_native_get_random_bytes(uint8_t *buffer, int32_t length)
{
    uint64_t state = armGetSystemTick();
    for (int32_t i = 0; i < length; i++) {
        state ^= state << 13;
        state ^= state >> 7;
        state ^= state << 17;
        buffer[i] = (uint8_t)state;
    }
}

static int32_t switch2_system_native_get_cryptographically_secure_random_bytes(uint8_t *buffer, int32_t length)
{
    randomGet(buffer, (size_t)length);
    return 0;
}

// Backs .NET's LowLevelMonitor (thread pool, LowLevelLock). libnx primitives take a
// relative timeout, so a timed wait does not depend on the wall clock.
typedef struct {
    Mutex mutex;
    CondVar condition;
} Switch2LowLevelMonitor;

static void *switch2_lowlevel_monitor_create(void)
{
    Switch2LowLevelMonitor *monitor = (Switch2LowLevelMonitor *)malloc(sizeof(*monitor));
    if (!monitor)
        return NULL;
    mutexInit(&monitor->mutex);
    condvarInit(&monitor->condition);
    return monitor;
}

static void switch2_lowlevel_monitor_destroy(void *handle)
{
    free(handle);
}

static void switch2_lowlevel_monitor_acquire(void *handle)
{
    Switch2LowLevelMonitor *monitor = (Switch2LowLevelMonitor *)handle;
    mutexLock(&monitor->mutex);
}

static void switch2_lowlevel_monitor_release(void *handle)
{
    Switch2LowLevelMonitor *monitor = (Switch2LowLevelMonitor *)handle;
    mutexUnlock(&monitor->mutex);
}

static void switch2_lowlevel_monitor_wait(void *handle)
{
    Switch2LowLevelMonitor *monitor = (Switch2LowLevelMonitor *)handle;
    condvarWait(&monitor->condition, &monitor->mutex);
}

static int32_t switch2_lowlevel_monitor_timed_wait(void *handle, int32_t timeout_milliseconds)
{
    Switch2LowLevelMonitor *monitor = (Switch2LowLevelMonitor *)handle;
    uint64_t timeout = timeout_milliseconds < 0 ? UINT64_MAX : (uint64_t)timeout_milliseconds * 1000000ULL;
    // condvarWaitTimeout re-acquires the mutex on timeout as well.
    return R_SUCCEEDED(condvarWaitTimeout(&monitor->condition, &monitor->mutex, timeout)) ? 1 : 0;
}

static void switch2_lowlevel_monitor_signal_release(void *handle)
{
    Switch2LowLevelMonitor *monitor = (Switch2LowLevelMonitor *)handle;
    condvarWakeOne(&monitor->condition);
    mutexUnlock(&monitor->mutex);
}

static int32_t switch2_system_native_create_thread(uintptr_t stack_size, void *(*start_address)(void *), void *parameter)
{
    pthread_attr_t attributes;
    if (pthread_attr_init(&attributes) != 0)
        return 0;
    if (stack_size > 0 && stack_size < 16384)
        stack_size = 16384;
    if (stack_size > 0)
        pthread_attr_setstacksize(&attributes, stack_size);
    pthread_t thread;
    int result = pthread_create(&thread, &attributes, start_address, parameter) == 0;
    pthread_attr_destroy(&attributes);
    // newlib does not act on PTHREAD_CREATE_DETACHED; detaching explicitly hands the
    // thread to libounce's reaper (threadDetach), as PAL does for its own threads.
    if (result)
        pthread_detach(thread);
    return result;
}

static int64_t switch2_system_native_get_system_time_as_ticks(void)
{
    struct timeval time;
    if (gettimeofday(&time, NULL) != 0)
        return 0;
    return (int64_t)time.tv_sec * 10000000LL + time.tv_usec * 10LL;
}

typedef struct {
    uint64_t last_recorded_current_time;
    uint64_t last_recorded_kernel_time;
    uint64_t last_recorded_user_time;
} Switch2ProcessCpuInformation;

static double switch2_system_native_get_cpu_utilization(Switch2ProcessCpuInformation *previous)
{
    (void)previous;
    return 0.0;
}

static void *switch2_system_native_malloc(intptr_t size)
{
    return malloc((size_t)size);
}

static void switch2_system_native_free(void *pointer)
{
    free(pointer);
}

static void *switch2_system_native_realloc(void *pointer, intptr_t size)
{
    return realloc(pointer, (size_t)size);
}

static void *switch2_system_native_calloc(intptr_t count, intptr_t size)
{
    return calloc((size_t)count, (size_t)size);
}

static void *switch2_system_native_resolve(const char *library_name, const char *entrypoint_name)
{
    if (strstr(library_name, "System.IO.Compression.Native"))
        return (void *)CompressionResolveDllImport(entrypoint_name);
    if (strstr(library_name, "System.Native")) {
        if (strcmp(entrypoint_name, "SystemNative_LowLevelMonitor_Create") == 0)
            return (void *)switch2_lowlevel_monitor_create;
        if (strcmp(entrypoint_name, "SystemNative_LowLevelMonitor_Destroy") == 0)
            return (void *)switch2_lowlevel_monitor_destroy;
        if (strcmp(entrypoint_name, "SystemNative_LowLevelMonitor_Acquire") == 0)
            return (void *)switch2_lowlevel_monitor_acquire;
        if (strcmp(entrypoint_name, "SystemNative_LowLevelMonitor_Release") == 0)
            return (void *)switch2_lowlevel_monitor_release;
        if (strcmp(entrypoint_name, "SystemNative_LowLevelMonitor_Wait") == 0)
            return (void *)switch2_lowlevel_monitor_wait;
        if (strcmp(entrypoint_name, "SystemNative_LowLevelMonitor_TimedWait") == 0)
            return (void *)switch2_lowlevel_monitor_timed_wait;
        if (strcmp(entrypoint_name, "SystemNative_LowLevelMonitor_Signal_Release") == 0)
            return (void *)switch2_lowlevel_monitor_signal_release;
        if (strcmp(entrypoint_name, "SystemNative_CreateThread") == 0)
            return (void *)switch2_system_native_create_thread;
        if (strcmp(entrypoint_name, "SystemNative_GetSystemTimeAsTicks") == 0)
            return (void *)switch2_system_native_get_system_time_as_ticks;
        if (strcmp(entrypoint_name, "SystemNative_GetCpuUtilization") == 0)
            return (void *)switch2_system_native_get_cpu_utilization;
        if (strcmp(entrypoint_name, "SystemNative_Malloc") == 0)
            return (void *)switch2_system_native_malloc;
        if (strcmp(entrypoint_name, "SystemNative_Free") == 0)
            return (void *)switch2_system_native_free;
        if (strcmp(entrypoint_name, "SystemNative_Realloc") == 0)
            return (void *)switch2_system_native_realloc;
        if (strcmp(entrypoint_name, "SystemNative_Calloc") == 0)
            return (void *)switch2_system_native_calloc;
        if (strcmp(entrypoint_name, "SystemNative_SetErrNo") == 0)
            return (void *)switch2_system_native_set_errno;
        if (strcmp(entrypoint_name, "SystemNative_GetErrNo") == 0)
            return (void *)switch2_system_native_get_errno;
        if (strcmp(entrypoint_name, "SystemNative_Dup") == 0)
            return (void *)switch2_system_native_dup;
        if (strcmp(entrypoint_name, "SystemNative_ConvertErrorPlatformToPal") == 0)
            return (void *)switch2_system_native_convert_error;
        if (strcmp(entrypoint_name, "SystemNative_GetDefaultSearchOrderPseudoHandle") == 0)
            return (void *)switch2_system_native_pseudo_handle;
        if (strcmp(entrypoint_name, "SystemNative_InitializeTerminalAndSignalHandling") == 0)
            return (void *)switch2_system_native_initialize_terminal;
        if (strcmp(entrypoint_name, "SystemNative_IsATty") == 0)
            return (void *)switch2_system_native_is_a_tty;
        if (strcmp(entrypoint_name, "SystemNative_StrErrorR") == 0)
            return (void *)switch2_system_native_strerror;
        if (strcmp(entrypoint_name, "SystemNative_LoadLibrary") == 0)
            return (void *)switch2_system_native_load_library;
        if (strcmp(entrypoint_name, "SystemNative_FreeLibrary") == 0)
            return (void *)switch2_system_native_free_library;
        if (strcmp(entrypoint_name, "SystemNative_GetLoadLibraryError") == 0)
            return (void *)switch2_system_native_get_load_library_error;
        if (strcmp(entrypoint_name, "SystemNative_Stat") == 0)
            return (void *)switch2_system_native_stat;
        if (strcmp(entrypoint_name, "SystemNative_LStat") == 0)
            return (void *)switch2_system_native_lstat;
        if (strcmp(entrypoint_name, "SystemNative_FStat") == 0)
            return (void *)switch2_system_native_fstat;
        if (strcmp(entrypoint_name, "SystemNative_Open") == 0)
            return (void *)switch2_system_native_open;
        if (strcmp(entrypoint_name, "SystemNative_Close") == 0)
            return (void *)switch2_system_native_close;
        if (strcmp(entrypoint_name, "SystemNative_GetFileSystemType") == 0)
            return (void *)switch2_system_native_get_file_system_type;
        if (strcmp(entrypoint_name, "SystemNative_FSync") == 0)
            return (void *)switch2_system_native_fsync;
        if (strcmp(entrypoint_name, "SystemNative_FLock") == 0)
            return (void *)switch2_system_native_flock;
        if (strcmp(entrypoint_name, "SystemNative_FTruncate") == 0)
            return (void *)switch2_system_native_ftruncate;
        if (strcmp(entrypoint_name, "SystemNative_LSeek") == 0)
            return (void *)switch2_system_native_lseek;
        if (strcmp(entrypoint_name, "SystemNative_Unlink") == 0)
            return (void *)switch2_system_native_unlink;
        if (strcmp(entrypoint_name, "SystemNative_Read") == 0)
            return (void *)switch2_system_native_read;
        if (strcmp(entrypoint_name, "SystemNative_Write") == 0)
            return (void *)switch2_system_native_write;
        if (strcmp(entrypoint_name, "SystemNative_PRead") == 0)
            return (void *)switch2_system_native_pread;
        if (strcmp(entrypoint_name, "SystemNative_PWrite") == 0)
            return (void *)switch2_system_native_pwrite;
        if (strcmp(entrypoint_name, "SystemNative_LChflagsCanSetHiddenFlag") == 0 ||
            strcmp(entrypoint_name, "SystemNative_CanGetHiddenFlag") == 0)
            return (void *)switch2_system_native_return_zero;
        if (strcmp(entrypoint_name, "SystemNative_GetCwd") == 0)
            return (void *)switch2_system_native_get_cwd;
        if (strcmp(entrypoint_name, "SystemNative_SchedGetCpu") == 0)
            return (void *)switch2_system_native_sched_get_cpu;
        if (strcmp(entrypoint_name, "SystemNative_GetUInt64OSThreadId") == 0)
            return (void *)switch2_system_native_get_thread_id;
        if (strcmp(entrypoint_name, "SystemNative_TryGetUInt32OSThreadId") == 0)
            return (void *)switch2_system_native_try_get_thread_id32;
        if (strcmp(entrypoint_name, "SystemNative_GetTimestamp") == 0)
            return (void *)switch2_system_native_get_timestamp;
        if (strcmp(entrypoint_name, "SystemNative_GetNonCryptographicallySecureRandomBytes") == 0)
            return (void *)switch2_system_native_get_random_bytes;
        if (strcmp(entrypoint_name, "SystemNative_GetCryptographicallySecureRandomBytes") == 0)
            return (void *)switch2_system_native_get_cryptographically_secure_random_bytes;
    }
    if (strstr(library_name, "System.Globalization.Native")) {
        if (strcmp(entrypoint_name, "GlobalizationNative_LoadICU") == 0 ||
            strcmp(entrypoint_name, "GlobalizationNative_LoadICUData") == 0)
            return (void *)switch2_system_native_return_one;
        if (strcmp(entrypoint_name, "GlobalizationNative_GetICUVersion") == 0)
            return (void *)switch2_system_native_return_zero;
        if (strcmp(entrypoint_name, "GlobalizationNative_InitICUFunctions") == 0)
            return (void *)switch2_globalization_noop;
        if (strcmp(entrypoint_name, "GlobalizationNative_GetSortHandle") == 0)
            return (void *)switch2_globalization_get_sort_handle;
        if (strcmp(entrypoint_name, "GlobalizationNative_CloseSortHandle") == 0)
            return (void *)switch2_globalization_close_sort_handle;
        if (strcmp(entrypoint_name, "GlobalizationNative_CompareString") == 0)
            return (void *)switch2_globalization_compare_string;
        if (strcmp(entrypoint_name, "GlobalizationNative_StartsWith") == 0)
            return (void *)switch2_globalization_starts_with;
        if (strcmp(entrypoint_name, "GlobalizationNative_EndsWith") == 0)
            return (void *)switch2_globalization_ends_with;
        if (strcmp(entrypoint_name, "GlobalizationNative_IsPredefinedLocale") == 0)
            return (void *)switch2_globalization_is_predefined_locale;
        if (strcmp(entrypoint_name, "GlobalizationNative_IanaIdToWindowsId") == 0)
            return (void *)switch2_globalization_iana_to_windows;
        if (strcmp(entrypoint_name, "GlobalizationNative_GetLocaleInfoString") == 0)
            return (void *)switch2_globalization_get_locale_info_string;
        if (strcmp(entrypoint_name, "GlobalizationNative_GetDefaultLocaleName") == 0)
            return (void *)switch2_globalization_get_default_locale_name;
        if (strcmp(entrypoint_name, "GlobalizationNative_GetLocaleName") == 0)
            return (void *)switch2_globalization_get_locale_name;
    }
    fprintf(stderr, "STS2 PINVOKE missing: %s!%s\n", library_name, entrypoint_name);
    return NULL;
}

#ifndef STS2_CORECLR_COMPAT_H
#define STS2_CORECLR_COMPAT_H

#include <stdio.h>
#include <sys/types.h>

#ifdef __cplusplus
extern "C" {
#endif

size_t switch2_get_native_thread_id(void);
// FlushProcessWriteBuffers for CoreCLR's PAL and GC (coreclr_compat.c).
void switch2_flush_process_write_buffers(void);
int switch2_query_jit_mapping(const void *address, void **base, size_t *length);
void *switch2_get_jit_rw_address(const void *address);

typedef enum Switch2CoreClrTlsSlot {
    SWITCH2_CORECLR_TLS_RUNTIME_THREAD_LOCALS,
    SWITCH2_CORECLR_TLS_THREAD_STATICS,
    SWITCH2_CORECLR_TLS_FORBID_GC_LOADER_USE_COUNT,
    SWITCH2_CORECLR_TLS_CURRENT_THREAD_INFO,
    SWITCH2_CORECLR_TLS_THREAD_TYPE,
    SWITCH2_CORECLR_TLS_CANT_STOP_COUNT,
    SWITCH2_CORECLR_TLS_CANT_ALLOC_COUNT,
    SWITCH2_CORECLR_TLS_PENDING_TYPE_LOAD,
    SWITCH2_CORECLR_TLS_LOAD_LEVEL_LIMITER,
    SWITCH2_CORECLR_TLS_NATIVE_EXCEPTION_HOLDER,
    SWITCH2_CORECLR_TLS_JIT_THREAD_STATS,
    SWITCH2_CORECLR_TLS_JIT,
    SWITCH2_CORECLR_TLS_STACKING_ALLOCATOR,
    SWITCH2_CORECLR_TLS_STACK_WALKER_THREAD,
    SWITCH2_CORECLR_TLS_CURRENT_EXCEPTION_STATE,
    SWITCH2_CORECLR_TLS_LAST_PINVOKE_ERROR,
    SWITCH2_CORECLR_TLS_PGO_RESOLVING_TYPE_OR_METHOD,
    SWITCH2_CORECLR_TLS_HANDLE_HISTOGRAM_RNG,
    SWITCH2_CORECLR_TLS_PAL_EXCEPTION_STORAGE,
    SWITCH2_CORECLR_TLS_EVENTPIPE_THREAD_HOLDER,
    SWITCH2_CORECLR_TLS_BINDER_TRACE_IN_PROGRESS,
    SWITCH2_CORECLR_TLS_DESTRUCTION_MONITOR,
    SWITCH2_CORECLR_TLS_STRESS_LOG,
    SWITCH2_CORECLR_TLS_STRESS_LOG_TRIED,
    SWITCH2_CORECLR_TLS_SLOT_COUNT
} Switch2CoreClrTlsSlot;

unsigned int switch2_coreclr_tls_initialize(void);
void **switch2_coreclr_tls_slot(Switch2CoreClrTlsSlot slot);
typedef void (*Switch2CoreClrTlsDestructor)(void *value);
void switch2_coreclr_tls_set_destructor(Switch2CoreClrTlsSlot slot, Switch2CoreClrTlsDestructor destructor);
void switch2_coreclr_set_trace(int enabled);
int switch2_coreclr_trace(FILE *stream, const char *format, ...);
ssize_t getline(char **lineptr, size_t *n, FILE *stream);
int asprintf(char **strp, const char *format, ...);

#ifdef __cplusplus
}
#endif

#define read switch2_read
#define write switch2_write
#define close switch2_close
#define poll switch2_poll
#define fprintf switch2_coreclr_trace

#endif

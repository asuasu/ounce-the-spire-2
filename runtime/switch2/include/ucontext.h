#ifndef STS2_UCONTEXT_H
#define STS2_UCONTEXT_H

#include <signal.h>
#include <stdint.h>

typedef uint16_t __u16;
typedef uint32_t __u32;
typedef uint64_t __u64;

#define FPSIMD_MAGIC 0x46508001

struct _aarch64_ctx {
    __u32 magic;
    __u32 size;
};

struct fpsimd_context {
    struct _aarch64_ctx head;
    __u32 fpsr;
    __u32 fpcr;
    __uint128_t vregs[32];
};

struct sigcontext {
    uint64_t fault_address;
    uint64_t regs[31];
    uint64_t sp;
    uint64_t pc;
    uint64_t pstate;
    uint8_t __reserved[4096] __attribute__((aligned(16)));
};

typedef struct {
    uint64_t regs[31];
    uint64_t sp;
    uint64_t pc;
    uint64_t pstate;
    uint8_t __reserved[4096] __attribute__((aligned(16)));
} mcontext_t;

typedef struct ucontext {
    unsigned long uc_flags;
    struct ucontext *uc_link;
    stack_t uc_stack;
    mcontext_t uc_mcontext;
    sigset_t uc_sigmask;
} ucontext_t;

#endif

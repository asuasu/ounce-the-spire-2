#ifndef STS2_SYS_SYSMACROS_H
#define STS2_SYS_SYSMACROS_H

#include <sys/types.h>

#ifdef __cplusplus
extern "C" {
#endif

static inline dev_t makedev(unsigned int major, unsigned int minor)
{
    return (dev_t)((major << 16) | minor);
}

#ifdef __cplusplus
}
#endif

#endif

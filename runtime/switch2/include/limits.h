#ifndef STS2_LIMITS_H
#define STS2_LIMITS_H

#include_next <limits.h>

#ifndef PATH_MAX
#define PATH_MAX 1024
#endif

#ifndef SSIZE_MAX
#define SSIZE_MAX LONG_MAX
#endif

#endif

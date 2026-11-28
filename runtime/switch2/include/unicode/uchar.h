#ifndef STS2_ICU_UCHAR_H
#define STS2_ICU_UCHAR_H

#include "utypes.h"

static inline UChar32 u_toupper(UChar32 c)
{
    return c >= 'a' && c <= 'z' ? c - ('a' - 'A') : c;
}

#endif

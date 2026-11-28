#ifndef STS2_MATH_H
#define STS2_MATH_H

#include_next <math.h>

#ifdef __cplusplus
extern "C" {
#endif

void sincos(double x, double *sin_value, double *cos_value);
void sincosf(float x, float *sin_value, float *cos_value);

#ifdef __cplusplus
}
#endif

#endif

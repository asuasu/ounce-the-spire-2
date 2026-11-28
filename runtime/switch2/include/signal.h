#ifndef STS2_SIGNAL_H
#define STS2_SIGNAL_H

#include_next <signal.h>

#ifndef SA_SIGINFO
#define SA_SIGINFO 0x0004
#endif
#ifndef SA_RESTART
#define SA_RESTART 0x10000000
#endif
#ifndef SA_ONSTACK
#define SA_ONSTACK 0x08000000
#endif
#ifndef SIGPWR
#define SIGPWR 30
#endif
#ifndef si_addr
#define si_addr si_value.sival_ptr
#endif

#endif

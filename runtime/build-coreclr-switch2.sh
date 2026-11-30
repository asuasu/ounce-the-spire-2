#!/bin/sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
RUNTIME_SOURCE=${RUNTIME_SOURCE:-$ROOT/work/dotnet-runtime}
EXPECTED_RUNTIME=d68097cdd2f7d6baf21da89523f998c45b2e515d
if [ "$(git -C "$RUNTIME_SOURCE" rev-parse HEAD)" != "$EXPECTED_RUNTIME" ]; then
    echo "CoreCLR checkout is not at the required $EXPECTED_RUNTIME fork commit" >&2
    exit 1
fi

BUILD_DIR=${BUILD_DIR:-$ROOT/build/coreclr-switch2}
JOBS=${JOBS:-8}
sh "$ROOT/engine/build-libounce.sh"
. /opt/devkitpro/switch2vars.sh

cmake -S "$RUNTIME_SOURCE/src/coreclr" -B "$BUILD_DIR" \
    -DCMAKE_TOOLCHAIN_FILE=/opt/devkitpro/libounce/cmake/Switch2.cmake \
    -DCLR_CMAKE_TARGET_ARCH=arm64 \
    -DCMAKE_C_COMPILER_TARGET=aarch64-none-elf \
    -DCMAKE_CXX_COMPILER_TARGET=aarch64-none-elf \
    -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_C_FLAGS="-D__SWITCH2__ -DThread=CoreClrThread -I$ROOT/runtime/switch2/include -include $ROOT/runtime/switch2/coreclr_compat.h" \
    -DCMAKE_CXX_FLAGS="-D__SWITCH2__ -DThread=CoreClrThread -I$ROOT/runtime/switch2/include -include $ROOT/runtime/switch2/coreclr_compat.h" \
    -DSWITCH2_COMPAT_DIR="$ROOT/runtime/switch2" \
    -DCLR_CMAKE_PGO_INSTRUMENT=0 \
    -DFEATURE_PERFTRACING=1 \
    -DFEATURE_EVENT_TRACE=1 \
    -DREALPATH_SUPPORTS_NONEXISTENT_FILES_EXITCODE=0 \
    -DHAVE_WORKING_GETTIMEOFDAY_EXITCODE=0 \
    -DHAVE_WORKING_CLOCK_GETTIME_EXITCODE=0 \
    -DPTHREAD_CREATE_MODIFIES_ERRNO_EXITCODE=0 \
    -DSEM_INIT_MODIFIES_ERRNO_EXITCODE=0 \
    -DHAVE_PROCFS_CTL_EXITCODE=1 \
    -DHAVE_PROCFS_STAT_EXITCODE=1 \
    -DHAVE_PROCFS_STATM_EXITCODE=1 \
    -DHAS_POSIX_SEMAPHORES_EXITCODE=0 \
    -DHAVE_SYSCONF=1 \
    -DHAVE_PTHREAD_GETATTR_NP=1 \
    -DHAVE__SC_PHYS_PAGES=1 \
    -DHAVE__SC_AVPHYS_PAGES=1 \
    -DHAVE_CLOCK_REALTIME_EXITCODE=0 \
    -DHAVE_CLOCK_MONOTONIC_EXITCODE=0 \
    -DHAVE_MAKEDEV_SYSMACROSH=1 \
    -DHAVE_LINK_H=1 \
    -DHAVE_SYS_LINK_H=0

cmake --build "$BUILD_DIR" --target coreclr_static --parallel "$JOBS"

#!/bin/sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
MONO_SOURCE=${MONO_SOURCE:-$ROOT/work/dotnet-runtime}
BUILD_DIR=${BUILD_DIR:-$ROOT/build/mono-switch2}
INSTALL_DIR=${INSTALL_DIR:-$ROOT/dist/mono-switch2}
JOBS=${JOBS:-$(nproc)}
. /opt/devkitpro/switch2vars.sh

if [ "${FRESH:-0}" = 1 ]; then
    fresh=--fresh
else
    fresh=
fi

cmake $fresh -S "$MONO_SOURCE/src/mono" -B "$BUILD_DIR" \
    -DCMAKE_TOOLCHAIN_FILE=/opt/devkitpro/libounce/cmake/Switch2.cmake \
    -DCLR_CMAKE_TARGET_ARCH=arm64 \
    -DCMAKE_C_COMPILER_TARGET=aarch64-none-elf \
    -DCMAKE_CXX_COMPILER_TARGET=aarch64-none-elf \
    -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_INSTALL_PREFIX="$INSTALL_DIR" \
    -DCMAKE_C_FLAGS=-I"$ROOT/runtime/switch2/include" \
    -DCMAKE_CXX_FLAGS=-I"$ROOT/runtime/switch2/include" \
    -DSWITCH2_COMPAT_DIR="$ROOT/runtime/switch2" \
    -DTARGET_ARCH=arm64 \
    -DDISABLE_JIT=OFF \
    -DDISABLE_AOT=ON \
    -DDISABLE_COMPONENTS=ON \
    -DDISABLE_EVENTPIPE=ON \
    -DDISABLE_DEBUGGER_AGENT=ON \
    -DDISABLE_LLDB=ON \
    -DDISABLE_EMBEDDED_PDB=ON \
    -DDISABLE_LOG_PROFILER_GZ=ON \
    -DDISABLE_SOCKETS=ON \
    -DDISABLE_SGEN_MAJOR_MARKSWEEP_CONC=ON \
    -DGC_SUSPEND=coop

cmake --build "$BUILD_DIR" --parallel "$JOBS"

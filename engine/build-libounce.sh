#!/bin/sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
LIBOUNCE_SOURCE=${LIBOUNCE_SOURCE:-$ROOT/work/libounce}
. /opt/devkitpro/switch2vars.sh
make -B -C "$LIBOUNCE_SOURCE" -j"${JOBS:-$(nproc)}"
make -C "$LIBOUNCE_SOURCE" install

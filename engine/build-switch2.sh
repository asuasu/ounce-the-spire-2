#!/bin/sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
GODOT_SOURCE=${GODOT_SOURCE:-$ROOT/work/godot}
TARGET=${TARGET:-template_release}
JOBS=${JOBS:-$(nproc)}
EXPECTED_GODOT=e56ba711de7ee3c1c7b2daebd4552da03ebe64cb
if [ "$(git -C "$GODOT_SOURCE" rev-parse HEAD)" != "$EXPECTED_GODOT" ]; then
    echo "Godot checkout is not at the required $EXPECTED_GODOT fork commit" >&2
    exit 1
fi

sh "$ROOT/engine/build-libounce.sh"

cd "$GODOT_SOURCE"
export STS2_ROOT="$ROOT"
exec scons \
    platform=switch2 \
    target="$TARGET" \
    tools=no \
    module_mono_enabled=yes \
    module_enet_enabled=no \
    module_webrtc_enabled=no \
    module_websocket_enabled=no \
    module_upnp_enabled=no \
    module_mbedtls_enabled=no \
    module_webm_enabled=no \
    module_theora_enabled=no \
    builtin_pcre2_with_jit=no \
    lto=none \
    debug_symbols=yes \
    separate_debug_symbols=yes \
    -j"$JOBS" \
    "$@"

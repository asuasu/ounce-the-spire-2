#!/bin/sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
SPINE_ROOT=${SPINE_ROOT:-$ROOT/work/spine-runtimes}
SPINE_SOURCE="$SPINE_ROOT/spine-godot"
GODOT_CPP_SOURCE=${GODOT_CPP_SOURCE:-$ROOT/work/godot-cpp}
PATCH="$ROOT/engine/patches/switch2-spine.patch"
EXPECTED_SPINE=5cb78e77d3711ddcd80c7bd043bb11cf70fcc88c
EXPECTED_GODOT_CPP=e83fd0904c13356ed1d4c3d09f8bb9132bdc6b77

[ "$(git -C "$SPINE_ROOT" rev-parse HEAD)" = "$EXPECTED_SPINE" ]
[ "$(git -C "$GODOT_CPP_SOURCE" rev-parse HEAD)" = "$EXPECTED_GODOT_CPP" ]

if git -C "$SPINE_ROOT" apply --reverse --check "$PATCH" >/dev/null 2>&1; then
    :
elif git -C "$SPINE_ROOT" apply --check "$PATCH" >/dev/null 2>&1; then
    git -C "$SPINE_ROOT" apply "$PATCH"
else
    echo "Cannot apply or verify Spine compatibility patch: $PATCH" >&2
    exit 1
fi

if [ ! -e "$SPINE_SOURCE/godot-cpp" ]; then
    ln -s ../../fmod-gdextension/godot-cpp "$SPINE_SOURCE/godot-cpp"
fi
if [ ! -e "$SPINE_SOURCE/spine_godot/spine-cpp" ]; then
    ln -s ../../spine-cpp/spine-cpp "$SPINE_SOURCE/spine_godot/spine-cpp"
fi

cd "$SPINE_SOURCE"
exec scons \
    platform=switch2 \
    custom_tools="$ROOT/engine/godot-cpp-tools" \
    target=template_release \
    arch=arm64 \
    debug_symbols=no \
    lto=none \
    -j"${JOBS:-$(nproc)}" \
    "$@"

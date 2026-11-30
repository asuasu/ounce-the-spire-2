#!/bin/sh
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
WORK="$ROOT/work"
mkdir -p "$WORK"

fetch_repo() {
    name=$1
    url=$2
    commit=$3
    directory="$WORK/$name"

    if [ -e "$directory/.git" ] && git -C "$directory" rev-parse HEAD >/dev/null 2>&1; then
        current=$(git -C "$directory" rev-parse HEAD)
        if [ "$current" = "$commit" ]; then
            echo "$name: already at $commit"
        else
            echo "$name: keeping existing checkout at $current"
        fi
        return
    fi

    mkdir -p "$directory"
    if [ ! -e "$directory/.git" ]; then
        git -C "$directory" init
    fi
    if ! git -C "$directory" remote get-url origin >/dev/null 2>&1; then
        git -C "$directory" remote add origin "$url"
    fi
    git -C "$directory" fetch --depth 1 origin "$commit"
    git -C "$directory" checkout --detach FETCH_HEAD
}

fetch_repo ounce-devkit https://github.com/ouncebrew/ounce-devkit.git 5e957599bd498643d82e5470aec80da67a12685d
fetch_repo godot https://github.com/asuasu/godot-ounce.git 6486d3e81e23b127e6cc0cf1ae34e78e8fc1d404
fetch_repo dotnet-runtime https://github.com/asuasu/dotnet-runtime-ounce.git fa9db0ffa7435ab38c782f62c63b59c7daec4b59
if [ "$(git -C "$WORK/dotnet-runtime" config --get core.sparseCheckout || true)" = "true" ]; then
    git -C "$WORK/dotnet-runtime" sparse-checkout add src/native/inc
fi
fetch_repo libounce https://github.com/asuasu/libounce.git 086e0be5db43ac5aed79f0c1e359f823286ee82c
fetch_repo spine-runtimes https://github.com/EsotericSoftware/spine-runtimes.git 5cb78e77d3711ddcd80c7bd043bb11cf70fcc88c
fetch_repo godot-cpp https://github.com/godotengine/godot-cpp.git e83fd0904c13356ed1d4c3d09f8bb9132bdc6b77
fetch_repo switch-tools https://github.com/switchbrew/switch-tools.git 22756068dd0ed6ff9734c59cb4f99ebd3f62555b

SDK_VERSION=9.0.302
if [ ! -x "$WORK/dotnet-sdk/dotnet" ] || [ "$("$WORK/dotnet-sdk/dotnet" --version)" != "$SDK_VERSION" ]; then
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$WORK/dotnet-install.sh"
    sh "$WORK/dotnet-install.sh" --version "$SDK_VERSION" --install-dir "$WORK/dotnet-sdk"
fi

cat <<EOF
Source setup is complete.
Supply the macOS Steam game under game/SlayTheSpire2.app, then run:
  make image
  make verify
  make release
EOF

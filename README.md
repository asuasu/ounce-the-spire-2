<p align="center">
  <img src="assets/sts2-icon.jpg" alt="Slay the Spire 2 icon" width="256">
</p>

# Slay the Spire 2 Switch 2 Homebrew Port

Native Switch 2 homebrew port of **Slay the Spire 2 0.111.1 (Steam, macOS)**, built with **Godot**, **.NET CoreCLR**, and **ounce-devkit**.

The NRO runs the original managed game code and resources. It is not a Linux emulator or a game reimplementation. The original PCK and game assemblies remain unchanged.

## Current state

Working features include:

- All singleplayer content.

Known limitations:

- Only the Steam macOS **0.111.1** files listed in `manifests/v0.111.1.json` are supported (if you're on another OS or your game version is already higher - see below).
- Loading is still slow: approximately 32 seconds to the main menu plus 31 seconds of Common preloading. The first cold launch also performs a static graphics-pipeline warm-up that takes several minutes.
- Some runtime loading stalls may remain outside the statically warmed material variants.
- Online services, Steam integration, mods, and multiplayer are not supported.

## Source and asset policy

The repository contains engine/build code, compatibility code, and no playable game package. Users must supply their own legally owned Steam copy.

You can download exact supported MacOS Steam version of the game using [DepotDownloader](https://github.com/SteamRE/DepotDownloader). Obviously, for that you need a Steam account where the game is owned. Use following command:

```
depotdownloader -app 2868840 -depot 2868842 -manifest 3031240324680610875 -username <user>
```

## Install a prebuilt release

You do not need Docker, Python, Git, Godot, or a compiler to install a release.

1. Unzip the release.
2. Locate your Steam macOS game's `SlayTheSpire2.app/Contents/Resources` directory.
3. Copy `Slay the Spire 2.pck` into the release's `sts2/` directory without renaming it.
4. Copy the `.dll` and `.json` files from the original `data_sts2_macos_arm64/` into the release's `sts2/data_sts2_switch2_arm64/`. Keep the supplied `Switch2Compat.dll`.
5. Copy the complete `sts2/` directory to `/switch/sts2/` on the SD card.

Do not copy the macOS `.dylib` files; CoreCLR and its required native libraries are linked into the NRO.

The final layout is:

```text
/switch/sts2/
  STS2.nro
  Slay the Spire 2.pck
  override.cfg
  data_sts2_switch2_arm64/
    Switch2Compat.dll
    sts2.dll
    GodotSharp.dll
    ... remaining original DLL and JSON files
```

Launch **STS2** through kaiHEN's hbmenu.

Quitting the game ends its process and returns to the HOME menu, so launch the title again for the next session. Returning to hbmenu in the same process would be friendlier, but the .NET runtime leaves threads behind that make a second launch in that process hang at startup. `[compat] exit_to_home=false` in `/switch/sts2/override.cfg` restores the hbmenu return.

## Full build

### 1. Prerequisites

Install Git, curl, Python 3, and Docker. Docker must be running. The build currently targets an AArch64 host or a Docker setup capable of running the supplied images.

### 2. Fetch pinned sources and the .NET SDK

From the repository root:

```sh
make setup
```

This creates Git-ignored checkouts under `work/` for ounce-devkit, Spine, godot-cpp, and switch-tools, plus the STS2 satellite forks [godot-ounce](https://github.com/asuasu/godot-ounce), [dotnet-runtime-ounce](https://github.com/asuasu/dotnet-runtime-ounce), and [libounce](https://github.com/asuasu/libounce). The forks use the `sts2-switch2` branches pinned by `tools/setup.sh`. The setup also installs the required .NET 9 SDK under `work/dotnet-sdk/`.

Existing checkouts are not moved to another commit, so local experiments are not overwritten. Update them to the pinned fork commits before building.

### 3. Build the development images

```sh
make image
```

This builds `ounce-devkit:latest` and then `ounce-godot-build:latest`, including the Switch 2 compiler, libounce, OunceVK, libkaihen, SCons, and CMake.

### 4. Supply the game

Place the original application here:

```text
game/SlayTheSpire2.app
```

The build reads:

```text
game/SlayTheSpire2.app/Contents/Resources/Slay the Spire 2.pck
game/SlayTheSpire2.app/Contents/Resources/data_sts2_macos_arm64/
```

Then verify the known baseline:

```sh
make verify
```

This checks the original PCK, `sts2.dll`, and `GodotSharp.dll` against the manifest. Verification is a build step; it does not modify those files.

### 5. Build a release or local package

```sh
make release
```

This builds CoreCLR, Spine, the compatibility assembly, and Godot, then creates:

```text
dist/release/sts2-switch2/
dist/release/sts2-switch2.zip
```

The directory and ZIP contain no original PCK or original managed DLLs. Follow the prebuilt-install steps above to supply them.

For a console-ready copy containing your own game files:

```sh
make package
```

This creates `dist/switch/sts2/`, which can be copied directly to `/switch/sts2/` on the SD card. Do not distribute that local package.

## Runtime diagnostics

Logging is disabled by default. Enable it in `/switch/sts2/override.cfg`:

```ini
[logging]
enabled=true
```

This switch controls `native-game.log`, `godot-cleanup.log`, `lifecycle.log`, `exception.log`, `abort.log`, and CoreCLR tracing. Loading UI and crash handling remain active with logging disabled. Saves and caches are stored separately under `user/` and are not controlled by this setting.

Crash reports always use the console's `erpt:r` service and are written to `crash.log`, including when ordinary logging is disabled. The `running` marker used to detect an unclean previous run is always active as well. Delete `crash.log` before a test launch.

A previous crash is reported on the **next** launch, so an extra launch is required to distinguish a crash from a stall. `crash_kaihen` recovery is only for kaiHEN crashes, never for an application crash or stall.

### Crash trail (optional, needs memkeeper)

On retail firmware a crashed game runs no code of its own after the fault, so `crash.log` only says *that* it died, not where. The [kaihen-memkeeper](https://github.com/asuasu/kaihen-memkeeper) plugin fills that gap. The game shares a 1 MiB block of memory with it, and when the game dies without releasing the block, memkeeper writes it to the SD card.

- **Install:** build memkeeper (see its README), copy `memkeeper.nso` to `/kaihen/plugins/` and reinject kaiHEN. Nothing else is needed. Without the plugin the game runs normally and the trail stays off.
- **What it records:** the last main-thread C# calls (Godot callbacks, delegates, awaits, async continuations) with timing, screen changes and startup stages, recent JIT compiles on all threads, recent GCs and other runtime suspensions, and any fatal runtime error.
- **After a crash:** copy `/switch/memkeeper/sts2/crash-trail.bin` (the one before it is `crash-trail.1.bin`) and decode it:

  ```bash
  python3 tools/crash_trail.py crash-trail.bin
  ```

  memkeeper's own log is `/switch/memkeeper/memkeeper.log`. A launch shows `sts2 pid=…: registered 1048576 bytes`, and a clean exit shows `released`.
- **Heap verification:** for hunting suspected GC corruption, set the following in `override.cfg`. The GC then checks the whole managed heap around every collection and stops at the first bad reference, which the trail shows as a fatal error during a GC. It makes every collection slower.

  ```ini
  [diagnostics]
  heap_verify=true
  ```

## Graphics-pipeline cache

After Common preloading, the first cold launch scans all 3,420 statically discoverable `.tscn`, `.tres`, and `.gdshader` resources and renders their material variants. The current game version produces 3,446 render batches. This step retains the full loading-screen overlay and restores controller input and menu focus only after resource cleanup succeeds.

Generated files are:

- `user/vulkan/`: Godot pipeline cache; the current full cache is approximately 67.3 MiB.
- `user/shader_cache/`: Godot compiled-shader variants.
- `/config/ouncevk/shader-cache/`: OunceVK's driver-level shader cache, shared with other applications.
- `user/static_pipeline_warmup_v1.manifest`: metadata that allows later launches to skip the full scan.

The manifest records the format version, original game and GodotSharp fingerprints, PCK fingerprint, renderer, and GPU adapter. Cache compatibility is also checked by the driver pipeline-cache header. A matching warm launch logs `STS2 WARMUP: manifest matches; skipping`, loads the PSO cache, and does not repeat the resource scan.

To regenerate the warm-up without deleting existing shader caches, delete only:

```text
/switch/sts2/user/static_pipeline_warmup_v1.manifest
```

The next launch repeats the complete scan and reuses compatible cached pipelines. For a genuinely cold test, also remove `user/vulkan`, `user/shader_cache`, `user/cache`, and the active OunceVK cache files.

## Useful make targets

```sh
make setup     # Fetch pinned sources and install the local .NET SDK
make image     # Build the Docker development images
make verify    # Verify the supplied original game files
make coreclr   # Build the Switch 2 CoreCLR static runtime
make spine     # Build Spine and godot-cpp
make managed   # Build Switch2Compat.dll
make engine    # Build the complete Godot NRO
make package   # Create a console-ready package with your own game files
make release   # Create an asset-free release and ZIP
make clean     # Remove build and distribution outputs
```

Smoke and probe sources, tools, and targets are local-only under `smoke/` and excluded from this repository. Deployment requires an explicit console endpoint: `tools/build_and_deploy.sh host:port`.

## Updating the game or dependencies

For a new game release:

1. Add a manifest with its game version, PCK size/hash, managed assembly hashes, and exact engine/runtime commits.
2. Review managed API and native extension changes.
3. Update compatibility code without replacing the supplied original assemblies.
4. Rebuild and test startup, Continue, saves, combat, audio, input, return to menu, and clean exit.
5. Keep the previous known-good NRO and configuration available for rollback.

A new Godot or CoreCLR version requires a native compatibility review. A new PCK or `sts2.dll` always requires new manifest hashes.

## License and acknowledgements

Godot, .NET Runtime, and godot-cpp are MIT-licensed. libounce is ISC-licensed; OunceVK and libkaihen retain their respective licenses. devkitPro and its components retain their own licenses.

Slay the Spire 2 and its code, artwork, audio, translations, and other game data are proprietary. They are not included in the asset-free release, except for the homebrew menu icon derived from the supplied application's icon.

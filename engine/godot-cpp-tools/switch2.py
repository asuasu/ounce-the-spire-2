import os

import common_compiler_flags


def options(opts):
    pass


def exists(env):
    return True


def generate(env):
    devkitpro = os.environ.get("DEVKITPRO", "/opt/devkitpro")
    env["CC"] = "aarch64-none-elf-gcc"
    env["CXX"] = "aarch64-none-elf-g++"
    env["LD"] = "aarch64-none-elf-g++"
    env["AR"] = "aarch64-none-elf-ar"
    env["RANLIB"] = "aarch64-none-elf-ranlib"
    env["ENV"]["DEVKITPRO"] = devkitpro
    env["ENV"]["PATH"] = ":".join([
        devkitpro + "/portlibs/switch2/bin",
        devkitpro + "/devkitA64/bin",
        devkitpro + "/tools/bin",
        os.environ["PATH"],
    ])

    arch = ["-mcpu=cortex-a78c+crypto", "-mtp=soft", "-fPIE"]
    env.Prepend(CCFLAGS=arch + ["-ffunction-sections", "-fdata-sections", "-flax-vector-conversions", "-pipe"])
    env.Prepend(LINKFLAGS=arch + ["-specs=" + devkitpro + "/libounce/switch.specs", "-pipe"])
    env.Prepend(CPPPATH=[
        devkitpro + "/portlibs/switch2/include",
        devkitpro + "/libounce/include",
    ])
    env.Append(CPPDEFINES=[
        "__SWITCH__",
        "__SWITCH2__",
        "SWITCH2_ENABLED",
        "HORIZON_ENABLED",
        "UNIX_ENABLED",
        "__UNIX__",
        "PTHREAD_ENABLED",
        "PTHREAD_NO_RENAME",
        ("_FILE_OFFSET_BITS", 64),
    ])
    common_compiler_flags.generate(env)

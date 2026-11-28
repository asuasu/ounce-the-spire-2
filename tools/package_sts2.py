#!/usr/bin/env python3
import argparse
from pathlib import Path
import shutil

NRO_NAME = "STS2.nro"
PCK_NAME = "Slay the Spire 2.pck"
DATA_NAME = "data_sts2_switch2_arm64"


def main():
    root = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser()
    parser.add_argument("--engine", type=Path, default=root / "work/godot/bin" / NRO_NAME)
    parser.add_argument("--pck", type=Path)
    parser.add_argument("--managed-dir", type=Path)
    parser.add_argument("--compat", type=Path, default=root / "runtime/switch2-managed/bin/Release/net9.0/Switch2Compat.dll")
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--release", action="store_true")
    args = parser.parse_args()

    for path in (args.engine, args.compat, root / "assets/override.cfg"):
        if not path.is_file():
            raise SystemExit(f"Missing build input: {path}")
    if not args.release and (not args.pck or not args.managed_dir):
        raise SystemExit("A local package requires --pck and --managed-dir")

    if args.output.exists():
        shutil.rmtree(args.output)
    data_output = args.output / DATA_NAME
    data_output.mkdir(parents=True)
    shutil.copyfile(args.engine, args.output / NRO_NAME)
    shutil.copyfile(root / "assets/override.cfg", args.output / "override.cfg")
    shutil.copyfile(args.compat, data_output / "Switch2Compat.dll")
    shutil.copyfile(root / "README.md", args.output / "README.md")

    if not args.release:
        shutil.copyfile(args.pck, args.output / PCK_NAME)
        managed_files = sorted(list(args.managed_dir.glob("*.dll")) + list(args.managed_dir.glob("*.json")))
        if not managed_files:
            raise SystemExit(f"No managed assemblies found in {args.managed_dir}")
        for source in managed_files:
            shutil.copyfile(source, data_output / source.name)
        print(f"Copied the original PCK and {len(managed_files)} managed files")
        print(f"Console-ready package created: {args.output}")
    else:
        archive = shutil.make_archive(str(args.output), "zip", root_dir=args.output.parent, base_dir=args.output.name)
        print(f"Asset-free release created: {args.output}")
        print(f"Release archive created: {archive}")


if __name__ == "__main__":
    main()

#!/usr/bin/env python3
import argparse
import hashlib
import json
from pathlib import Path


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as source:
        for chunk in iter(lambda: source.read(8 * 1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def verify_file(path, expected_hash, expected_size=None):
    if expected_size is not None and path.stat().st_size != expected_size:
        raise ValueError(f"Size mismatch for {path}: expected {expected_size}, got {path.stat().st_size}")
    actual = sha256(path)
    if actual != expected_hash:
        raise ValueError(f"SHA-256 mismatch for {path}: expected {expected_hash}, got {actual}")
    print(f"Verified {path.name}: {actual}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--manifest", required=True, type=Path)
    parser.add_argument("--pck", required=True, type=Path)
    parser.add_argument("--managed-dir", type=Path)
    args = parser.parse_args()
    manifest = json.loads(args.manifest.read_text())
    verify_file(args.pck, manifest["pck_sha256"], manifest["pck_size"])
    if args.managed_dir:
        verify_file(args.managed_dir / "sts2.dll", manifest["sts2_sha256"])
        verify_file(args.managed_dir / "GodotSharp.dll", manifest["godotsharp_sha256"])
    print(f"Verified Slay the Spire 2 {manifest['game_version']} baseline")


if __name__ == "__main__":
    try:
        main()
    except (OSError, KeyError, ValueError) as error:
        raise SystemExit(str(error))

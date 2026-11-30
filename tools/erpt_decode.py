#!/usr/bin/env python3
"""Summarize console error reports dumped by the Switch 2 engine.

Create sdmc:/switch/sts2/erptdump (with logging enabled); the next launch writes
sdmc:/switch/sts2/reports/: NN.bin (report fields, MessagePack), NN-attachments.bin
(raw attachment list) and NN-A-<name>.bin (attachment contents), plus index.txt.

Usage: tools/erpt_decode.py DIR [--all-fields]

For each report it prints the crash-relevant fields and, for each attachment, its size,
Shannon entropy and leading bytes. Entropy near 8 bits/byte means the attachment is
encrypted (the console's nxdmp crash dump is wrapped with EncryptionKeyV1, an RSA key
blob only Nintendo can open); readable text or structure would show up in the preview.
"""
import math
import pathlib
import struct
import sys

CRASH_FIELDS = (
    "ErrorCode", "ProgramId", "AbortFlag", "ApplicationAbortFlag", "CrashReportFlag",
    "EncryptionKeyGeneration", "NxdmpIsAttached", "SyslogIsAttached", "ApplicationAliveTime",
    "OccurrenceTimestamp", "ReportIdentifier", "RunningApplicationTitle",
)


def unpack(data, i):
    b = data[i]
    if b <= 0x7F:
        return b, i + 1
    if b >= 0xE0:
        return b - 256, i + 1
    if 0x80 <= b <= 0x8F or b in (0xDE, 0xDF):
        if b <= 0x8F:
            n, i = b & 15, i + 1
        else:
            s = 2 if b == 0xDE else 4
            n, i = int.from_bytes(data[i + 1:i + 1 + s], "big"), i + 1 + s
        out = {}
        for _ in range(n):
            k, i = unpack(data, i)
            v, i = unpack(data, i)
            out[k] = v
        return out, i
    if 0x90 <= b <= 0x9F or b in (0xDC, 0xDD):
        if b <= 0x9F:
            n, i = b & 15, i + 1
        else:
            s = 2 if b == 0xDC else 4
            n, i = int.from_bytes(data[i + 1:i + 1 + s], "big"), i + 1 + s
        out = []
        for _ in range(n):
            v, i = unpack(data, i)
            out.append(v)
        return out, i
    if 0xA0 <= b <= 0xBF:
        n = b & 31
        return data[i + 1:i + 1 + n].decode("latin1"), i + 1 + n
    if b in (0xD9, 0xDA, 0xDB):
        s = {0xD9: 1, 0xDA: 2, 0xDB: 4}[b]
        n = int.from_bytes(data[i + 1:i + 1 + s], "big")
        return data[i + 1 + s:i + 1 + s + n].decode("latin1"), i + 1 + s + n
    if b in (0xC4, 0xC5, 0xC6):
        s = {0xC4: 1, 0xC5: 2, 0xC6: 4}[b]
        n = int.from_bytes(data[i + 1:i + 1 + s], "big")
        return bytes(data[i + 1 + s:i + 1 + s + n]), i + 1 + s + n
    if b == 0xC0:
        return None, i + 1
    if b in (0xC2, 0xC3):
        return b == 0xC3, i + 1
    if b in (0xCC, 0xCD, 0xCE, 0xCF):
        s = {0xCC: 1, 0xCD: 2, 0xCE: 4, 0xCF: 8}[b]
        return int.from_bytes(data[i + 1:i + 1 + s], "big"), i + 1 + s
    if b in (0xD0, 0xD1, 0xD2, 0xD3):
        s = {0xD0: 1, 0xD1: 2, 0xD2: 4, 0xD3: 8}[b]
        return int.from_bytes(data[i + 1:i + 1 + s], "big", signed=True), i + 1 + s
    if b == 0xCA:
        return struct.unpack(">f", data[i + 1:i + 5])[0], i + 5
    if b == 0xCB:
        return struct.unpack(">d", data[i + 1:i + 9])[0], i + 9
    raise ValueError(f"unsupported MessagePack byte 0x{b:02x} at {i}")


def entropy(data):
    if not data:
        return 0.0
    counts = [0] * 256
    for b in data:
        counts[b] += 1
    return -sum(c / len(data) * math.log2(c / len(data)) for c in counts if c)


def show(value):
    if isinstance(value, bytes):
        return f"<{len(value)} bytes> {value[:32].hex()}"
    if isinstance(value, list):
        return f"[{len(value)}] {str(value[:8])[:160]}"
    return repr(value)


def preview(data):
    text = data[:160]
    printable = sum(32 <= b < 127 or b in (9, 10, 13) for b in text)
    if text and printable / len(text) > 0.9:
        return text.decode("latin1").replace("\n", "\\n")
    return text[:48].hex()


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    if len(args) != 1:
        sys.exit(__doc__)
    all_fields = "--all-fields" in sys.argv
    root = pathlib.Path(args[0])
    index = root / "index.txt"
    if index.exists():
        print(index.read_text().rstrip())
        print()
    for report in sorted(root.glob("[0-9][0-9].bin")):
        data = report.read_bytes()
        try:
            fields, _ = unpack(data, 0)
        except (ValueError, IndexError) as error:
            print(f"{report.name}: not decodable ({error})")
            continue
        print(f"== {report.name}")
        for key, value in fields.items():
            if all_fields or key in CRASH_FIELDS or key.endswith(("Aarch64", "Backtrace64", "MappedAddr64")):
                print(f"  {key} = {show(value)}")
        for attachment in sorted(root.glob(report.stem + "-[0-9]*-*.bin")):
            blob = attachment.read_bytes()
            print(f"  attachment {attachment.name}: {len(blob)} bytes, "
                  f"entropy {entropy(blob):.2f} bits/byte, {preview(blob)}")


if __name__ == "__main__":
    main()

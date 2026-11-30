#!/usr/bin/env python3
"""Decodes the STS2 crash trail that memkeeper saves after a crash.

    tools/crash_trail.py crash-trail.bin [--calls N] [--notes N] [--all-names]

The file comes from sdmc:/switch/memkeeper/sts2/ (crash-trail.bin, the previous
one in crash-trail.1.bin, snapshot.bin): memkeeper's 128-byte header, then the
game's block (layout in work/godot/platform/switch2/crash_trail_format.h).
Times are in milliseconds before memkeeper wrote the dump, which comes after
the console's crash report, so the game died up to about 100 ms earlier.

Besides the main-thread calls and notes it lists the runtime's recent
suspensions (GCs with their generation) and JIT compiles on all threads, marks
main-thread calls that had a GC inside them, and shows a fatal error the
runtime reported (EEPolicy::HandleFatalError, e.g. a heap verification failure
with [diagnostics] heap_verify=true).
"""
import argparse
import struct
import sys

KEEPER = struct.Struct("<8sIIQIIQQQQ32s32s")
KEEPER_REASONS = {1: "connection lost (the game died)", 2: "closed without release", 3: "snapshot"}

HEADER = struct.Struct("<8sIIQQQIIIIIIIIQQIIQQQQIIQIIIIQQQQIIQ256s")
STATES = {1: "running", 2: "clean exit"}
KINDS = {1: "call", 2: "delegate", 3: "await", 4: "async", 5: "mark"}
SUSPEND_REASONS = {
    0: "other", 1: "GC", 2: "appdomain shutdown", 3: "rejit", 4: "shutdown",
    5: "debugger", 6: "GC prep", 7: "debugger sweep", 8: "profiler",
}
CALL = struct.Struct("<QQIHHII")
NOTE = struct.Struct("<QII48s")
SUSPEND = struct.Struct("<QQIIHHI")
JIT = struct.Struct("<QQIHHII96s")
TIERS = {0: "opt", 1: "tier0", 2: "tier1", 3: "osr", 4: "instr"}
FATAL_CODES = {
    0x80131506: "COR_E_EXECUTIONENGINE (internal runtime error; heap verification failures land here)",
    0x80131623: "COR_E_FAILFAST (Environment.FailFast)",
    0x800703E9: "COR_E_STACKOVERFLOW",
    0xC0000005: "access violation",
    0x8007000E: "out of memory",
}


def text(raw):
    return raw.split(b"\0", 1)[0].decode("utf-8", "replace")


class Trail:
    def __init__(self, data):
        if len(data) < KEEPER.size:
            raise ValueError("shorter than memkeeper's header")
        (magic, header_size, _, payload_size, reason, _, pid, register_tick,
         dump_tick, frequency, tag, _) = KEEPER.unpack_from(data)
        if magic != b"MEMKEEP1":
            raise ValueError(f"not a memkeeper dump (magic {magic!r})")
        self.reason = reason
        self.pid = pid
        self.tag = text(tag)
        self.dump_tick = dump_tick
        self.keeper_frequency = frequency
        self.register_tick = register_tick
        self.block = data[header_size:header_size + payload_size]

        fields = HEADER.unpack_from(self.block)
        (magic, self.version, _, self.block_size, self.frequency, self.open_tick, self.state,
         self.main_count, self.note_count, self.main_offset, self.note_offset, self.names_offset,
         self.names_size, self.names_used, self.main_next, self.note_next, self.main_depth,
         self.main_thread, self.frame, self.frame_tick, self.suspend_count, self.suspend_tick,
         self.suspend_reason, self.suspend_thread, self.gc_count, self.suspend_offset,
         self.suspend_ring, self.jit_offset, self.jit_ring, self.suspend_next, self.jit_next, _,
         self.fatal_tick, self.fatal_code, self.fatal_thread, self.fatal_address, fatal_text) = fields
        self.fatal_text = text(fatal_text)
        if magic != b"STS2TRL1":
            raise ValueError(f"not an STS2 trail (magic {magic!r})")
        if self.version != 2:
            raise ValueError(f"trail version {self.version}; this reader knows 2 "
                             "(version 1: tools/crash_trail.py from before 2026-11-30 evening)")

    def ms(self, tick):
        """Milliseconds before the dump (negative: earlier)."""
        return (tick - self.dump_tick) * 1000.0 / self.frequency

    def name(self, ident):
        if ident == 0:
            return "?"
        offset = self.names_offset + ident - 1
        (length,) = struct.unpack_from("<H", self.block, offset)
        return self.block[offset + 2:offset + 2 + length].decode("utf-8", "replace")

    def calls(self):
        """Valid main-thread records, newest first."""
        out = []
        first = max(0, self.main_next - self.main_count)
        for number in range(self.main_next - 1, first - 1, -1):
            index = number % self.main_count
            enter, leave, ident, kind, depth, frame, sequence = CALL.unpack_from(
                self.block, self.main_offset + index * CALL.size)
            if sequence != (number + 1) & 0xFFFFFFFF:
                continue
            out.append((number, enter, leave, ident, kind, depth, frame))
        return out

    def notes(self):
        out = []
        first = max(0, self.note_next - self.note_count)
        for number in range(self.note_next - 1, first - 1, -1):
            index = number % self.note_count
            tick, sequence, thread, raw = NOTE.unpack_from(self.block, self.note_offset + index * NOTE.size)
            if sequence != (number + 1) & 0xFFFFFFFF:
                continue
            out.append((tick, thread, text(raw)))
        return out

    def suspensions(self):
        """Valid runtime suspensions, newest first: (begin, end, reason, thread, gen)."""
        out = []
        first = max(0, self.suspend_next - self.suspend_ring)
        for number in range(self.suspend_next - 1, first - 1, -1):
            begin, end, reason, thread, gen, _, sequence = SUSPEND.unpack_from(
                self.block, self.suspend_offset + (number % self.suspend_ring) * SUSPEND.size)
            if sequence == (number + 1) & 0xFFFFFFFF:
                out.append((begin, end, reason, thread, None if gen == 0xFFFF else gen))
        return out

    def compiles(self):
        """Valid JIT records, newest first: (begin, end, thread, tier, failed, name)."""
        out = []
        first = max(0, self.jit_next - self.jit_ring)
        for number in range(self.jit_next - 1, first - 1, -1):
            begin, end, thread, tier, failed, sequence, _, raw = JIT.unpack_from(
                self.block, self.jit_offset + (number % self.jit_ring) * JIT.size)
            if sequence == (number + 1) & 0xFFFFFFFF:
                out.append((begin, end, thread, tier, failed, text(raw)))
        return out


def describe_suspension(trail, record):
    begin, end, reason, thread, gen = record
    what = SUSPEND_REASONS.get(reason, f"reason {reason}")
    if gen is not None:
        what += f" gen{gen}"
    if end:
        timing = f"{trail.ms(begin):10.1f} ms  {(end - begin) * 1000.0 / trail.frequency:7.2f} ms"
    else:
        timing = f"{trail.ms(begin):10.1f} ms  {'RUNNING':>10}"
    return f"  {timing}  thread {thread:<6} {what}"


def describe_compile(trail, record):
    begin, end, thread, tier, failed, name = record
    if end:
        timing = f"{trail.ms(begin):10.1f} ms  {(end - begin) * 1000.0 / trail.frequency:7.2f} ms"
    else:
        timing = f"{trail.ms(begin):10.1f} ms  {'COMPILING':>10}"
    return f"  {timing}  thread {thread:<6} {TIERS.get(tier, tier):6} {'FAILED ' if failed else ''}{name}"


def overlaps(record_begin, record_end, suspensions):
    """Suspensions that ran inside a main-thread call (end 0: still running)."""
    hits = []
    for begin, end, reason, _, gen in suspensions:
        if begin >= record_begin and (record_end == 0 or begin <= record_end):
            hits.append(SUSPEND_REASONS.get(reason, str(reason)) + (f" gen{gen}" if gen is not None else ""))
    return hits[::-1]


def describe_call(trail, record, indent="", suspensions=()):
    _, enter, leave, ident, kind, depth, frame = record
    kind_name = KINDS.get(kind, f"kind{kind}")
    if leave:
        timing = f"{trail.ms(enter):10.1f} ms  {(leave - enter) * 1000.0 / trail.frequency:7.2f} ms"
    else:
        timing = f"{trail.ms(enter):10.1f} ms  {'RUNNING':>10}"
    line = f"{indent}{timing}  f{frame:<6} {'  ' * depth}{kind_name:8} {trail.name(ident)}"
    hits = overlaps(enter, leave, suspensions)
    if hits:
        line += f"   <- {', '.join(hits)} inside"
    return line


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("dump")
    parser.add_argument("--calls", type=int, default=60, help="recent main-thread calls to list (default 60)")
    parser.add_argument("--notes", type=int, default=30, help="recent notes to list (default 30)")
    parser.add_argument("--suspensions", type=int, default=12, help="recent GCs and other suspensions (default 12)")
    parser.add_argument("--compiles", type=int, default=30, help="recent JIT compiles, all threads (default 30)")
    args = parser.parse_args()

    with open(args.dump, "rb") as f:
        data = f.read()
    try:
        trail = Trail(data)
    except (ValueError, struct.error) as error:
        print(f"{args.dump}: {error}", file=sys.stderr)
        return 1

    uptime = (trail.dump_tick - trail.open_tick) / trail.frequency
    print(f"dump: {KEEPER_REASONS.get(trail.reason, trail.reason)}, tag {trail.tag}, pid {trail.pid}, "
          f"game ran {uptime:.1f} s")
    print(f"trail: {STATES.get(trail.state, trail.state)}, frame {trail.frame} started "
          f"{-trail.ms(trail.frame_tick):.1f} ms before the dump, main thread {trail.main_thread}, "
          f"{trail.main_depth} call(s) open")
    if trail.fatal_tick:
        print(f"RUNTIME FATAL ERROR {-trail.ms(trail.fatal_tick):.1f} ms before the dump on thread "
              f"{trail.fatal_thread}: 0x{trail.fatal_code:08x} "
              f"{FATAL_CODES.get(trail.fatal_code, '')} at 0x{trail.fatal_address:x}")
        if trail.fatal_text:
            print(f"  {trail.fatal_text}")
    if trail.suspend_tick:
        print(f"RUNTIME SUSPENDED: {SUSPEND_REASONS.get(trail.suspend_reason, trail.suspend_reason)} "
              f"by thread {trail.suspend_thread}, since {-trail.ms(trail.suspend_tick):.1f} ms before the dump")
    else:
        print(f"runtime running; {trail.suspend_count} suspensions ({trail.gc_count} for GC)")

    suspensions = trail.suspensions()
    if suspensions:
        last_end = next((end for _, end, _, _, _ in suspensions if end), 0)
        if last_end:
            print(f"last suspension ended {-trail.ms(last_end):.1f} ms before the dump")
    print(f"\nLast {min(args.suspensions, len(suspensions))} runtime suspensions (newest last): "
          f"ms before dump, duration, thread, reason")
    for record in reversed(suspensions[:args.suspensions]):
        print(describe_suspension(trail, record))

    compiles = trail.compiles()
    running = [record for record in compiles if record[1] == 0]
    print(f"\nCompiling now: {len(running)}")
    for record in running:
        print(describe_compile(trail, record))
    print(f"\nLast {min(args.compiles, len(compiles))} JIT compiles of {trail.jit_next} (newest last): "
          f"ms before dump, duration, thread, tier, method")
    for record in reversed(compiles[:args.compiles]):
        print(describe_compile(trail, record))

    calls = trail.calls()
    open_calls = [record for record in calls if record[2] == 0]
    print("\nOpen calls on the main thread (outermost first):")
    if not open_calls:
        print("  none")
    for record in sorted(open_calls, key=lambda r: r[0]):
        print(describe_call(trail, record, "  ", suspensions))

    print(f"\nLast {min(args.calls, len(calls))} main-thread calls (newest last): "
          f"ms before dump, duration, frame, kind, name")
    for record in reversed(calls[:args.calls]):
        print(describe_call(trail, record, "  ", suspensions))

    notes = trail.notes()
    print(f"\nLast {min(args.notes, len(notes))} notes (newest last):")
    for tick, thread, note in reversed(notes[:args.notes]):
        print(f"  {trail.ms(tick):10.1f} ms  thread {thread:<6} {note}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

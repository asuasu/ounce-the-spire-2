using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Godot;

namespace Switch2Compat;

// The managed half of the crash trail (Godot platform/switch2/crash_trail.h): names delegates
// and await resumes for the engine's records, records each async continuation the game's
// synchronization context runs (CsProfiler.ExecutePendingContinuations), and notes screen
// changes and startup stages. memkeeper writes the trail to
// sdmc:/switch/memkeeper/sts2/crash-trail.bin when the game dies; tools/crash_trail.py reads it.
// Without memkeeper the engine leaves the trail off and every call here returns at once.
internal static unsafe class CrashTrail
{
    // TrailKind in crash_trail_format.h.
    private const uint KindContinuation = 4;

    [DllImport("libSystem.Native", EntryPoint = "Switch2_TrailActive")]
    private static extern int ActiveNative();

    [DllImport("libSystem.Native", EntryPoint = "Switch2_TrailIntern")]
    private static extern uint InternNative(byte* text, nuint length);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_TrailEnter"), SuppressGCTransition]
    private static extern uint EnterNative(uint kind, uint name);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_TrailLeave"), SuppressGCTransition]
    private static extern void LeaveNative(uint token);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_TrailNote")]
    private static extern void NoteNative([MarshalAs(UnmanagedType.LPUTF8Str)] string text);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_TrailSetNamer")]
    private static extern void SetNamerNative(IntPtr namer);

    private static FieldInfo? awaiterContinuation;
    private static readonly Dictionary<(IntPtr, IntPtr), uint> Ids = new();
    private static object? lastRoot, lastRoom, lastScreen;

    internal static bool Active { get; private set; }

    // Bootstrap. The engine opened the trail (or not) before the runtime started.
    internal static void Initialize()
    {
        try
        {
            Active = ActiveNative() != 0;
            if (!Active)
                return;
            awaiterContinuation = typeof(SignalAwaiter).GetField("_continuation", BindingFlags.Instance | BindingFlags.NonPublic);
            SetNamerNative((IntPtr)(delegate* unmanaged<IntPtr, int, uint>)&Namer);
            Note("managed bootstrap");
        }
        catch (Exception ex)
        {
            Active = false;
            Console.Error.WriteLine($"STS2 TRAIL: managed side off: {ex.Message}");
        }
    }

    internal static void Note(string text)
    {
        if (Active)
            NoteNative(text);
    }

    // Main thread: the token for Leave, or 0.
    internal static uint EnterContinuation(Delegate work) => Active ? EnterNative(KindContinuation, IdOf(work)) : 0;

    internal static void Leave(uint token)
    {
        if (token != 0)
            LeaveNative(token);
    }

    // Main thread, every frame (from TransitionGc): notes root scene, room and capstone changes.
    internal static void Screens(object? root, object? room, object? screen)
    {
        if (!Active || (ReferenceEquals(root, lastRoot) && ReferenceEquals(room, lastRoom) && ReferenceEquals(screen, lastScreen)))
            return;
        lastRoot = root;
        lastRoom = room;
        lastScreen = screen;
        NoteNative($"screen {GameScreens.Name(root)}/{GameScreens.Name(room)}/{GameScreens.Name(screen)}");
    }

    // The engine asks for a name ID for a delegate (kind 0) or a SignalAwaiter (kind 1)
    // GCHandle when it records the call. Main thread; must not throw.
    [UnmanagedCallersOnly]
    private static uint Namer(IntPtr handle, int kind)
    {
        try
        {
            object? target = GCHandle.FromIntPtr(handle).Target;
            Delegate? d = kind == 1 ? awaiterContinuation?.GetValue(target) as Delegate : target as Delegate;
            return d != null ? IdOf(d) : 0;
        }
        catch
        {
            return 0;
        }
    }

    // Main thread only (the engine's records and the continuation loop both run there).
    private static uint IdOf(Delegate d)
    {
        var key = CsProfiler.KeyOf(d);
        if (Ids.TryGetValue(key, out uint id))
            return id;
        id = Intern(CsProfiler.NameOf(d));
        Ids[key] = id;
        return id;
    }

    private static uint Intern(string name)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(name);
        fixed (byte* text = utf8)
            return InternNative(text, (nuint)utf8.Length);
    }
}

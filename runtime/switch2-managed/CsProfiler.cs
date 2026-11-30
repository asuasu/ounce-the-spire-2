using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Godot;

namespace Switch2Compat;

// Names slow C# work for the pipeline stall log's cs-top list. The engine times every Godot-to-C#
// call; for signal delegates and SignalAwaiter resumes over SlowUsec it asks Describe for the
// game method behind the call. Async continuations queued on Godot's synchronization context
// all run inside one frame callback, so ExecutePendingContinuations is replaced with a copy that
// times each continuation and reports slow ones to the engine.
internal static unsafe class CsProfiler
{
    private const ulong SlowUsec = 1000;

    private static FieldInfo? queueField;
    private static FieldInfo? awaiterContinuation;
    private static object? queue;
    private static volatile bool enabled;
    private static long slowTimestampTicks;
    private static readonly Dictionary<(IntPtr, IntPtr), string> Names = new();

    // Bootstrap: replace the continuation loop early, before its caller is recompiled. Only when
    // something uses it: the stall log (`[logging] pipeline_stalls=true`) or the crash trail.
    internal static void Initialize()
    {
        if (!OverrideConfig.Flag("logging", "pipeline_stalls", false) && !CrashTrail.Active)
            return;
        Type context = typeof(GodotSynchronizationContext);
        queueField = context.GetField("_queue", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo? source = context.GetMethod(nameof(GodotSynchronizationContext.ExecutePendingContinuations),
            BindingFlags.Instance | BindingFlags.Public, Type.EmptyTypes);
        if (queueField == null || source == null ||
            queueField.FieldType != typeof(BlockingCollection<(SendOrPostCallback Callback, object State)>))
        {
            Console.Error.WriteLine("STS2 COMPAT: GodotSynchronizationContext layout differs; async steps not timed");
            return;
        }
        MethodInfo target = typeof(CsProfiler).GetMethod(nameof(ExecutePendingContinuations),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(source, target);
        awaiterContinuation = typeof(SignalAwaiter).GetField("_continuation", BindingFlags.Instance | BindingFlags.NonPublic);
    }

    // Main thread, when the stall log is on.
    internal static void Enable()
    {
        slowTimestampTicks = (long)(SlowUsec * (ulong)Stopwatch.Frequency / 1_000_000);
        try
        {
            Bootstrap.CsSetDescriber((IntPtr)(delegate* unmanaged<IntPtr, int, byte*, int, int>)&Describe, SlowUsec);
            enabled = true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 STALLS: slow-call naming unavailable: {ex.Message}");
        }
    }

    // Same as GodotSynchronizationContext.ExecutePendingContinuations, plus timing when enabled.
    private static void ExecutePendingContinuations(GodotSynchronizationContext self)
    {
        var items = (BlockingCollection<(SendOrPostCallback Callback, object State)>)(queue ??= queueField!.GetValue(self)!);
        if (!ReferenceEquals(queueField!.GetValue(self), items))
            items = (BlockingCollection<(SendOrPostCallback Callback, object State)>)(queue = queueField.GetValue(self)!);
        while (items.TryTake(out var workItem))
        {
            if (!enabled && !CrashTrail.Active)
            {
                workItem.Callback(workItem.State);
                continue;
            }
            Delegate work = workItem.State is Delegate posted ? posted : workItem.Callback;
            uint trail = CrashTrail.EnterContinuation(work);
            long start = Stopwatch.GetTimestamp();
            try
            {
                workItem.Callback(workItem.State);
            }
            finally
            {
                CrashTrail.Leave(trail);
            }
            if (!enabled)
                continue;
            long elapsed = Stopwatch.GetTimestamp() - start;
            if (elapsed >= slowTimestampTicks)
                Bootstrap.CsNote(NameOf(work), (ulong)(elapsed * 1_000_000 / Stopwatch.Frequency));
        }
    }

    // kind 0: a delegate's GCHandle (Godot signal or deferred call into C#);
    // kind 1: a SignalAwaiter's GCHandle (an await ToSignal resuming).
    [UnmanagedCallersOnly]
    private static int Describe(IntPtr handle, int kind, byte* buffer, int length)
    {
        try
        {
            object? target = GCHandle.FromIntPtr(handle).Target;
            Delegate? d = kind == 1 ? awaiterContinuation?.GetValue(target) as Delegate : target as Delegate;
            if (d == null)
                return 0;
            byte[] utf8 = Encoding.UTF8.GetBytes(NameOf(d));
            int n = Math.Min(utf8.Length, length);
            Marshal.Copy(utf8, 0, (IntPtr)buffer, n);
            return n;
        }
        catch
        {
            return 0;
        }
    }

    // A delegate bound to another delegate's Invoke (Callable.From(action)) stands for the inner one.
    private static Delegate Unwrap(Delegate d)
    {
        for (int depth = 0; depth < 4 && d.Target is Delegate inner && d.Method.Name == "Invoke"; depth++)
            d = inner;
        return d;
    }

    // Identifies what NameOf names: the method and the target's type.
    internal static (IntPtr, IntPtr) KeyOf(Delegate d)
    {
        d = Unwrap(d);
        return (d.Method.MethodHandle.Value, d.Target?.GetType().TypeHandle.Value ?? IntPtr.Zero);
    }

    // "Type.Method" for a delegate; async state machines and lambdas get their source method.
    internal static string NameOf(Delegate d)
    {
        d = Unwrap(d);
        object? target = d.Target;
        MethodInfo method = d.Method;
        var key = (method.MethodHandle.Value, target?.GetType().TypeHandle.Value ?? IntPtr.Zero);
        lock (Names)
        {
            if (Names.TryGetValue(key, out string? cached))
                return cached;
        }
        string name;
        Type? box = target?.GetType();
        if (box != null && box.Name.StartsWith("AsyncStateMachineBox", StringComparison.Ordinal) && box.IsGenericType)
        {
            Type[] args = box.GetGenericArguments();
            name = StateMachineName(args[^1]);
        }
        else if (target is IAsyncStateMachine machine)
        {
            name = StateMachineName(machine.GetType());
        }
        else
        {
            name = $"{TypeName(method.DeclaringType)}.{MethodName(method.Name)}";
        }
        lock (Names)
            Names[key] = name;
        return name;
    }

    // <StartCombat>d__12 nested in NCombatRoom -> NCombatRoom.StartCombat
    private static string StateMachineName(Type stateMachine)
    {
        return $"{TypeName(stateMachine.DeclaringType)}.{MethodName(stateMachine.Name)}";
    }

    // Compiler-generated closure classes (<>c, <>c__DisplayClass12_0) stand for their outer type.
    private static string TypeName(Type? type)
    {
        while (type != null && type.Name.StartsWith('<') && type.DeclaringType != null)
            type = type.DeclaringType;
        return type?.Name ?? "?";
    }

    // <OnClosed>b__12_0 -> OnClosed (lambda); <StartCombat>d__12 -> StartCombat
    private static string MethodName(string name)
    {
        if (name.Length > 1 && name[0] == '<')
        {
            int end = name.IndexOf('>');
            if (end > 1)
            {
                string inner = name.Substring(1, end - 1);
                return name.AsSpan(end + 1).StartsWith("b__") ? inner + "(lambda)" : inner;
            }
        }
        return name;
    }
}

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Switch2Compat;

public static class Bootstrap
{
    [DllImport("libSystem.Native", EntryPoint = "Switch2_PatchManagedMethod")]
    private static extern int PatchManagedMethod(nint source, nint target);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_RequestPipelineCacheSave")]
    private static extern void RequestPipelineCacheSaveNative();

    [DllImport("libSystem.Native", EntryPoint = "Switch2_PipelineCacheSaves")]
    private static extern uint PipelineCacheSavesNative();

    // Asks the engine to save the PSO cache at the next frame (a safe point).
    internal static void RequestPipelineCacheSave()
    {
        try
        {
            RequestPipelineCacheSaveNative();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 COMPAT: PSO save request failed: {ex.Message}");
        }
    }

    // Number of PSO cache saves the engine has finished.
    internal static uint PipelineCacheSaves() => PipelineCacheSavesNative();

    [DllImport("libSystem.Native", EntryPoint = "Switch2_JitStats")]
    private static extern int JitStatsNative([Out] ulong[] values, int count);

    // Cumulative kaiHEN JIT call costs (see switch2_jit_stats in coreclr_doublemapping.cpp).
    // Returns the number of values filled.
    internal static int JitStats(ulong[] values) => JitStatsNative(values, values.Length);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_JitSplit")]
    private static extern int JitSplitNative([Out] ulong[] values, int count);

    // JIT counters (see switch2_jit_split in CoreCLR's jitinterface.cpp): tick frequency, compiles,
    // compileMethod ticks, main-thread compiles and ticks. The first call marks the calling thread
    // as the main thread, whose compiles the recorder (JitRecord) collects.
    internal static int JitSplit(ulong[] values) => JitSplitNative(values, values.Length);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_CsStats")]
    private static extern int CsStatsNative([Out] ulong[] values, int count);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_CsFrameTop")]
    private static extern int CsFrameTopNative([Out] byte[] buffer, int length, int maxEntries);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_CsFrameMark")]
    private static extern void CsFrameMarkNative();

    // Godot-to-C# call time on the main thread and delete-queue flush costs (see
    // switch2_cs_stats in the engine's gd_mono_cache.cpp): tick frequency, C# ticks, C# calls,
    // flushes, objects deleted, flush ticks, C# ticks inside flushes.
    internal static int CsStats(ulong[] values) => CsStatsNative(values, values.Length);

    // The C# entries with the most time since the last CsFrameMark, as "Class.Method=ms/calls".
    internal static string CsFrameTop(byte[] buffer, int maxEntries)
    {
        int length = CsFrameTopNative(buffer, buffer.Length, maxEntries);
        return length > 0 ? System.Text.Encoding.UTF8.GetString(buffer, 0, length) : "";
    }

    internal static void CsFrameMark() => CsFrameMarkNative();

    [DllImport("libSystem.Native", EntryPoint = "Switch2_CsSetDescriber")]
    private static extern void CsSetDescriberNative(IntPtr describer, ulong slowUsec);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_CsNote")]
    private static extern void CsNoteNative([MarshalAs(UnmanagedType.LPUTF8Str)] string name, ulong usec);

    internal static void CsSetDescriber(IntPtr describer, ulong slowUsec) => CsSetDescriberNative(describer, slowUsec);

    internal static void CsNote(string name, ulong usec) => CsNoteNative(name, usec);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_JitRecord")]
    private static extern void JitRecordNative(int enable);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_JitTake")]
    private static extern int JitTakeNative([Out] ulong[] values, int max, out uint dropped);

    // Main-thread JIT compiles recorded by the runtime (see switch2_jit_take in jitinterface.cpp).
    internal static void JitRecord(bool enable) => JitRecordNative(enable ? 1 : 0);

    // Fills values with (MethodDesc*, MethodTable*, flags) triples; returns the number taken.
    internal static int JitTake(ulong[] values, out uint dropped) => JitTakeNative(values, values.Length / 3, out dropped);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_DisconnectPoolSignals")]
    private static extern int DisconnectPoolSignalsNative(IntPtr node);

    // Disconnects a pooled node's and its children's signals natively (see NodePoolFreeFix);
    // returns the connections visited, or -1 when the object is not a Node.
    internal static int DisconnectPoolSignals(IntPtr node) => DisconnectPoolSignalsNative(node);

    [UnmanagedCallersOnly(EntryPoint = "switch2_compat_initialize")]
    public static int Initialize()
    {
        try
        {
            AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            {
                Console.Error.WriteLine($"STS2 UNHANDLED: {eventArgs.ExceptionObject}");
            };
            TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
            {
                Console.Error.WriteLine($"STS2 UNOBSERVED TASK: {eventArgs.Exception}");
            };
            Assembly gameAssembly = Assembly.Load("sts2");
            MethodInfo source = gameAssembly.GetType("MegaCrit.Sts2.Core.Debug.GitHelper", throwOnError: true)!
                .GetMethod("Initialize", BindingFlags.Public | BindingFlags.Static)!;
            MethodInfo target = typeof(Bootstrap).GetMethod(nameof(SkipGitInitialize),
                BindingFlags.NonPublic | BindingFlags.Static)!;
            RuntimeHelpers.PrepareMethod(source.MethodHandle);
            RuntimeHelpers.PrepareMethod(target.MethodHandle);
            if (PatchManagedMethod(source.MethodHandle.Value, target.MethodHandle.Value) != 1)
            {
                Console.Error.WriteLine("STS2 COMPAT: GitHelper redirect failed");
                return 1;
            }
            Console.WriteLine("STS2 COMPAT: GitHelper debug task disabled");

            MethodInfo networkPrewarm = gameAssembly.GetType("MegaCrit.Sts2.Core.Helpers.OneTimeInitialization", throwOnError: true)!
                .GetMethod("PrewarmJit", BindingFlags.NonPublic | BindingFlags.Static)!;
            MethodInfo skipNetworkPrewarm = typeof(Bootstrap).GetMethod(nameof(SkipNetworkPrewarm),
                BindingFlags.NonPublic | BindingFlags.Static)!;
            Redirect(networkPrewarm, skipNetworkPrewarm);
            Console.WriteLine("STS2 COMPAT: offline network JIT prewarm skipped");

            MerchantRelicAnimationFix.Initialize(gameAssembly);
            Switch2ControllerLayout.Initialize();
            StaticPipelineWarmup.Initialize(gameAssembly);
            VfxLoadingFix.Initialize(gameAssembly);
            MainMenuLoadingFix.Initialize(gameAssembly);
            ContinueLoadingFix.Initialize(gameAssembly);
            CombatPileReleaseFix.Initialize();
            NodePoolFreeFix.Initialize();
            // The trail first: the profiler's continuation hook is installed only when one of
            // the stall log or the trail is on.
            CrashTrail.Initialize();
            CsProfiler.Initialize();
            // No Godot API may be called here: GodotSharp's native interop is set up only after
            // this bootstrap returns. PipelineStallLog starts later, from the Common load.
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 COMPAT: initialization failed: {ex}");
            return 1;
        }
    }

    internal static void Redirect(MethodInfo source, MethodInfo target)
    {
        RuntimeHelpers.PrepareMethod(source.MethodHandle);
        RuntimeHelpers.PrepareMethod(target.MethodHandle);
        if (PatchManagedMethod(source.MethodHandle.Value, target.MethodHandle.Value) != 1)
            throw new InvalidOperationException($"Failed to redirect {source.DeclaringType?.FullName}.{source.Name}");
    }

    private static Task SkipGitInitialize()
    {
        return Task.CompletedTask;
    }

    private static void SkipNetworkPrewarm()
    {
    }
}

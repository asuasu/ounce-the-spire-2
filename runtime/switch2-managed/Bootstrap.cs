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

    [DllImport("libSystem.Native", EntryPoint = "Switch2_JitEeApis")]
    private static extern int JitEeApisNative([Out] ulong[]? calls, [Out] ulong[]? ticks, int count);

    [DllImport("libSystem.Native", EntryPoint = "Switch2_JitEeApiName")]
    private static extern IntPtr JitEeApiNameNative(int index);

    // JIT compile split (see switch2_jit_split in CoreCLR's jitinterface.cpp):
    // tick frequency, compiles, compileMethod ticks, EE callbacks, EE callback ticks.
    internal static int JitSplit(ulong[] values) => JitSplitNative(values, values.Length);

    // Per JIT-to-EE callback cumulative calls and ticks; returns the callback count.
    internal static int JitEeApis(ulong[]? calls, ulong[]? ticks) =>
        JitEeApisNative(calls, ticks, Math.Min(calls?.Length ?? 0, ticks?.Length ?? 0));

    internal static string? JitEeApiName(int index) => Marshal.PtrToStringAnsi(JitEeApiNameNative(index));

    [UnmanagedCallersOnly(EntryPoint = "switch2_compat_initialize")]
    public static int Initialize()
    {
        try
        {
            AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            {
                Console.Error.WriteLine($"STS2 UNHANDLED: {eventArgs.ExceptionObject}");
            };
            AppDomain.CurrentDomain.FirstChanceException += (_, eventArgs) =>
            {
                string text = eventArgs.Exception.ToString();
                if (text.Contains("Merchant", StringComparison.Ordinal) ||
                    text.Contains("Shop", StringComparison.Ordinal) ||
                    text.Contains("Relic", StringComparison.Ordinal) ||
                    eventArgs.Exception is StackOverflowException)
                {
                    Console.Error.WriteLine($"STS2 SHOP EXCEPTION: {text}");
                }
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

    internal static void Restore(MethodInfo source)
    {
        RuntimeHelpers.PrepareMethod(source.MethodHandle);
        if (PatchManagedMethod(source.MethodHandle.Value, source.MethodHandle.Value) != 1)
            throw new InvalidOperationException($"Failed to restore {source.DeclaringType?.FullName}.{source.Name}");
    }

    private static Task SkipGitInitialize()
    {
        return Task.CompletedTask;
    }

    private static void SkipNetworkPrewarm()
    {
    }
}

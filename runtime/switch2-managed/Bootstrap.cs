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

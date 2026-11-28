using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.TestSupport;

namespace Switch2Compat;

internal static class MainMenuLoadingFix
{
    internal static void Initialize(Assembly gameAssembly)
    {
        Type preload = gameAssembly.GetType("MegaCrit.Sts2.Core.Assets.PreloadManager", throwOnError: true)!;
        MethodInfo source = preload.GetMethod("LoadMainMenuEssentials", BindingFlags.Public | BindingFlags.Static)!;
        MethodInfo target = typeof(MainMenuLoadingFix).GetMethod(nameof(LoadMainMenuEssentials),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(source, target);
        Console.WriteLine("STS2 COMPAT: MainMenuEssentials uses synchronous loading");
    }

    private static Task LoadMainMenuEssentials()
    {
        if (TestMode.IsOn || !PreloadManager.Enabled)
            return Task.CompletedTask;

        var stopwatch = Stopwatch.StartNew();
        IReadOnlySet<string> required = AssetSets.MainMenuEssentials;
        IReadOnlySet<string> loaded = PreloadManager.Cache.GetLoadedCacheAssets();
        string[] needed = required.Except(loaded).ToArray();
        // GD.Print reaches the native logger, which counts loading sessions for the CPU
        // boost; Console.WriteLine does not.
        GD.Print($"[INFO] Preloading 'MainMenuEssentials' assets... count={needed.Length} vfx=0");
        try
        {
            PreloadManager.Cache.UnloadAssets(loaded.Except(required));
            foreach (string path in needed)
            {
                Console.WriteLine($"STS2 STARTUP: synchronous load begin path={path}");
                Resource? resource = ResourceLoader.Load<Resource>(path);
                if (resource == null)
                    throw new InvalidOperationException($"Could not load MainMenuEssentials resource: {path}");
                PreloadManager.Cache.SetAsset(path, resource);
                Console.WriteLine($"STS2 STARTUP: synchronous load end path={path} elapsed_ms={stopwatch.ElapsedMilliseconds}");
            }
        }
        finally
        {
            GD.Print($"[INFO] Preloading 'MainMenuEssentials' Complete: assets={needed.Length} time_elapsed={stopwatch.ElapsedMilliseconds}ms");
        }
        Console.WriteLine($"STS2 STARTUP: MainMenuEssentials complete assets={needed.Length} elapsed_ms={stopwatch.ElapsedMilliseconds}");
        return Task.CompletedTask;
    }
}

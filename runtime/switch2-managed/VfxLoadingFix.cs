using System;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Assets;

namespace Switch2Compat;

internal static class VfxLoadingFix
{
    private static FieldInfo? vfxLoadingField;
    private static FieldInfo? currentVfxField;
    private static FieldInfo? vfxQueueField;
    private static FieldInfo? cacheField;
    private static MethodInfo? addToCache;

    internal static void Initialize(Assembly gameAssembly)
    {
        Type sessionType = gameAssembly.GetType("MegaCrit.Sts2.Core.Assets.AssetLoadingSession", throwOnError: true)!;
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        vfxLoadingField = sessionType.GetField("_vfxLoading", fields)!;
        currentVfxField = sessionType.GetField("_currentVfxPath", fields)!;
        vfxQueueField = sessionType.GetField("_vfxScenes", fields)!;
        cacheField = sessionType.GetField("_cache", fields)!;
        addToCache = sessionType.GetMethod("AddToCache", fields)!;
        MethodInfo source = sessionType.GetMethod("ProcessVfxQueue", fields)!;
        MethodInfo target = typeof(VfxLoadingFix).GetMethod(nameof(ProcessVfxQueue),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(source, target);
        Console.WriteLine("STS2 COMPAT: VFX loading uses single-threaded completion");
    }

    private static void ProcessVfxQueue(AssetLoadingSession session)
    {
        string? path = null;
        if ((bool)vfxLoadingField!.GetValue(session)!)
        {
            path = (string?)currentVfxField!.GetValue(session);
        }
        else
        {
            var queue = (System.Collections.Generic.Queue<string>)vfxQueueField!.GetValue(session)!;
            if (queue.Count > 0)
                path = queue.Dequeue();
        }
        if (path == null)
            return;

        currentVfxField!.SetValue(session, path);
        vfxLoadingField!.SetValue(session, true);
        try
        {
            var cache = (System.Collections.Concurrent.ConcurrentDictionary<string, Resource>)cacheField!.GetValue(session)!;
            if (!cache.ContainsKey(path))
            {
                if (path == "res://scenes/vfx/vfx_ghostly_power_up/vfx_ghostly_power_up.tscn")
                {
                    ResourceLoader.Load("res://scenes/vfx/vfx_ghostly_power_up/vfx_ghostly_power_up_3d_back.tscn");
                    ResourceLoader.Load("res://scenes/vfx/vfx_ghostly_power_up/vfx_ghostly_power_up_2d_front.tscn");
                }
                Resource? resource = ResourceLoader.Load(path);
                addToCache!.Invoke(session, new object?[] { resource, path });
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 VFX: synchronous load failed path={path}: {ex}");
        }
        finally
        {
            vfxLoadingField!.SetValue(session, false);
        }
    }
}

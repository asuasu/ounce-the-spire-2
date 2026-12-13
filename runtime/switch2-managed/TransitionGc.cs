using System;
using System.Diagnostics;
using Godot;

namespace Switch2Compat;

// Runs a full (gen2) garbage collection when the root scene or the room changes, a transition
// that already pauses, so fewer gen2 collections land in gameplay (workstation GC with
// gcConcurrent=0 blocks for every collection). With the heap at about 30 MB one takes 15-25 ms.
// GCLatencyMode.LowLatency is not used: it caps the gen0 and gen1 budget at 256 KB
// (low_latency_alloc in gc.cpp), which meant 150-350 collections a minute on the console.
internal static class TransitionGc
{
    // Skip the collection when little has been allocated since the last one.
    private const long MinAllocatedBytes = 32L * 1024 * 1024;

    private static SceneTree? tree;
    private static object? lastRoot, lastRoom;
    private static long allocatedAtLastCollect;
    private static bool broken;

    // Main thread, once Godot APIs are usable (from the Common load).
    internal static void Attach()
    {
        if (tree != null)
            return;
        tree = Engine.GetMainLoop() as SceneTree;
        if (tree == null)
            return;
        allocatedAtLastCollect = GC.GetTotalAllocatedBytes(false);
        FtueInputGuard.Initialize();
        tree.ProcessFrame += OnProcessFrame;
    }

    private static void OnProcessFrame()
    {
        FtueInputGuard.Update();
        if (broken)
            return;
        object? root, room, screen;
        try
        {
            GameScreens.Current(out root, out room, out screen);
            CrashTrail.Screens(root, room, screen);
        }
        catch (Exception ex)
        {
            broken = true;
            Console.Error.WriteLine($"STS2 COMPAT: scene tracking for GC stopped: {ex.Message}");
            return;
        }
        if (ReferenceEquals(root, lastRoot) && ReferenceEquals(room, lastRoom))
            return;
        lastRoot = root;
        lastRoom = room;

        long allocated = GC.GetTotalAllocatedBytes(false);
        long sinceLast = allocated - allocatedAtLastCollect;
        if (sinceLast < MinAllocatedBytes)
            return;
        var watch = Stopwatch.StartNew();
        int gen2Before = GC.CollectionCount(2);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: false);
        watch.Stop();
        allocatedAtLastCollect = GC.GetTotalAllocatedBytes(false);
        PipelineStallLog.Note($"transition-gc gen2+{GC.CollectionCount(2) - gen2Before} {watch.Elapsed.TotalMilliseconds:F1}ms " +
            $"allocated-since={sinceLast / (1024.0 * 1024.0):F0}MB heap={GC.GetTotalMemory(false) / (1024.0 * 1024.0):F0}MB " +
            $"at {GameScreens.Name(root)}/{GameScreens.Name(room)}");
    }
}

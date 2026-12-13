using System;
using System.Threading.Tasks;

namespace Switch2Compat;

// Starts the .NET thread pool during loading instead of at the first save. The game's saves
// write through FileAccessStream.WriteAsync (base Stream.WriteAsync), which runs the write on a
// thread-pool thread; with nothing else using the pool, the first save started its first
// threads (a worker and the gate thread) in the middle of play. Twice the process died right
// then, within a millisecond of those threads starting, while one of them compiled
// Thread.StartCallback and the main thread compiled AwaitUnsafeOnCompleted: on the first event
// choice and when a daily run started. With the stall log on, its writer started the pool at
// the Common load, and no save ever crashed. The cause of the crash is not found; this puts
// the pool's start back at that quiet point.
internal static class ThreadPoolWarmup
{
    // From StaticPipelineWarmup.LoadCommonAndWarmup, behind the loading screen.
    internal static void Start()
    {
        try
        {
            Task.Run(static () => { });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 COMPAT: thread pool warm-up failed: {ex.Message}");
        }
    }
}

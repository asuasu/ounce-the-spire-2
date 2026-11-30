using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;

namespace Switch2Compat;

// Optional log of frames that compiled pipelines or ran long, for finding stalls.
// Off unless override.cfg has `[logging] pipeline_stalls=true`; independent of `enabled`.
// Writes /switch/sts2/pipeline-stalls.log, replaced at each launch.
//
// One line per logged frame:
//   t=<s> frame=<n> ms=<frame> canvas+N mesh+N surface+N draw+N spec+N [pso-save+N] [long]
//     proc=<ms> draw=<ms> other=<ms> phys=<ms> [jit+N/<ms>] [gc<gen>/<ms>] [nodes±N] [res±N] [tex±MB]
// canvas..spec are the pipelines the renderer created in that frame, by source. A created
// pipeline whose shaders the driver had cached costs little; a long frame with new pipelines
// is a driver compile. "long" marks frames of 34 ms or more (two refreshes at 60 Hz).
//
// The frame time is split along the main loop, all on the main thread:
//   proc   SceneTree process: _Process, process_frame handlers, deferred calls
//   draw   RenderingServer draw: canvas/scene rendering, pipeline creation, end of frame,
//          present and the wait for a free swapchain image or frame fence
//   other  after draw until physics: C# await continuations (run by the script frame
//          callback), audio update, the Switch loop's own work and input event dispatch
//   phys   physics steps (_PhysicsProcess) up to the next process
// jit, gc, nodes, res and tex are what happened in the frame: methods JIT-compiled and their
// compile time, garbage collections (highest generation) and their pause, nodes and
// resources created or freed, and texture memory change (a texture load or upload).
// pub+N/<ms>/<KB> is kaiHEN code publication: each finished write to JIT code memory sends
// the staged bytes to RO, which copies them into the executable mapping (an IPC request).
// map+N/<ms> is getting the writable staging for such a write; new+N/<ms> new code
// reservations. These run inside JIT compiles and in stub and precode updates around them.
// jit, ee and gen count the main thread only (the one whose compiles stall frames); the
// summary's jit-all-threads adds background tier-1 recompiles. After jit+N/<ms>, ee=<ms> is the time the JIT spent in callbacks into the runtime (type
// loading, token resolution, method/class queries, code allocation) and gen=<ms> the JIT's own
// work (import, optimization, code generation); jit time not in either is the runtime's work
// around the compile (IL lookup, code publication, bookkeeping). Each summary is followed by a
// "jit-ee top" line: the callbacks that took the most time that minute, as name=ms/calls.
// A "screen=" line is written when the game's root scene, room or capstone screen changes.
internal static class PipelineStallLog
{
    private const string Setting = "logging/pipeline_stalls";
    private const string LogPath = "/switch/sts2/pipeline-stalls.log";
    private const ulong LongFrameUsec = 34_000;
    private const ulong SummaryUsec = 60_000_000;

    private static readonly RenderingServer.RenderingInfo[] Sources =
    {
        RenderingServer.RenderingInfo.PipelineCompilationsCanvas,
        RenderingServer.RenderingInfo.PipelineCompilationsMesh,
        RenderingServer.RenderingInfo.PipelineCompilationsSurface,
        RenderingServer.RenderingInfo.PipelineCompilationsDraw,
        RenderingServer.RenderingInfo.PipelineCompilationsSpecialization,
    };
    private static readonly string[] SourceNames = { "canvas", "mesh", "surface", "draw", "spec" };

    private static readonly object WriteLock = new();
    private static readonly List<string> Pending = new();
    private static readonly ulong[] Counts = new ulong[Sources.Length];
    private static readonly ulong[] Current = new ulong[Sources.Length];
    private static SceneTree? tree;
    private static bool attached;
    private static ulong lastFrameUsec;
    private static ulong lastFlushUsec;
    private static ulong lastSummaryUsec;
    private static ulong frame;
    private static uint psoSaves;
    private static bool suspended;
    private static bool writing;

    // Main loop marks for the frame being measured (0 = not reached yet).
    private static ulong preDrawUsec;
    private static ulong postDrawUsec;
    private static ulong physicsUsec;

    // Values at the start of the frame being measured.
    private static Snapshot last;

    // Root scene, room and capstone screen last reported.
    private static FieldInfo? roomContainerField;
    private static bool contextBroken;
    private static object? lastRoot, lastRoom, lastScreen;

    // Totals since the last summary line.
    private static ulong summaryFrames;
    private static ulong summaryLongFrames;
    private static ulong summaryCompileFrames;
    private static ulong summaryPipelines;
    private static ulong summaryWorstUsec;
    private static ulong summaryLongProc, summaryLongDraw, summaryLongOther, summaryLongPhys;
    private static long summaryJitMethods;
    private static double summaryJitMs;
    private static long summaryAllJitMethods;
    private static double summaryAllJitMs;
    private static int summaryGcs;
    private static double summaryGcMs;
    private static ulong summaryPublishes, summaryPublishTicks, summaryPublishBytes;
    private static ulong summaryMaps, summaryMapTicks;

    private struct Snapshot
    {
        public long JitMethods;     // main thread
        public TimeSpan JitTime;    // main thread
        public long AllJitMethods;  // all threads, including background tier-1 compiles
        public TimeSpan AllJitTime;
        public int Gc0, Gc1, Gc2;
        public TimeSpan GcPause;
        public long Nodes;
        public long Resources;
        public long TextureBytes;
        public ulong PublishCount, PublishTicks, PublishBytes;
        public ulong MapCount, MapTicks;
        public ulong CreateCount, CreateTicks;
        public ulong CompileTicks, EeTicks;
    }

    // switch2_jit_split layout: frequency, compiles, compileMethod ticks, EE calls, EE ticks.
    private static readonly ulong[] SplitValues = new ulong[8];
    private static bool splitAvailable = true;
    private static double splitTickMs;
    private static ulong summaryCompileTicks, summaryEeTicks;
    private static ulong[]? apiCalls, apiTicks, lastApiCalls, lastApiTicks;
    private static string[]? apiNames;

    // switch2_jit_stats layout; see coreclr_doublemapping.cpp.
    private static readonly ulong[] JitValues = new ulong[18];
    private static bool jitStatsAvailable = true;
    private static double tickMs;
    private static ulong largestPublish;
    private static ulong liveMappings;

    internal static bool Enabled { get; private set; }

    // Main thread, once the engine runs (not from Bootstrap.Initialize: Godot APIs are not
    // usable there yet).
    internal static void Initialize()
    {
        if (Enabled || attached)
            return;
        try
        {
            Enabled = ProjectSettings.HasSetting(Setting) && ProjectSettings.GetSetting(Setting).AsBool();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 STALLS: setting unreadable: {ex.Message}");
            Enabled = false;
        }
        if (!Enabled)
            return;
        try
        {
            File.WriteAllText(LogPath, $"STS2 pipeline stall log, started {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC\n");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 STALLS: cannot write {LogPath}: {ex.Message}");
            Enabled = false;
            return;
        }
        Attach();
        Console.WriteLine("STS2 STALLS: pipeline stall log enabled");
    }

    // The static warm-up compiles thousands of pipelines on purpose; it logs only its total.
    internal static void Suspend(bool value, string reason)
    {
        if (!Enabled || suspended == value)
            return;
        suspended = value;
        ReadCounts(Counts);
        lastFrameUsec = Time.GetTicksUsec();
        last = TakeSnapshot();
        Add($"t={Seconds(lastFrameUsec)} {(value ? "paused" : "resumed")} ({reason})");
    }

    private static void Attach()
    {
        tree = Engine.GetMainLoop() as SceneTree;
        if (tree == null)
        {
            Console.Error.WriteLine("STS2 STALLS: no scene tree; log disabled");
            Enabled = false;
            return;
        }
        attached = true;
        roomContainerField = typeof(NRun).GetField("_roomContainer", BindingFlags.Instance | BindingFlags.NonPublic);
        if (roomContainerField == null)
            Console.Error.WriteLine("STS2 STALLS: NRun._roomContainer not found; rooms not reported");
        ReadCounts(Counts);
        psoSaves = Bootstrap.PipelineCacheSaves();
        last = TakeSnapshot();
        lastFrameUsec = lastFlushUsec = lastSummaryUsec = Time.GetTicksUsec();
        tree.ProcessFrame += OnProcessFrame;
        tree.PhysicsFrame += OnPhysicsFrame;
        RenderingServer.FramePreDraw += OnPreDraw;
        RenderingServer.FramePostDraw += OnPostDraw;
    }

    private static void OnPreDraw() => preDrawUsec = Time.GetTicksUsec();

    private static void OnPostDraw() => postDrawUsec = Time.GetTicksUsec();

    private static void OnPhysicsFrame()
    {
        if (physicsUsec == 0)
            physicsUsec = Time.GetTicksUsec();
    }

    // Start of SceneTree process: the previous frame has run from the last call to here
    // (process, draw, the rest of the loop, physics).
    private static void OnProcessFrame()
    {
        ulong now = Time.GetTicksUsec();
        ulong start = lastFrameUsec;
        ulong frameUsec = now - start;
        lastFrameUsec = now;
        frame++;

        ReadCounts(Current);
        uint saves = Bootstrap.PipelineCacheSaves();
        Snapshot snap = TakeSnapshot();
        if (!suspended)
        {
            ReportContext(now);
            LogFrame(now, start, frameUsec, saves, snap);
        }
        Array.Copy(Current, Counts, Counts.Length);
        psoSaves = saves;
        last = snap;
        preDrawUsec = postDrawUsec = physicsUsec = 0;

        if (now - lastFlushUsec >= 1_000_000)
        {
            lastFlushUsec = now;
            Flush();
        }
    }

    private static void LogFrame(ulong now, ulong start, ulong frameUsec, uint saves, Snapshot snap)
    {
        ulong created = 0;
        for (int i = 0; i < Current.Length; i++)
            created += Current[i] - Counts[i];
        uint newSaves = saves - psoSaves;
        bool isLong = frameUsec >= LongFrameUsec;

        // Split [start, now] at the draw and physics marks; a missing mark folds into the
        // bucket before it.
        bool drew = preDrawUsec >= start && postDrawUsec >= preDrawUsec;
        ulong physStart = physicsUsec >= start && (!drew || physicsUsec >= postDrawUsec) ? physicsUsec : now;
        ulong proc, draw, other;
        if (drew)
        {
            proc = preDrawUsec - start;
            draw = postDrawUsec - preDrawUsec;
            other = physStart - postDrawUsec;
        }
        else
        {
            proc = physStart - start;
            draw = 0;
            other = 0;
        }
        ulong phys = now - physStart;

        long jitMethods = snap.JitMethods - last.JitMethods;
        double jitMs = (snap.JitTime - last.JitTime).TotalMilliseconds;
        int gcGen = snap.Gc2 != last.Gc2 ? 2 : snap.Gc1 != last.Gc1 ? 1 : snap.Gc0 != last.Gc0 ? 0 : -1;
        int gcs = (snap.Gc0 - last.Gc0);
        double gcMs = (snap.GcPause - last.GcPause).TotalMilliseconds;

        summaryFrames++;
        summaryPipelines += created;
        summaryJitMethods += jitMethods;
        summaryJitMs += jitMs;
        summaryAllJitMethods += snap.AllJitMethods - last.AllJitMethods;
        summaryAllJitMs += (snap.AllJitTime - last.AllJitTime).TotalMilliseconds;
        summaryGcs += gcs;
        summaryGcMs += gcMs;
        summaryPublishes += snap.PublishCount - last.PublishCount;
        summaryPublishTicks += snap.PublishTicks - last.PublishTicks;
        summaryPublishBytes += snap.PublishBytes - last.PublishBytes;
        summaryMaps += snap.MapCount - last.MapCount;
        summaryMapTicks += snap.MapTicks - last.MapTicks;
        summaryCompileTicks += snap.CompileTicks - last.CompileTicks;
        summaryEeTicks += snap.EeTicks - last.EeTicks;
        if (isLong)
        {
            summaryLongFrames++;
            summaryLongProc += proc;
            summaryLongDraw += draw;
            summaryLongOther += other;
            summaryLongPhys += phys;
        }
        if (created > 0)
            summaryCompileFrames++;
        if (frameUsec > summaryWorstUsec)
            summaryWorstUsec = frameUsec;

        if (created > 0 || newSaves > 0 || isLong)
        {
            var line = new StringBuilder();
            line.Append($"t={Seconds(now)} frame={frame} ms={Ms(frameUsec)}");
            for (int i = 0; i < Current.Length; i++)
                line.Append($" {SourceNames[i]}+{Current[i] - Counts[i]}");
            if (newSaves > 0)
                line.Append($" pso-save+{newSaves}");
            if (isLong)
                line.Append(" long");
            line.Append($" proc={Ms(proc)} draw={(drew ? Ms(draw) : "none")} other={Ms(other)} phys={Ms(phys)}");
            if (jitMethods > 0)
            {
                line.Append($" jit+{jitMethods}/{jitMs:F1}");
                if (splitAvailable)
                {
                    ulong ee = snap.EeTicks - last.EeTicks;
                    ulong compile = snap.CompileTicks - last.CompileTicks;
                    line.Append($" ee={ee * splitTickMs:F1} gen={(compile > ee ? compile - ee : 0) * splitTickMs:F1}");
                }
            }
            if (gcGen >= 0)
                line.Append($" gc{gcGen}/{gcMs:F1}");
            AppendDelta(line, "nodes", snap.Nodes - last.Nodes);
            AppendDelta(line, "res", snap.Resources - last.Resources);
            long texDelta = snap.TextureBytes - last.TextureBytes;
            ulong publishes = snap.PublishCount - last.PublishCount;
            if (publishes > 0)
                line.Append($" pub+{publishes}/{(snap.PublishTicks - last.PublishTicks) * tickMs:F1}/{(snap.PublishBytes - last.PublishBytes) / 1024}KB");
            ulong maps = snap.MapCount - last.MapCount;
            if (maps > 0)
                line.Append($" map+{maps}/{(snap.MapTicks - last.MapTicks) * tickMs:F1}");
            ulong creates = snap.CreateCount - last.CreateCount;
            if (creates > 0)
                line.Append($" new+{creates}/{(snap.CreateTicks - last.CreateTicks) * tickMs:F1}");
            if (Math.Abs(texDelta) >= 64 * 1024)
                line.Append($" tex{(texDelta > 0 ? "+" : "")}{texDelta / (1024.0 * 1024.0):F1}MB");
            Add(line.ToString());
        }

        if (now - lastSummaryUsec >= SummaryUsec)
        {
            Add($"t={Seconds(now)} summary frames={summaryFrames} long={summaryLongFrames} " +
                $"with-pipelines={summaryCompileFrames} pipelines={summaryPipelines} worst-ms={Ms(summaryWorstUsec)} " +
                $"long-ms proc={Ms(summaryLongProc)} draw={Ms(summaryLongDraw)} other={Ms(summaryLongOther)} phys={Ms(summaryLongPhys)} " +
                $"jit={summaryJitMethods}/{summaryJitMs:F0}ms jit-all-threads={summaryAllJitMethods}/{summaryAllJitMs:F0}ms gc={summaryGcs}/{summaryGcMs:F0}ms" +
                (jitStatsAvailable
                    ? $" pub={summaryPublishes}/{summaryPublishTicks * tickMs:F0}ms/{summaryPublishBytes / (1024.0 * 1024.0):F1}MB" +
                      $" map={summaryMaps}/{summaryMapTicks * tickMs:F0}ms largest-pub={largestPublish / 1024}KB mappings={liveMappings}"
                    : "") +
                (splitAvailable
                    ? $" jit-split compile={summaryCompileTicks * splitTickMs:F0}ms ee={summaryEeTicks * splitTickMs:F0}ms" +
                      $" gen={(summaryCompileTicks > summaryEeTicks ? summaryCompileTicks - summaryEeTicks : 0) * splitTickMs:F0}ms"
                    : ""));
            AddTopCallbacks(now);
            lastSummaryUsec = now;
            summaryFrames = summaryLongFrames = summaryCompileFrames = summaryPipelines = summaryWorstUsec = 0;
            summaryLongProc = summaryLongDraw = summaryLongOther = summaryLongPhys = 0;
            summaryJitMethods = summaryAllJitMethods = 0;
            summaryJitMs = summaryAllJitMs = summaryGcMs = 0;
            summaryGcs = 0;
            summaryPublishes = summaryPublishTicks = summaryPublishBytes = summaryMaps = summaryMapTicks = 0;
            summaryCompileTicks = summaryEeTicks = 0;
        }
    }

    private static void AppendDelta(StringBuilder line, string name, long delta)
    {
        if (delta != 0)
            line.Append($" {name}{(delta > 0 ? "+" : "")}{delta}");
    }

    private static Snapshot TakeSnapshot()
    {
        var snap = new Snapshot
        {
            JitMethods = System.Runtime.JitInfo.GetCompiledMethodCount(true),
            JitTime = System.Runtime.JitInfo.GetCompilationTime(true),
            AllJitMethods = System.Runtime.JitInfo.GetCompiledMethodCount(false),
            AllJitTime = System.Runtime.JitInfo.GetCompilationTime(false),
            Gc0 = GC.CollectionCount(0),
            Gc1 = GC.CollectionCount(1),
            Gc2 = GC.CollectionCount(2),
            GcPause = GC.GetTotalPauseDuration(),
            Nodes = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount),
            Resources = (long)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount),
            TextureBytes = (long)Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed),
        };
        ReadJitStats(ref snap);
        ReadJitSplit(ref snap);
        return snap;
    }

    private static void ReadJitStats(ref Snapshot snap)
    {
        if (!jitStatsAvailable)
            return;
        try
        {
            if (Bootstrap.JitStats(JitValues) < JitValues.Length || JitValues[0] == 0)
                throw new InvalidOperationException("short result");
        }
        catch (Exception ex)
        {
            jitStatsAvailable = false;
            Add($"t={Seconds(Time.GetTicksUsec())} kaiHEN JIT stats unavailable: {ex.GetType().Name}: {ex.Message}");
            return;
        }
        tickMs = 1000.0 / JitValues[0];
        snap.PublishCount = JitValues[1];
        snap.PublishTicks = JitValues[2];
        snap.PublishBytes = JitValues[3];
        largestPublish = JitValues[4];
        snap.MapCount = JitValues[5];
        snap.MapTicks = JitValues[6];
        snap.CreateCount = JitValues[9];
        snap.CreateTicks = JitValues[10];
        liveMappings = JitValues[17];
    }

    private static void ReadJitSplit(ref Snapshot snap)
    {
        if (!splitAvailable)
            return;
        try
        {
            if (Bootstrap.JitSplit(SplitValues) < SplitValues.Length || SplitValues[0] == 0)
                throw new InvalidOperationException("short result");
        }
        catch (Exception ex)
        {
            splitAvailable = false;
            Add($"t={Seconds(Time.GetTicksUsec())} JIT split unavailable: {ex.GetType().Name}: {ex.Message}");
            return;
        }
        splitTickMs = 1000.0 / SplitValues[0];
        snap.CompileTicks = SplitValues[6];
        snap.EeTicks = SplitValues[7];
    }

    // Writes the callbacks with the most time since the previous summary.
    private static void AddTopCallbacks(ulong now)
    {
        if (!splitAvailable)
            return;
        try
        {
            if (apiNames == null)
            {
                int count = Bootstrap.JitEeApis(null, null);
                apiNames = new string[count];
                for (int i = 0; i < count; i++)
                    apiNames[i] = Bootstrap.JitEeApiName(i) ?? $"api{i}";
                apiCalls = new ulong[count];
                apiTicks = new ulong[count];
                lastApiCalls = new ulong[count];
                lastApiTicks = new ulong[count];
            }
            Bootstrap.JitEeApis(apiCalls, apiTicks);
            var order = new List<int>();
            for (int i = 0; i < apiNames.Length; i++)
                if (apiTicks![i] > lastApiTicks![i])
                    order.Add(i);
            order.Sort((a, b) => (apiTicks![b] - lastApiTicks![b]).CompareTo(apiTicks![a] - lastApiTicks![a]));
            var line = new StringBuilder($"t={Seconds(now)} jit-ee top:");
            for (int k = 0; k < order.Count && k < 10; k++)
            {
                int i = order[k];
                line.Append($" {apiNames[i]}={(apiTicks![i] - lastApiTicks![i]) * splitTickMs:F0}/{apiCalls![i] - lastApiCalls![i]}");
            }
            if (order.Count > 0)
                Add(line.ToString());
            Array.Copy(apiCalls!, lastApiCalls!, apiCalls!.Length);
            Array.Copy(apiTicks!, lastApiTicks!, apiTicks!.Length);
        }
        catch (Exception ex)
        {
            splitAvailable = false;
            Add($"t={Seconds(now)} JIT callback list unavailable: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Writes a screen= line when the root scene, room or capstone screen changes.
    private static void ReportContext(ulong now)
    {
        if (contextBroken)
            return;
        try
        {
            object? root = NGame.Instance?.RootSceneContainer?.CurrentScene;
            NRun? run = root as NRun;
            object? room = null;
            if (run != null && roomContainerField?.GetValue(run) is NSceneContainer rooms)
                room = rooms.CurrentScene;
            object? screen = run != null ? NCapstoneContainer.Instance?.CurrentCapstoneScreen : null;
            if (ReferenceEquals(root, lastRoot) && ReferenceEquals(room, lastRoom) && ReferenceEquals(screen, lastScreen))
                return;
            lastRoot = root;
            lastRoom = room;
            lastScreen = screen;
            Add($"t={Seconds(now)} screen={Name(root)} room={Name(room)} capstone={Name(screen)}");
        }
        catch (Exception ex)
        {
            contextBroken = true;
            Add($"t={Seconds(now)} screen reporting stopped: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string Name(object? value) => value?.GetType().Name ?? "-";

    private static void ReadCounts(ulong[] into)
    {
        for (int i = 0; i < Sources.Length; i++)
            into[i] = RenderingServer.GetRenderingInfo(Sources[i]);
    }

    private static string Seconds(ulong usec) => (usec / 1_000_000.0).ToString("F3");

    private static string Ms(ulong usec) => (usec / 1000.0).ToString("F1");

    private static void Add(string line)
    {
        lock (WriteLock)
            Pending.Add(line);
    }

    // SD writes go to the .NET thread pool so the main thread never waits for the card.
    private static void Flush()
    {
        string text;
        lock (WriteLock)
        {
            if (writing || Pending.Count == 0)
                return;
            text = string.Join('\n', Pending) + "\n";
            Pending.Clear();
            writing = true;
        }
        Task.Run(() =>
        {
            try
            {
                File.AppendAllText(LogPath, text);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"STS2 STALLS: write failed: {ex.Message}");
            }
            finally
            {
                lock (WriteLock)
                    writing = false;
            }
        });
    }
}

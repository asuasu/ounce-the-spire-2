using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Godot;

namespace Switch2Compat;

// With the stall log on, writes /switch/sts2/jit-compiled.log: every method the main thread
// JIT-compiles (each one a possible stall), for building and checking the pre-warm pack.
//   t=<s> frame=<n> tier0|opt <assembly> <token> <declaring type> <method> [generic]
internal static class JitRecorder
{
    private const string LogPath = "/switch/sts2/jit-compiled.log";

    private static readonly ulong[] Batch = new ulong[3 * 1024];
    private static readonly List<(ulong Usec, ulong Frame, ulong Method, ulong Type, ulong Flags)> Pending = new();
    private static readonly object Lock = new();
    private static bool enabled;
    private static bool writing;
    private static uint dropped;

    internal static void Enable()
    {
        try
        {
            File.WriteAllText(LogPath, $"STS2 main-thread JIT log, started {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC\n");
            Bootstrap.JitRecord(true);
            enabled = true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 STALLS: JIT recording unavailable: {ex.Message}");
        }
    }

    // Main thread, every frame.
    internal static void Drain(ulong usec, ulong frame)
    {
        if (!enabled)
            return;
        int n;
        do
        {
            n = Bootstrap.JitTake(Batch, out uint lost);
            lock (Lock)
            {
                dropped += lost;
                for (int i = 0; i < n; i++)
                    Pending.Add((usec, frame, Batch[i * 3], Batch[i * 3 + 1], Batch[i * 3 + 2]));
            }
        } while (n == Batch.Length / 3);
    }

    // Resolves and appends on the thread pool, as the stall log does.
    internal static void Flush()
    {
        List<(ulong Usec, ulong Frame, ulong Method, ulong Type, ulong Flags)> items;
        uint lost;
        lock (Lock)
        {
            if (!enabled || writing || (Pending.Count == 0 && dropped == 0))
                return;
            items = new(Pending);
            Pending.Clear();
            lost = dropped;
            dropped = 0;
            writing = true;
        }
        Task.Run(() =>
        {
            try
            {
                var text = new StringBuilder();
                if (lost > 0)
                    text.Append($"# {lost} compiles not recorded (buffer full)\n");
                foreach (var item in items)
                    text.Append($"t={item.Usec / 1_000_000.0:F3} frame={item.Frame} {(item.Flags == 1 ? "tier0" : "opt")} {Describe(item.Method, item.Type)}\n");
                File.AppendAllText(LogPath, text.ToString());
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"STS2 STALLS: JIT log write failed: {ex.Message}");
            }
            finally
            {
                lock (Lock)
                    writing = false;
            }
        });
    }

    private static string Describe(ulong method, ulong type)
    {
        try
        {
            MethodBase? m = MethodBase.GetMethodFromHandle(
                RuntimeMethodHandle.FromIntPtr((IntPtr)(long)method), RuntimeTypeHandle.FromIntPtr((IntPtr)(long)type));
            if (m == null)
                return $"? 0 {method:x} ?";
            bool generic = m.IsGenericMethod || (m.DeclaringType?.IsGenericType ?? false);
            return $"{m.Module.Assembly.GetName().Name} {m.MetadataToken:x8} {m.DeclaringType} {m.Name}{(generic ? " generic" : "")}";
        }
        catch (Exception ex)
        {
            return $"? 0 {method:x} unresolved:{ex.GetType().Name}";
        }
    }
}

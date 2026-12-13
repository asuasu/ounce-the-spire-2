using System;
using System.Reflection;
using System.Threading.Tasks;
using MegaCrit.Sts2.Core.Daily;

namespace Switch2Compat;

// The daily run asks https://time.megacrit.com for the date (TimeServer.FetchDailyTime, through
// HttpClient) and falls back to local time when that fails. This port has no sockets or TLS, so
// the request can only fail, and only HttpRequestException and TaskCanceledException reach the
// fallback: the daily screen stayed on its loading state. This answers "no server time" at once,
// so NDailyRunScreen takes its own fallback: the day comes from the console clock, the seed and
// modifiers from that day, and scores go to the game's local leaderboard (no Steam here).
internal static class DailyTimeFix
{
    private static readonly Task<TimeServerResult?> NoServerTime = Task.FromResult<TimeServerResult?>(null);

    // From StaticPipelineWarmup.LoadCommonAndWarmup, with the other redirects of game code that
    // can wait until Godot is up. A failure leaves the game's own request in place.
    internal static void Initialize()
    {
        try
        {
            MethodInfo source = typeof(TimeServer).GetMethod(nameof(TimeServer.FetchDailyTime), BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingMethodException(typeof(TimeServer).FullName, nameof(TimeServer.FetchDailyTime));
            MethodInfo target = typeof(DailyTimeFix).GetMethod(nameof(FetchDailyTime), BindingFlags.NonPublic | BindingFlags.Static)!;
            Bootstrap.Redirect(source, target);
            Console.WriteLine("STS2 COMPAT: daily runs use the console's date (no time server)");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 COMPAT: daily time fix off: {ex.Message}");
        }
    }

    // Replaces TimeServer.FetchDailyTime.
    private static Task<TimeServerResult?> FetchDailyTime() => NoServerTime;
}

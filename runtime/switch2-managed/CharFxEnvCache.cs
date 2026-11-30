using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using Godot.Collections;

namespace Switch2Compat;

// The game's text effects (RichTextSine, FlyIn, Jitter, Scramble, FadeIn, ThinkyDots) read
// charFx.Env for every character they draw: about 30-50 calls a frame in combat. Each call
// returns a new Godot.Collections.Dictionary wrapper over the same native dictionary, and each
// wrapper has a finalizer and registers a finalizable WeakReference in GodotSharp's
// DisposablesTracker (a ConcurrentDictionary). Thousands a second survived every GC into gen1
// for finalization, made gen1 collections frequent, and grew the tracker between collections.
//
// RichTextLabel keeps one CharFXTransform per effect item for the item's lifetime, and its
// environment is set once when the item is created (push_customfx). So this returns one wrapper
// per CharFXTransform, made on first use and dropped with the transform's wrapper. The game
// never assigns Env or disposes it.
internal static class CharFxEnvCache
{
    private static readonly ConditionalWeakTable<CharFXTransform, Dictionary> Cache = new();

    // From StaticPipelineWarmup.LoadCommonAndWarmup, the first point where Godot APIs work.
    // A failure leaves the game's own getter in place.
    internal static void Initialize()
    {
        try
        {
            Redirect();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 COMPAT: env dictionary cache off: {ex.Message}");
        }
    }

    private static void Redirect()
    {
        MethodInfo source = typeof(CharFXTransform).GetProperty(nameof(CharFXTransform.Env))?.GetGetMethod()
            ?? throw new MissingMethodException(typeof(CharFXTransform).FullName, "get_Env");
        MethodInfo target = typeof(CharFxEnvCache).GetMethod(nameof(GetEnv), BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(source, target);
        Console.WriteLine("STS2 COMPAT: text effects reuse one env dictionary per effect item");
    }

    // Replaces CharFXTransform.Env's getter (instance method: `self` is `this`).
    private static Dictionary GetEnv(CharFXTransform self)
    {
        if (Cache.TryGetValue(self, out Dictionary? env))
            return env;
        env = self.GetEnvironment();
        Cache.AddOrUpdate(self, env);
        return env;
    }
}

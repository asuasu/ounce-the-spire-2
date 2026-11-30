using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Godot;

namespace Switch2Compat;

// Compiles game code ahead of use, so the main thread does not stop to JIT it later (the first
// attack, the first await of a card effect, the first VFX...).
//
// Startup stage (`[performance] jit_startup`, on by default): after Common loads and the pipeline
// warm-up, StaticPipelineWarmup runs jit-essential.txt on the main thread behind its own overlay
// ("Compiling game code...", N/M methods), in JitFrameBudgetMs slices. Nothing else runs then, so
// the main thread and a compile thread never work at once. The pack is combat core and the Models
// root namespace, plus framework and Godot methods recorded on the main thread in play sessions;
// async helpers are compiled only for combat code (CombatAsyncNamespaces). VFX nodes and helpers
// elsewhere were dropped to shorten the stage (33.7 s with them).
//
// The pack is embedded in this assembly and built by tools/jitpack (`essential`): "<assembly> <token>"
// lines in priority order. After each async method's MoveNext, the runtime's per-state-machine helpers
// are compiled too (builder Start/AwaitUnsafeOnCompleted, GetStateMachineBox and the box's methods,
// for each runtime struct awaiter the method uses), about ten generic instances that otherwise compile
// on its first call.
internal static class JitPrewarm
{
    private const string StartupSetting = "performance/jit_startup";
    private const string EssentialResource = "Switch2Compat.jit-essential.txt";

    // Startup pass: async helpers only for state machines in these namespaces (and below).
    private static readonly string[] CombatAsyncNamespaces =
    {
        "MegaCrit.Sts2.Core.Combat", "MegaCrit.Sts2.Core.Commands", "MegaCrit.Sts2.Core.GameActions",
        "MegaCrit.Sts2.Core.Hooks", "MegaCrit.Sts2.Core.Entities", "MegaCrit.Sts2.Core.Nodes.Combat",
        "MegaCrit.Sts2.Core.Nodes.Cards",
    };

    internal static bool StartupEnabled => Flag(StartupSetting, true);

    // A pack being compiled: Steps() compiles one method or async helper per step.
    internal sealed class Pass
    {
        private readonly List<string> lines = new();
        private readonly string[]? asyncNamespaces;
        private readonly Dictionary<string, Module?> modules = new();
        private readonly HashSet<Type> failedTypes = new();

        public string Name { get; }
        public int Total => lines.Count;
        public int Processed { get; private set; }
        public int Compiled { get; private set; }
        public int Skipped { get; private set; }
        public int Failed { get; private set; }
        public int AsyncCompiled { get; private set; }
        public int AsyncFailed { get; private set; }
        public Stopwatch Watch { get; } = new();

        // asyncNamespaces: compile async helpers only for state machines in these namespaces
        // (null: all).
        public Pass(string name, string resource, string[]? asyncNamespaces = null)
        {
            Name = name;
            this.asyncNamespaces = asyncNamespaces;
            using Stream? stream = typeof(JitPrewarm).Assembly.GetManifestResourceStream(resource);
            if (stream == null)
            {
                Console.Error.WriteLine($"STS2 PREWARM: {resource} missing from Switch2Compat.dll");
                return;
            }
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (line.Length > 0 && line[0] != '#')
                    lines.Add(line);
            }
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                modules[assembly.GetName().Name!] = assembly.ManifestModule;
        }

        public string Summary =>
            $"{Name}: {Compiled} compiled, {Skipped} skipped, {Failed} failed, of {Total}; " +
            $"async helpers {AsyncCompiled} compiled, {AsyncFailed} failed; in {Watch.Elapsed.TotalSeconds:F1}s";

        // Yields after each compile; Processed counts the pack lines done.
        public IEnumerable<bool> Steps()
        {
            Watch.Start();
            foreach (string line in lines)
            {
                Processed++;
                MethodBase? method = Resolve(line);
                if (method == null)
                    continue;
                try
                {
                    RuntimeHelpers.PrepareMethod(method.MethodHandle);
                    Compiled++;
                }
                catch
                {
                    Failed++;
                    if (method.DeclaringType != null)
                        failedTypes.Add(method.DeclaringType);
                    continue;
                }
                yield return true;
                if (method.Name == "MoveNext" && method.DeclaringType != null &&
                    typeof(IAsyncStateMachine).IsAssignableFrom(method.DeclaringType) &&
                    InAsyncNamespaces(method.DeclaringType))
                {
                    foreach ((MethodBase helper, RuntimeTypeHandle[] instantiation) in AsyncHelpers(method.DeclaringType))
                    {
                        try
                        {
                            RuntimeHelpers.PrepareMethod(helper.MethodHandle, instantiation);
                            AsyncCompiled++;
                        }
                        catch
                        {
                            AsyncFailed++;
                        }
                        yield return true;
                    }
                }
            }
            Watch.Stop();
        }

        private bool InAsyncNamespaces(Type stateMachine)
        {
            if (asyncNamespaces == null)
                return true;
            string ns = stateMachine.Namespace ?? "";
            foreach (string prefix in asyncNamespaces)
            {
                if (ns == prefix || ns.StartsWith(prefix + ".", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private MethodBase? Resolve(string line)
        {
            int space = line.IndexOf(' ');
            if (space <= 0 || !int.TryParse(line.AsSpan(space + 1), System.Globalization.NumberStyles.HexNumber, null, out int token))
            {
                Skipped++;
                return null;
            }
            string name = line.Substring(0, space);
            if (name == "Switch2Compat")
            {
                Skipped++;
                return null;
            }
            if (!modules.TryGetValue(name, out Module? module))
            {
                module = Load(name);
                modules[name] = module;
            }
            if (module == null)
            {
                Skipped++;
                return null;
            }
            MethodBase? method;
            try
            {
                method = module.ResolveMethod(token);
            }
            catch
            {
                Failed++;
                return null;
            }
            if (method == null || method.IsAbstract || method.ContainsGenericParameters ||
                (method.MethodImplementationFlags & MethodImplAttributes.CodeTypeMask) != MethodImplAttributes.IL ||
                (method.DeclaringType != null && failedTypes.Contains(method.DeclaringType)) ||
                method.IsDefined(typeof(UnmanagedCallersOnlyAttribute), false))
            {
                Skipped++;
                return null;
            }
            return method;
        }
    }

    internal static Pass CreateStartupPass() => new("jit-startup", EssentialResource, CombatAsyncNamespaces);

    internal static void Finish(Pass pass)
    {
        string done = pass.Summary;
        Console.WriteLine($"STS2 PREWARM: {done}");
        PipelineStallLog.Note(done);
    }

    private static bool Flag(string setting, bool fallback)
    {
        try
        {
            return ProjectSettings.HasSetting(setting) ? ProjectSettings.GetSetting(setting).AsBool() : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private const BindingFlags AllMembers =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private static readonly string[] BuilderMethods = { "Start", "AwaitUnsafeOnCompleted", "AwaitOnCompleted", "GetStateMachineBox" };
    private static Type? builderCore;

    // The generic runtime helpers one async method instantiates on its first call.
    private static IEnumerable<(MethodBase, RuntimeTypeHandle[])> AsyncHelpers(Type stateMachine)
    {
        if (stateMachine.ContainsGenericParameters)
            yield break;
        FieldInfo? builderField = stateMachine.GetField("<>t__builder", AllMembers);
        if (builderField == null)
            yield break;
        var awaiters = new List<Type>();
        foreach (FieldInfo field in stateMachine.GetFields(AllMembers))
        {
            // Only the runtime's own struct awaiters (TaskAwaiter, ConfiguredTaskAwaiter, YieldAwaiter,
            // ValueTaskAwaiter...): helpers over Godot's interface awaiter (IAwaiter<Variant[]>)
            // crashed the console when compiled ahead (CombatState.GodotTimerTask, 2026-11-30).
            Type awaiter = field.FieldType;
            if (field.Name.StartsWith("<>u__", StringComparison.Ordinal) && !awaiter.ContainsGenericParameters &&
                awaiter.IsValueType && awaiter.Assembly == typeof(Task).Assembly)
                awaiters.Add(awaiter);
        }
        Type builder = builderField.FieldType;
        // AsyncTaskMethodBuilder and AsyncVoidMethodBuilder do their work in
        // AsyncTaskMethodBuilder<VoidTaskResult>; AsyncTaskMethodBuilder<T> in itself.
        Type? inner = null;
        if (builder.IsGenericType && builder.GetGenericTypeDefinition() == typeof(AsyncTaskMethodBuilder<>))
            inner = builder;
        else if (builder == typeof(AsyncTaskMethodBuilder) || builder == typeof(AsyncVoidMethodBuilder))
            inner = typeof(AsyncTaskMethodBuilder<>).MakeGenericType(typeof(Task).Assembly.GetType("System.Threading.Tasks.VoidTaskResult")!);

        builderCore ??= typeof(AsyncTaskMethodBuilder).Assembly.GetType("System.Runtime.CompilerServices.AsyncMethodBuilderCore");
        if (builderCore != null)
        {
            foreach (var item in GenericInstances(builderCore, stateMachine, awaiters, "Start"))
                yield return item;
        }
        foreach (var item in GenericInstances(builder, stateMachine, awaiters, BuilderMethods))
            yield return item;
        if (inner != null && inner != builder)
        {
            foreach (var item in GenericInstances(inner, stateMachine, awaiters, BuilderMethods))
                yield return item;
        }
        if (inner == null)
            yield break;
        Type? boxDefinition = typeof(AsyncTaskMethodBuilder<>).GetNestedType("AsyncStateMachineBox`1", BindingFlags.NonPublic);
        Type? box = null;
        try
        {
            box = boxDefinition?.MakeGenericType(inner.GetGenericArguments()[0], stateMachine);
        }
        catch
        {
        }
        if (box == null)
            yield break;
        RuntimeTypeHandle[] args = Handles(box.GetGenericArguments());
        foreach (MethodInfo m in box.GetMethods(AllMembers))
        {
            if (!m.IsAbstract && !m.IsGenericMethodDefinition)
                yield return (m, args);
        }
        foreach (ConstructorInfo c in box.GetConstructors(AllMembers))
            yield return (c, args);
    }

    private static IEnumerable<(MethodBase, RuntimeTypeHandle[])> GenericInstances(Type type, Type stateMachine, List<Type> awaiters, params string[] names)
    {
        RuntimeTypeHandle[] typeArgs = type.IsGenericType ? Handles(type.GetGenericArguments()) : Array.Empty<RuntimeTypeHandle>();
        foreach (MethodInfo m in type.GetMethods(AllMembers))
        {
            if (!m.IsGenericMethodDefinition || Array.IndexOf(names, m.Name) < 0)
                continue;
            Type[] parameters = m.GetGenericArguments();
            if (parameters.Length == 1 && parameters[0].Name.StartsWith("TAwaiter", StringComparison.Ordinal))
            {
                // AwaitUnsafeOnCompleted<TAwaiter>(ref TAwaiter, IAsyncStateMachineBox)
                foreach (Type awaiter in awaiters)
                {
                    if (Close(m, typeArgs, awaiter) is { } closed)
                        yield return closed;
                }
            }
            else if (parameters.Length == 1)
            {
                if (Close(m, typeArgs, stateMachine) is { } closed)
                    yield return closed;
            }
            else if (parameters.Length == 2)
            {
                foreach (Type awaiter in awaiters)
                {
                    if (Close(m, typeArgs, awaiter, stateMachine) is { } closed)
                        yield return closed;
                }
            }
        }
    }

    private static (MethodBase, RuntimeTypeHandle[])? Close(MethodInfo definition, RuntimeTypeHandle[] typeArgs, params Type[] methodArgs)
    {
        MethodInfo closed;
        try
        {
            closed = definition.MakeGenericMethod(methodArgs);
        }
        catch (ArgumentException)
        {
            return null; // constraint not met (for example AwaitUnsafeOnCompleted with a non-critical awaiter)
        }
        var all = new RuntimeTypeHandle[typeArgs.Length + methodArgs.Length];
        typeArgs.CopyTo(all, 0);
        Handles(methodArgs).CopyTo(all, typeArgs.Length);
        return (closed, all);
    }

    private static RuntimeTypeHandle[] Handles(Type[] types)
    {
        var handles = new RuntimeTypeHandle[types.Length];
        for (int i = 0; i < types.Length; i++)
            handles[i] = types[i].TypeHandle;
        return handles;
    }

    private static Module? Load(string name)
    {
        try
        {
            return Assembly.Load(new AssemblyName(name)).ManifestModule;
        }
        catch
        {
            return null;
        }
    }
}

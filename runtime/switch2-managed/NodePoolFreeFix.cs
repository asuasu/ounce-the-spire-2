using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Pooling;

namespace Switch2Compat;

// NodePool<T>.Free disconnects every signal of the pooled node and its children through
// DisconnectIncomingAndOutgoingSignals, which asks each node for GetSignalList() and every
// signal's connection list. Each list comes back as Godot Dictionaries converted to C#, about 30
// per Control, so returning one card holder took about 12 ms and closing the deck view (40-50
// holders) about 0.5 s, plus 10-12 MB of garbage. This replaces the static NodePool.Free(IPoolable)
// that every return goes through (QueueFreeSafely, NodePool.Free<T>) with the same steps, doing
// the disconnect in the engine (switch2_disconnect_pool_signals), which applies the game's
// DisconnectSignal rules to the node's native connection lists.
internal static class NodePoolFreeFix
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private sealed class PoolAccess
    {
        public required FieldInfo Used;
        public required FieldInfo Free;
        public required MethodInfo UsedContains;
        public required MethodInfo UsedRemove;
        public required MethodInfo FreeAdd;
        public required MethodInfo OriginalFree;
    }

    private static FieldInfo pools = null!;
    private static readonly ConcurrentDictionary<Type, PoolAccess> Access = new();
    private static bool reported;

    internal static void Initialize()
    {
        pools = typeof(NodePool).GetField("_pools", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(NodePool).FullName, "_pools");
        MethodInfo source = typeof(NodePool).GetMethod(nameof(NodePool.Free), BindingFlags.Public | BindingFlags.Static,
            new[] { typeof(IPoolable) }) ?? throw new MissingMethodException(typeof(NodePool).FullName, "Free");
        MethodInfo target = typeof(NodePoolFreeFix).GetMethod(nameof(Free), BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(source, target);
        Console.WriteLine("STS2 COMPAT: node pool returns disconnect signals natively");
    }

    // Same as NodePool.Free(IPoolable) followed by NodePool<T>.Free(T), with the signal walk native.
    private static void Free(IPoolable poolable)
    {
        Type type = poolable.GetType();
        var table = (IDictionary)pools.GetValue(null)!;
        if (!table.Contains(type))
            throw new InvalidOperationException($"Tried to get pool for type {type} before it was initialized!");
        object pool = table[type]!;
        PoolAccess access = Access.GetOrAdd(pool.GetType(), Describe);
        object used = access.Used.GetValue(pool)!;
        if (!(bool)access.UsedContains.Invoke(used, new object[] { poolable })! || poolable is not Node node)
        {
            // Not handed out by this pool: the game's Free logs the error (and frees unknown objects).
            access.OriginalFree.Invoke(pool, new object[] { poolable });
            return;
        }
        int visited = Bootstrap.DisconnectPoolSignals(node.NativeInstance);
        if (visited < 0 && !reported)
        {
            reported = true;
            Console.Error.WriteLine($"STS2 COMPAT: pooled {type.Name} is not a native Node; signals left connected");
        }
        access.UsedRemove.Invoke(used, new object[] { poolable });
        access.FreeAdd.Invoke(access.Free.GetValue(pool)!, new object[] { poolable });
        poolable.OnFreedToPool();
    }

    private static PoolAccess Describe(Type poolType)
    {
        Type item = poolType.GetGenericArguments()[0];
        FieldInfo used = poolType.GetField("_usedObjects", Instance) ?? throw new MissingFieldException(poolType.FullName, "_usedObjects");
        FieldInfo free = poolType.GetField("_freeObjects", Instance) ?? throw new MissingFieldException(poolType.FullName, "_freeObjects");
        return new PoolAccess
        {
            Used = used,
            Free = free,
            UsedContains = used.FieldType.GetMethod("Contains", new[] { item })!,
            UsedRemove = used.FieldType.GetMethod("Remove", new[] { item })!,
            FreeAdd = free.FieldType.GetMethod("Add", new[] { item })!,
            OriginalFree = poolType.GetMethod("Free", BindingFlags.Instance | BindingFlags.Public, new[] { item })!,
        };
    }
}

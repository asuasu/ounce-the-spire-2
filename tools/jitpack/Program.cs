// Builds the startup JIT pack for Switch2Compat (runtime/switch2-managed/jit-essential.txt).
//   jitpack list <assembly.dll>
//       TSV of the methods with IL bodies: token, namespace, type, method, IL bytes, flags
//       (T = in a generic type, M = generic method).
//   jitpack essential <sts2.dll> [jit-compiled.log ...]
//       The startup pack, "<assembly> <token>" per line: the non-generic, non-sts2 methods the main
//       thread compiled in recorded sessions (first-seen order), then the non-generic sts2 methods
//       of the systems every run uses: combat core (Combat, Commands, GameActions, Hooks, Entities,
//       Nodes.Combat, Nodes.Cards, Runs, Nodes.Rooms) and the Models root namespace (shared model
//       base code, not the per-card/monster/power/relic classes). Whole namespaces, not one run's
//       methods, so other characters' code in them is covered too. VFX nodes were dropped to
//       shorten the stage.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

if (args.Length >= 2 && args[0] == "essential")
    return Essential(args[1], args.Skip(2).ToArray());
if (args.Length < 2 || args[0] != "list")
{
    Console.Error.WriteLine("usage: jitpack list <assembly.dll> | jitpack essential <sts2.dll> [jit-compiled.log ...]");
    return 2;
}
using var stream = File.OpenRead(args[1]);
using var pe = new PEReader(stream);
MetadataReader md = pe.GetMetadataReader();
foreach (TypeDefinitionHandle th in md.TypeDefinitions)
{
    TypeDefinition type = md.GetTypeDefinition(th);
    string ns = md.GetString(type.Namespace);
    string name = md.GetString(type.Name);
    TypeDefinitionHandle outer = type.GetDeclaringType();
    while (!outer.IsNil)
    {
        TypeDefinition o = md.GetTypeDefinition(outer);
        name = md.GetString(o.Name) + "/" + name;
        if (ns.Length == 0)
            ns = md.GetString(o.Namespace);
        outer = o.GetDeclaringType();
    }
    bool genericType = type.GetGenericParameters().Count > 0 || HasGenericOuter(md, type);
    foreach (MethodDefinitionHandle mh in type.GetMethods())
    {
        MethodDefinition m = md.GetMethodDefinition(mh);
        if (m.RelativeVirtualAddress == 0)
            continue;
        int il = pe.GetMethodBody(m.RelativeVirtualAddress).Size;
        bool genericMethod = m.GetGenericParameters().Count > 0;
        string flags = (genericType ? "T" : "") + (genericMethod ? "M" : "");
        Console.WriteLine($"{MetadataTokens.GetToken(mh):x8}\t{ns}\t{name}\t{md.GetString(m.Name)}\t{il}\t{flags}");
    }
}
return 0;

static int Essential(string sts2, string[] logs)
{
    // Essential groups, in order; an entry ending in '=' matches that namespace only.
    string[] essentialGroups =
    {
        "MegaCrit.Sts2.Core.Combat", "MegaCrit.Sts2.Core.Commands", "MegaCrit.Sts2.Core.GameActions",
        "MegaCrit.Sts2.Core.Hooks", "MegaCrit.Sts2.Core.Entities", "MegaCrit.Sts2.Core.Nodes.Combat",
        "MegaCrit.Sts2.Core.Nodes.Cards", "MegaCrit.Sts2.Core.Runs", "MegaCrit.Sts2.Core.Nodes.Rooms",
        "MegaCrit.Sts2.Core.Models=",
    };
    string[] excluded =
    {
        "MegaCrit.Sts2.Core.DevConsole", "MegaCrit.Sts2.Core.AutoSlay",
    };
    var seen = new HashSet<string>();
    var output = new List<string>();
    int recorded = 0;
    foreach (string log in logs)
    {
        foreach (string line in File.ReadLines(log))
        {
            // t=.. frame=.. tier0|opt <assembly> <token> <type> <method> [generic]
            string[] parts = line.Split(' ');
            if (parts.Length < 7 || !parts[0].StartsWith("t=") || parts[^1] == "generic" || parts[3] == "?")
                continue;
            string entry = $"{parts[3]} {parts[4]}";
            if (parts[3] == "sts2" || parts[3] == "Switch2Compat")
                continue;
            if (seen.Add(entry))
            {
                output.Add(entry);
                recorded++;
            }
        }
    }
    using var stream = File.OpenRead(sts2);
    using var pe = new PEReader(stream);
    MetadataReader md = pe.GetMetadataReader();
    string assembly = md.GetString(md.GetAssemblyDefinition().Name);
    string[] order = essentialGroups;
    var groups = new List<string>[order.Length];
    for (int i = 0; i < groups.Length; i++)
        groups[i] = new List<string>();
    int excludedCount = 0, genericCount = 0;
    foreach (TypeDefinitionHandle th in md.TypeDefinitions)
    {
        TypeDefinition type = md.GetTypeDefinition(th);
        string ns = md.GetString(type.Namespace);
        TypeDefinitionHandle outer = type.GetDeclaringType();
        while (ns.Length == 0 && !outer.IsNil)
        {
            TypeDefinition o = md.GetTypeDefinition(outer);
            ns = md.GetString(o.Namespace);
            outer = o.GetDeclaringType();
        }
        bool genericType = type.GetGenericParameters().Count > 0 || HasGenericOuter(md, type);
        bool skip = excluded.Any(e => ns == e || ns.StartsWith(e + "."));
        int group = Array.FindIndex(order, p => p.EndsWith('=') ? ns == p[..^1] : ns == p || ns.StartsWith(p + "."));
        if (group < 0)
            continue;
        foreach (MethodDefinitionHandle mh in type.GetMethods())
        {
            MethodDefinition m = md.GetMethodDefinition(mh);
            if (m.RelativeVirtualAddress == 0)
                continue;
            if (skip)
            {
                excludedCount++;
                continue;
            }
            if (genericType || m.GetGenericParameters().Count > 0)
            {
                genericCount++;
                continue;
            }
            groups[group].Add($"{assembly} {MetadataTokens.GetToken(mh):x8}");
        }
    }
    foreach (var group in groups)
        foreach (string entry in group)
            if (seen.Add(entry))
                output.Add(entry);
    Console.WriteLine($"# JIT startup (essential) pack built by tools/jitpack from {Path.GetFileName(sts2)} and {logs.Length} recorded session(s).");
    Console.WriteLine($"# {output.Count} methods: {recorded} recorded, then sts2 by namespace; {excludedCount} developer-only and {genericCount} generic sts2 methods left out.");
    foreach (string entry in output)
        Console.WriteLine(entry);
    return 0;
}

static bool HasGenericOuter(MetadataReader md, TypeDefinition type)
{
    TypeDefinitionHandle outer = type.GetDeclaringType();
    while (!outer.IsNil)
    {
        TypeDefinition o = md.GetTypeDefinition(outer);
        if (o.GetGenericParameters().Count > 0)
            return true;
        outer = o.GetDeclaringType();
    }
    return false;
}

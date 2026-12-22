using Mono.Cecil;
using Mono.Cecil.Cil;

// Usage: PackRedirect <in.dll> <out.dll> <searchDir> <packKey> <literal>[,<literal>...] [--quiet=<UstAchae.Collection.dll>]
// 1. Removes the type implementing IModMetadata (the collection supplies the only one).
// 2. Rewrites each listed string literal L (e.g. "db") to "packs/<packKey>/L", so the mod's own
//    files resolve inside its pack folder while bundles stay at the collection root.
// 3. --quiet=<dll>: calls to ISptLogger<T>.Info/Success(string, Exception) become
//    UstAchaeCollection.PackLog.Info(object logger, string, Exception) (same stack shape), which records
//    the line for the collection's one summary line and logs it at debug. Warnings and errors are untouched.
// Prints each [Injectable] type's TypePriority. Fails unless every listed literal is found.
var (input, output, search, pack) = (args[0], args[1], args[2], args[3]);
var literals = args[4].Split(',');
string? quietDll = args.FirstOrDefault(a => a.StartsWith("--quiet="))?.Substring("--quiet=".Length);
bool quiet = quietDll != null;
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(search);
resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(input))!);
using var asm = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { AssemblyResolver = resolver });
var module = asm.MainModule;
MethodReference? packLog = null;
if (quiet)
{
    using var col = AssemblyDefinition.ReadAssembly(quietDll!, new ReaderParameters { AssemblyResolver = resolver });
    var target = col.MainModule.GetType("UstAchaeCollection.PackLog").Methods.Single(m => m.Name == "Info");
    packLog = module.ImportReference(target);
}
var meta = module.Types.Where(t => t.Interfaces.Any(i => i.InterfaceType.Name == "IModMetadata")).ToList();
if (meta.Count != 1) { Console.Error.WriteLine($"{input}: expected 1 metadata type, found {meta.Count}"); return 1; }
module.Types.Remove(meta[0]);
var hits = literals.ToDictionary(l => l, _ => 0);
int quieted = 0;
IEnumerable<TypeDefinition> All(IEnumerable<TypeDefinition> ts) => ts.SelectMany(t => All(t.NestedTypes).Prepend(t));
foreach (var type in All(module.Types))
{
    foreach (var attr in type.CustomAttributes.Where(a => a.AttributeType.Name == "InjectableAttribute"))
        foreach (var p in attr.Properties.Where(p => p.Name == "TypePriority"))
            Console.WriteLine($"  priority {type.FullName} = {p.Argument.Value}");
    foreach (var method in type.Methods.Where(m => m.HasBody))
    foreach (var ins in method.Body.Instructions)
    {
        if (ins.OpCode == OpCodes.Ldstr && ins.Operand is string s && hits.ContainsKey(s))
        {
            ins.Operand = $"packs/{pack}/{s}";
            hits[s]++;
        }
        else if (quiet && (ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Call) && ins.Operand is MethodReference m
                 && (m.Name == "Info" || m.Name == "Success") && m.DeclaringType.Name.StartsWith("ISptLogger"))
        {
            if (m.Parameters.Count != 2 || m.Parameters[0].ParameterType.FullName != "System.String")
            { Console.Error.WriteLine($"{input}: unexpected Info signature {m.FullName}"); return 1; }
            if (ins.Previous?.OpCode == OpCodes.Constrained)
            { Console.Error.WriteLine($"{input}: constrained Info call in {method.FullName}"); return 1; }
            ins.OpCode = OpCodes.Call;
            ins.Operand = packLog;
            quieted++;
        }
    }
}
foreach (var (l, n) in hits) if (n == 0) { Console.Error.WriteLine($"{input}: literal \"{l}\" not found"); return 1; }
asm.Write(output);
Console.WriteLine($"{Path.GetFileName(input)}: removed {meta[0].FullName}, {hits.Values.Sum()} path literals -> packs/{pack}, {quieted} info lines -> collection summary");
return 0;

using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;

// A reference to compile against, never shipped or run: Publicize <in.dll> <out.dll> <namespace> <folders of what it refers to...>: the same assembly with
// everything in that namespace public.
var resolver = new DefaultAssemblyResolver();
foreach (string folder in args.Skip(3)) resolver.AddSearchDirectory(folder);
var module = ModuleDefinition.ReadModule(args[0], new ReaderParameters { AssemblyResolver = resolver });
IEnumerable<TypeDefinition> All(TypeDefinition t) => t.NestedTypes.SelectMany(All).Prepend(t);
foreach (TypeDefinition t in module.Types.Where(t => t.Namespace.StartsWith(args[2])).SelectMany(All))
{
    if (t.IsNested) t.IsNestedPublic = true; else t.IsPublic = true;
    foreach (MethodDefinition m in t.Methods) m.IsPublic = true;
    var events = t.Events.Select(e => e.Name).ToHashSet();
    foreach (FieldDefinition f in t.Fields) if (!events.Contains(f.Name)) f.IsPublic = true;
}
module.Write(args[1]);

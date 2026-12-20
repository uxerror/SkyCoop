using System;
using System.Linq;
using Mono.Cecil;

// Inspect generated wrappers (the IL is an interop thunk) and actual stock mod IL.
class NativeInspect
{
    static void Main(string[] args)
    {
        using var resolver=new DefaultAssemblyResolver();
        foreach(var dir in new[]{"Mods","MelonLoader/net6","MelonLoader/Il2CppAssemblies","UserLibs"})
            resolver.AddSearchDirectory(System.IO.Path.Combine(Environment.GetEnvironmentVariable("TLD_DIR"),dir));
        resolver.AddSearchDirectory(Environment.GetEnvironmentVariable("NET6_REF"));
        using var module=ModuleDefinition.ReadModule(args[0],new ReaderParameters{AssemblyResolver=resolver});
        foreach(var type in module.GetTypes()) {
            foreach(var attr in type.CustomAttributes.Where(a=>a.AttributeType.Name=="HarmonyPatch"))
                Console.WriteLine("PATCH "+type.FullName+" "+string.Join(" ",attr.ConstructorArguments.Select(a=>a.Value)));
            if(args.Skip(1).Contains("--harvest-types") && type.Name.Contains("Harvest",StringComparison.OrdinalIgnoreCase))
                Console.WriteLine("HARVEST-TYPE "+type.FullName);
            if(!args.Skip(1).Contains(type.Name)) continue;
            Console.WriteLine("TYPE "+type.FullName+" : "+type.BaseType);
            foreach(var field in type.Fields.Where(f=>f.IsLiteral)) Console.WriteLine("  "+field.Name+"="+field.Constant);
            foreach(var p in type.Properties) Console.WriteLine("  "+p.FullName);
            foreach(var m in type.Methods.Where(m=>!m.IsGetter && !m.IsSetter))
                Console.WriteLine("  "+m.FullName+" "+string.Join(" ",m.Parameters.Select(p=>p.Name))+(m.IsStatic?" [static]":""));
        }
    }
}

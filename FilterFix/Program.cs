// Works around a defect in .NET's ahead-of-time compiler for WebAssembly.
//
// Usage: FilterFix <folder of assemblies>
//
// When a compiled method catches an exception, execution continues in the interpreter, which receives the method's arguments and returns them
// afterwards. The result of an exception filter ("catch ... when") overwrites the first argument in the process: interp_run_clause_with_il_state
// in Mono's interp.c places frame.retval where the arguments start. A static method that uses its first argument after such a catch then
// operates on an invalid value, and the runtime terminates. Opening a file that is not a valid PDF triggered this, for example.
//
// This tool gives each static method with an exception filter a copy of its first argument and makes the method use the copy. Instance methods
// are not affected, because their first argument is "this", which the interpreter does not return.
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

string folder = args.Length == 1 ? args[0] : throw new ArgumentException("FilterFix <folder of assemblies>");
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(folder);
int methods = 0;
foreach (string path in Directory.GetFiles(folder, "*.dll").Order(StringComparer.Ordinal))
{
    int here = 0;
    string made = path + ".fixed";
    using (var module = ModuleDefinition.ReadModule(path, new ReaderParameters { AssemblyResolver = resolver, InMemory = true }))
    {
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods).Where(m => m.HasBody && m.IsStatic && m.Parameters.Count > 0))
        {
            if (!method.Body.HasExceptionHandlers || !method.Body.ExceptionHandlers.Any(h => h.HandlerType == ExceptionHandlerType.Filter)) continue;
            var body = method.Body;
            var first = method.Parameters[0];
            bool Uses(Instruction i) => i.OpCode.Code == Code.Ldarg_0 || i.Operand == first;
            var uses = body.Instructions.Where(Uses).ToList();
            if (uses.Count == 0 || uses.Count == 1 && uses[0] == body.Instructions[0]) continue;   // not used, or already patched
            body.SimplifyMacros();
            var copy = new VariableDefinition(first.ParameterType);
            body.Variables.Add(copy);
            foreach (var use in body.Instructions.Where(i => i.Operand == first).ToList())
            {
                use.OpCode = use.OpCode.Code switch { Code.Ldarg => OpCodes.Ldloc, Code.Ldarga => OpCodes.Ldloca, Code.Starg => OpCodes.Stloc, var other => throw new InvalidOperationException($"{method.FullName}: {other}") };
                use.Operand = copy;
            }
            var il = body.GetILProcessor();
            var start = body.Instructions[0];
            il.InsertBefore(start, il.Create(OpCodes.Ldarg, first));
            il.InsertBefore(start, il.Create(OpCodes.Stloc, copy));
            body.OptimizeMacros();
            here++;
        }
        if (here > 0) module.Write(made);
    }
    if (here == 0) continue;
    File.Move(made, path, overwrite: true);
    Console.WriteLine($"FilterFix: {Path.GetFileName(path)}: {here}");
    methods += here;
}
Console.WriteLine($"FilterFix: {methods} methods");

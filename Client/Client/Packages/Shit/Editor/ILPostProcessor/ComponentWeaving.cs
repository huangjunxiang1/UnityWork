using System.IO;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using Unity.CompilationPipeline.Common.ILPostProcessing;
using UnityTrace;

namespace Shit.CodeGen
{
    // Shared Cecil I/O and setter control flow. Unity discovers only the two concrete ILPostProcessors.
    internal static class ComponentWeaving
    {
        const string ComponentTypeName = nameof(Core) + "." + nameof(Core.SComponent);

        internal static ILPostProcessResult Process(ICompiledAssembly compiled,
            System.Func<ModuleDefinition, System.Func<TypeDefinition, TypeDefinition>, bool> instrument)
        {
            using var resolver = new DefaultAssemblyResolver();
            foreach (string reference in compiled.References.Select(Path.GetDirectoryName).Distinct())
                resolver.AddSearchDirectory(reference);
            using var input = new MemoryStream(compiled.InMemoryAssembly.PeData);
            byte[] symbols = compiled.InMemoryAssembly.PdbData;
            using var pdb = new MemoryStream(symbols ?? System.Array.Empty<byte>());
            bool hasSymbols = pdb.Length != 0;
            using var assembly = AssemblyDefinition.ReadAssembly(input, new ReaderParameters
            {
                AssemblyResolver = resolver,
                ReadSymbols = hasSymbols,
                SymbolStream = hasSymbols ? pdb : null,
                SymbolReaderProvider = hasSymbols ? new PortablePdbReaderProvider() : null
            });
            var module = assembly.MainModule;
            var baseTypes = new Dictionary<TypeDefinition, TypeDefinition>();
            TypeDefinition FindComponent(TypeDefinition type)
            {
                if (type == null || type.IsValueType || type.IsInterface || type.BaseType == null) return null;
                if (baseTypes.TryGetValue(type, out var cached)) return cached;
                if (type.FullName == ComponentTypeName) return baseTypes[type] = type;
                if (type.BaseType.FullName == typeof(object).FullName)
                    return baseTypes[type] = null;
                return baseTypes[type] = FindComponent(ResolveDeclaredType(type.BaseType));
            }

            if (!instrument(module, FindComponent)) return null;

            using var result = new MemoryStream();
            using var resultPdb = new MemoryStream();
            assembly.Write(result, new WriterParameters
            {
                WriteSymbols = hasSymbols,
                SymbolStream = hasSymbols ? resultPdb : null,
                SymbolWriterProvider = hasSymbols ? new PortablePdbWriterProvider() : null
            });
            return new ILPostProcessResult(new InMemoryAssembly(result.ToArray(), resultPdb.ToArray()));
        }


        internal static bool InheritsFrom(TypeReference type, TypeReference component)
        {
            try
            {
                var owner = ResolveDeclaredType(component)?.Module.Assembly.Name.FullName;
                for (var current = ResolveDeclaredType(type); current != null;)
                {
                    if (current.FullName == component.FullName && current.Module.Assembly.Name.FullName == owner)
                        return true;
                    if (current.BaseType == null || current.BaseType.FullName == typeof(object).FullName) break;
                    current = ResolveDeclaredType(current.BaseType);
                }
            }
            catch (AssemblyResolutionException) { }
            return false;
        }

        internal static TypeDefinition ResolveDeclaredType(TypeReference reference)
        {
            if (reference == null) return null;
            var type = reference.GetElementType();
            if (type is TypeDefinition definition) return definition;
            var scope = type.DeclaringType?.GetElementType().Scope ?? type.Scope;
            try
            {
                var module = scope is AssemblyNameReference assembly
                    ? type.Module.AssemblyResolver.Resolve(assembly).MainModule
                    : scope as ModuleDefinition;
                // ECS components are declared in script assemblies. Do not follow exported type forwarders.
                return module?.GetType(type.FullName);
            }
            catch (AssemblyResolutionException) { return null; }
        }


        internal static bool HasBody(MethodDefinition method) =>
            method != null && !method.IsStatic && method.HasBody && method.Body.Instructions.Count != 0;

        internal static void WeaveSetter(MethodDefinition method, bool trace,
            System.Action<ILProcessor, Instruction> insertCall)
        {
            var body = method.Body;
            body.SimplifyMacros();
            var il = body.GetILProcessor();
            var first = body.Instructions[0];
            var start = first;
            Instruction firstHook = null;
            Instruction exit = null;

            // A previous pass may already have built the shared normal-return block:
            // br start | gate: nop [ldloc dirty; brfalse exit] hooks: nop ... exit: ret | start: nop
            if (first.OpCode == OpCodes.Br && first.Operand is Instruction target &&
                target.OpCode == OpCodes.Nop && target.Previous?.OpCode == OpCodes.Ret &&
                first.Next?.OpCode == OpCodes.Nop)
            {
                var hook = first.Next.Next;
                if (hook?.OpCode == OpCodes.Ldloc && hook.Next?.OpCode == OpCodes.Brfalse &&
                    hook.Next.Operand == target.Previous) hook = hook.Next.Next;
                if (hook?.OpCode == OpCodes.Nop && hook.Next?.OpCode == OpCodes.Ldarg &&
                    hook.Next.Operand == body.ThisParameter &&
                    body.Instructions.Any(i => i.OpCode == OpCodes.Br && i.Operand == first.Next))
                {
                    start = target;
                    firstHook = hook;
                    exit = target.Previous;
                }
            }

            // Inspect only the setter body. The guard emitted by another pass is not a source branch.
            var source = body.Instructions.Skip(body.Instructions.IndexOf(start)).ToArray();
            var operations = source.Where(i => IsSetterOperation(method, i)).ToArray();
            if (trace && (operations.Length == 0 || !source.Any(i => i.OpCode.FlowControl == FlowControl.Cond_Branch)))
            {
                insertCall(il, first);
            }
            else
            {
                if (exit == null)
                {
                    var returns = source.Where(i => i.OpCode == OpCodes.Ret).ToArray();
                    if (returns.Length == 0) { body.OptimizeMacros(); return; }

                    start = il.Create(OpCodes.Nop);
                    var gate = il.Create(OpCodes.Nop);
                    firstHook = il.Create(OpCodes.Nop);
                    exit = il.Create(OpCodes.Ret);
                    il.InsertBefore(first, il.Create(OpCodes.Br, start));
                    il.InsertBefore(first, gate);
                    VariableDefinition dirty = null;
                    if (operations.Length != 0)
                    {
                        dirty = new VariableDefinition(method.Module.TypeSystem.Boolean);
                        body.Variables.Add(dirty);
                        il.InsertBefore(first, il.Create(OpCodes.Ldloc, dirty));
                        il.InsertBefore(first, il.Create(OpCodes.Brfalse, exit));
                        foreach (var operation in operations)
                        {
                            var set = il.Create(OpCodes.Ldc_I4_1);
                            il.InsertAfter(operation, set);
                            il.InsertAfter(set, il.Create(OpCodes.Stloc, dirty));
                        }
                    }
                    il.InsertBefore(first, firstHook);
                    il.InsertBefore(first, exit);
                    il.InsertBefore(first, start);
                    if (dirty != null)
                    {
                        il.InsertBefore(first, il.Create(OpCodes.Ldc_I4_0));
                        il.InsertBefore(first, il.Create(OpCodes.Stloc, dirty));
                    }
                    foreach (var ret in returns)
                    {
                        ret.OpCode = OpCodes.Br;
                        ret.Operand = gate;
                    }
                }
                // Report before SetChangeFlag regardless of the order Unity runs the processors.
                insertCall(il, trace ? firstHook.Next : exit);
            }
            body.OptimizeMacros();
        }

        static bool IsSetterOperation(MethodDefinition setter, Instruction instruction)
        {
            if (instruction.OpCode == OpCodes.Stfld && instruction.Operand is FieldReference field)
                return InheritsFrom(setter.DeclaringType, field.DeclaringType);

            if (instruction.OpCode == OpCodes.Initobj &&
                instruction.Previous?.OpCode == OpCodes.Ldflda &&
                instruction.Previous.Operand is FieldReference initializedField)
                return InheritsFrom(setter.DeclaringType, initializedField.DeclaringType);

            if ((instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt) &&
                instruction.Operand is MethodReference call && call.Name != ".ctor")
            {
                if (call.Name == nameof(WorldGraphAccessTrace.Report) &&
                    call.DeclaringType.FullName == nameof(Core) + "." + nameof(WorldGraphAccessTrace)) return false;
                return call.ReturnType.MetadataType == MetadataType.Void || instruction.Next?.OpCode == OpCodes.Pop;
            }

            return false;
        }

    }
}

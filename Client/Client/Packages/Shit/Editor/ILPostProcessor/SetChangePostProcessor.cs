using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Unity.CompilationPipeline.Common.ILPostProcessing;

namespace Shit.CodeGen
{
    public sealed class SetChangePostProcessor : ILPostProcessor
    {
        public override ILPostProcessor GetInstance() => this;
        public override bool WillProcess(ICompiledAssembly assembly) => true;
        public override ILPostProcessResult Process(ICompiledAssembly compiled) => ComponentWeaving.Process(compiled, Instrument);

        static bool Instrument(ModuleDefinition module, System.Func<TypeDefinition, TypeDefinition> findComponent)
        {
            bool changed = false;
            var bindings = new Dictionary<TypeDefinition, MethodReference>();
            foreach (var type in module.GetTypes())
            {
                if (!type.HasProperties) continue;
                var component = findComponent(type);
                if (component == null || component == type || SkipsChangeForType(type, component)) continue;
                if (!bindings.TryGetValue(component, out var change))
                {
                    change = module.ImportReference(component.Methods.Single(m => m.Name == ChangeMethodName &&
                        m.HasThis && !m.HasParameters && m.ReturnType.MetadataType == MetadataType.Void));
                    bindings.Add(component, change);
                }
                foreach (var property in type.Properties)
                {
                    var setter = property.SetMethod;
                    if (!ComponentWeaving.HasBody(setter) || SkipsChangeForProperty(property) || !NeedsChangeFlag(setter, change)) continue;
                    ComponentWeaving.WeaveSetter(setter, trace: false, (il, at) =>
                    {
                        il.InsertBefore(at, il.Create(OpCodes.Ldarg_0));
                        il.InsertBefore(at, il.Create(OpCodes.Callvirt, change));
                    });
                    changed = true;
                }
            }
            return changed;
        }

        const string ChangeMethodName = nameof(Core.SComponent.SetChangeFlag);
        const string ImmediateChangeMethodName = nameof(Core.SComponent.SetChange);

        static bool SkipsChange(ICustomAttributeProvider target) =>
            target.CustomAttributes.Any(attribute =>
                attribute.AttributeType.FullName == nameof(SkipSetChangeFlagAttribute));

        static bool SkipsChangeForType(TypeDefinition type, TypeDefinition component)
        {
            for (var current = type; current != null; current = ComponentWeaving.ResolveDeclaredType(current.BaseType))
            {
                if (SkipsChange(current)) return true;
                if (current.FullName == component.FullName) break;
            }
            return false;
        }

        static bool SkipsChangeForProperty(PropertyDefinition property)
        {
            if (SkipsChange(property)) return true;
            var setter = property.SetMethod;
            if (setter == null || !setter.HasBody) return false;
            foreach (var instruction in setter.Body.Instructions)
            {
                if (instruction.OpCode != OpCodes.Stfld || !(instruction.Operand is FieldReference field)) continue;
                var owner = ComponentWeaving.ResolveDeclaredType(field.DeclaringType);
                var definition = owner?.Fields.FirstOrDefault(candidate => candidate.Name == field.Name);
                if (definition != null && SkipsChange(definition)) return true;
            }
            return false;
        }

        static bool NeedsChangeFlag(MethodDefinition method, MethodReference changeFlag) =>
            changeFlag != null && !method.Body.Instructions.Any(instruction =>
                (instruction.OpCode == OpCodes.Call || instruction.OpCode == OpCodes.Callvirt) &&
                instruction.Operand is MethodReference called &&
                (called.Name == changeFlag.Name || called.Name == ImmediateChangeMethodName) &&
                called.HasThis && !called.HasParameters &&
                called.ReturnType.FullName == changeFlag.ReturnType.FullName &&
                ComponentWeaving.InheritsFrom(called.DeclaringType, changeFlag.DeclaringType));
    }
}

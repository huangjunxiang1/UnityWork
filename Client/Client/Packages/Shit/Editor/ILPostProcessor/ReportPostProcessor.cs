using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using Unity.CompilationPipeline.Common.ILPostProcessing;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;
using UnityTrace;

namespace Shit.CodeGen
{
    public sealed class ReportPostProcessor : ILPostProcessor
    {
        const string TraceTypeName = nameof(UnityTrace) + "." + nameof(WorldGraphAccessTrace);
        const string TraceMethodName = nameof(WorldGraphAccessTrace.Report);

        public override ILPostProcessor GetInstance() => this;
        public override bool WillProcess(ICompiledAssembly assembly) => ReadReportSetting(assembly);
        public override ILPostProcessResult Process(ICompiledAssembly compiled) =>
            WillProcess(compiled) ? ComponentWeaving.Process(compiled, Instrument) : null;

        // IL post-processing runs outside the Editor process. ShitSettings.Save writes this asset as text.
        static bool ReadReportSetting(ICompiledAssembly assembly)
        {
            const string projectMarker = "ProjectSettings/ProjectVersion.txt";
            const string field = "  " + nameof(ShitSettings.enableWorldGraphReport) + ":";
            var root = Directory.GetCurrentDirectory();
            if (!File.Exists(Path.Combine(root, projectMarker)))
            {
                // Some runners work from a build directory. Their project references live under Library.
                root = null;
                foreach (var reference in assembly.References)
                {
                    if (!Path.IsPathRooted(reference)) continue;
                    for (var dir = Directory.GetParent(reference); dir?.Parent != null; dir = dir.Parent)
                    {
                        if (dir.Name != "Library" || !File.Exists(Path.Combine(dir.Parent.FullName, projectMarker))) continue;
                        root = dir.Parent.FullName;
                        break;
                    }
                    if (root != null) break;
                }
                if (root == null) throw new DirectoryNotFoundException($"无法定位 Unity 工程以读取 {ShitSettings.SettingsPath}");
            }
            var path = Path.Combine(root, ShitSettings.SettingsPath);
            if (File.Exists(path))
                foreach (var line in File.ReadLines(path))
                    if (line.StartsWith(field, StringComparison.Ordinal))
                        return line.Substring(field.Length).Trim() == "1";
            return true;
        }

        static bool Instrument(ModuleDefinition module, Func<TypeDefinition, TypeDefinition> findComponent)
        {
            bool changed = false;
            var bindings = new Dictionary<TypeDefinition, MethodReference>();
            foreach (var type in module.GetTypes())
            {
                changed |= InstrumentSystemCalls(type, findComponent);
                if (!type.HasProperties) continue;
                var component = findComponent(type);
                if (component == null) continue;
                if (!bindings.TryGetValue(component, out var report))
                {
                    var definition = component.Module.GetType(TraceTypeName)?.Methods.Single(m =>
                        m.Name == TraceMethodName && m.IsStatic && m.Parameters.Count == 4);
                    report = definition == null ? null : module.ImportReference(definition);
                    bindings.Add(component, report);
                }
                if (report == null) continue;
                foreach (var property in type.Properties)
                {
                    if (property.HasParameters) continue;
                    changed |= InstrumentGetter(property.GetMethod, property.Name, report);
                    if (!ComponentWeaving.HasBody(property.SetMethod)) continue;
                    ComponentWeaving.WeaveSetter(property.SetMethod, trace: true,
                        (il, at) => InsertAccessReport(il, at, property.Name, report, write: true));
                    changed = true;
                }
            }
            return changed;
        }

        static bool InstrumentGetter(MethodDefinition method, string name, MethodReference report)
        {
            if (!ComponentWeaving.HasBody(method))
                return false;

            method.Body.SimplifyMacros();
            var il = method.Body.GetILProcessor();
            InsertAccessReport(il, method.Body.Instructions[0], name, report, write: false);
            method.Body.OptimizeMacros();
            return true;
        }

        // Both accessors pass the same receiver, declaring type and property name to Report.
        static void InsertAccessReport(ILProcessor il, Instruction at, string name, MethodReference report, bool write)
        {
            il.InsertBefore(at, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(at, il.Create(OpCodes.Ldtoken, il.Body.Method.DeclaringType));
            il.InsertBefore(at, il.Create(OpCodes.Ldstr, name));
            il.InsertBefore(at, il.Create(write ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
            il.InsertBefore(at, il.Create(OpCodes.Call, report));
        }

        static bool InstrumentSystemCalls(TypeDefinition type, Func<TypeDefinition, TypeDefinition> findComponent)
        {
            bool changed = false;
            foreach (var method in type.Methods)
            {
                if (!method.IsStatic || !method.HasBody || !method.HasCustomAttributes ||
                    !method.HasParameters || method.HasGenericParameters || type.HasGenericParameters) continue;
                foreach (var parameter in method.Parameters)
                {
                    var argument = ComponentWeaving.ResolveDeclaredType(parameter.ParameterType);
                    var systemComponent = findComponent(argument);
                    if (systemComponent == null || parameter.ParameterType.IsByReference) continue;
                    var runtimeModule = systemComponent.Module;
                    var systemAttribute = runtimeModule.GetType(nameof(SystemAttribute));
                    if (systemAttribute == null || !method.CustomAttributes.Any(attribute =>
                        ComponentWeaving.InheritsFrom(attribute.AttributeType, systemAttribute))) break;
                    var tracer = runtimeModule.GetType(TraceTypeName)?.Methods.SingleOrDefault(candidate =>
                        candidate.Name == nameof(WorldGraphAccessTrace.ReportSystemCall));
                    if (tracer == null) break;
                    var il = method.Body.GetILProcessor();
                    var first = method.Body.Instructions[0];
                    il.InsertBefore(first, il.Create(OpCodes.Ldarg, parameter));
                    il.InsertBefore(first, il.Create(OpCodes.Ldtoken, method));
                    il.InsertBefore(first, il.Create(OpCodes.Call, type.Module.ImportReference(tracer)));
                    changed = true;
                    break;
                }
            }
            return changed;
        }
    }
}

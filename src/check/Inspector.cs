using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ExceptionHandler = Mono.Cecil.Cil.ExceptionHandler;
using ICustomAttributeProvider = Mono.Cecil.ICustomAttributeProvider;
using MethodBody = Mono.Cecil.Cil.MethodBody;

namespace EasyModLoader.Check
{
    /// <summary>
    /// Goes through the finished code of a mod, instruction by instruction, and makes the version that runs in the sandbox:
    ///   - a call that needs permission gets a question to the sandbox in front of it,
    ///   - a call whose arguments matter goes to a small function that filters them first,
    ///   - functions of the operating system and raw memory are cut off.
    /// It reads the compiled code and not the source, so comments, aliases and odd formatting hide nothing, and libraries
    /// without source are treated the same way.
    /// </summary>
    internal sealed class Inspector
    {
        private readonly CheckJob job;
        private readonly CheckResult result;
        private readonly Libraries libraries;
        private readonly HashSet<string> reported = new HashSet<string>();
        private readonly Dictionary<string, Rule> rules = new Dictionary<string, Rule>();
        private readonly Dictionary<string, MethodDefinition> wrappers = new Dictionary<string, MethodDefinition>();

        private ModuleDefinition module;
        private TypeDefinition helper;
        private FieldDefinition box;
        private MethodReference demand, refuse;
        private bool fromSource;

        public Inspector(CheckJob job, CheckResult result)
        {
            this.job = job;
            this.result = result;
            libraries = new Libraries(job);
        }

        private void Report(string kind, string what, bool virus = false)
        {
            // Nobody but a virus puts things into the Workshop in the player's name. That is how they spread in 2026.
            if (reported.Add(kind + "|" + what)) result.Findings.Add(new Finding(kind, what, virus || kind == "upload"));
        }

        public void Run(byte[] image)
        {
            fromSource = job.Library == null;
            try
            {
                module = ModuleDefinition.ReadModule(new MemoryStream(image), new ReaderParameters { AssemblyResolver = libraries, ReadingMode = ReadingMode.Immediate, InMemory = true });
                if ((module.Attributes & ModuleAttributes.ILOnly) == 0) throw new BadImageFormatException("it contains native code");
                if (module.GetType(Loading.Helper) != null) throw new BadImageFormatException("it pretends to have been checked");
                // A path in place of a name would make the runtime load some other file past every check.
                if (module.AssemblyReferences.Any(r => HasPath(r.Name) || HasPath(r.Culture)) || HasPath(module.Assembly.Name.Name) || HasPath(module.Assembly.Name.Culture) || module.Assembly.Modules.Count > 1)
                    throw new BadImageFormatException("it refers to other files by their path");
                foreach (Resource resource in module.Resources.Where(r => r.ResourceType != ResourceType.Embedded).ToArray()) module.Resources.Remove(resource);
                foreach (AssemblyNameReference reference in module.AssemblyReferences.Where(r => !libraries.Has(r.Name))) Report("missing", reference.Name);
                if (!fromSource) RenameOldTypes();
                Threats.Look(module, Report);
                AddHelper();
                CleanAttributes(module.Assembly);
                CleanAttributes(module);
                foreach (TypeDefinition type in module.GetTypes().Where(t => t != helper).ToArray())
                {
                    CheckLayout(type);
                    CleanAttributes(type);
                    foreach (ICustomAttributeProvider member in type.Fields.Concat<ICustomAttributeProvider>(type.Properties).Concat(type.Events)) CleanAttributes(member);
                    foreach (MethodDefinition method in type.Methods.ToArray())
                    {
                        foreach (ICustomAttributeProvider part in method.Parameters.Concat<ICustomAttributeProvider>(new ICustomAttributeProvider[] { method, method.MethodReturnType }).Concat(method.GenericParameters)) CleanAttributes(part);
                        if (method.HasBody) Rewrite(method);
                        else if (!method.IsAbstract && !IsDelegate(type)) CutOff(method);
                    }
                }
                module.Mvid = Guid.NewGuid();
                module.Attributes &= ~(ModuleAttributes.StrongNameSigned | ModuleAttributes.Required32Bit);
                if (!fromSource)
                {
                    CheckOverrides();
                    foreach (KeyValuePair<MethodDefinition, string> twisted in Verifier.Find(module, libraries))
                    {
                        string where = twisted.Key.DeclaringType.Name + "." + twisted.Key.Name, kind = Verifier.IsMissing(twisted.Value) ? Gone.Kind : "native";
                        Report(kind, kind == Gone.Kind ? where : "code that breaks the rules in " + where + " (" + twisted.Value + ")");
                        Empty(twisted.Key, kind, where);
                    }
                }
                NameUniquely(image);
                using (var safe = new MemoryStream())
                {
                    module.Write(safe);
                    result.Safe = safe.ToArray();
                    result.Id = module.Mvid.ToString();
                }
            }
            catch (Exception e)
            {
                result.Safe = null;
                result.Errors = new[] { e is BadImageFormatException ? e.Message : e.GetType().Name + ": " + e.Message };
                Report("hidden", e is BadImageFormatException ? e.Message : e.GetType().Name);
            }
        }

        /// <summary>
        /// The runtime hands out only one library per name. Two mods with different versions of one library would get in each
        /// other's way, and code that was checked together with one library could end up with another. So the names get an
        /// addition that belongs to the mod and the content.
        /// </summary>
        private void NameUniquely(byte[] image)
        {
            foreach (AssemblyNameReference reference in module.AssemblyReferences.Where(r => libraries.IsOwn(r.Name)).ToArray()) reference.Name = Loading.UniqueName(reference.Name, libraries.Image(reference.Name), job.Key);
            string name = module.Assembly.Name.Name;
            module.Assembly.Name.Name = fromSource ? name + "_safe" : Loading.UniqueName(name, image, job.Key); // the name of the scripts holds their content already
        }

        private static bool HasPath(string name) => name != null && (name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name.Contains(".."));

        // ---- the class that every checked assembly gets ----

        private void AddHelper()
        {
            helper = new TypeDefinition("", Loading.Helper, Mono.Cecil.TypeAttributes.Class | Mono.Cecil.TypeAttributes.Abstract | Mono.Cecil.TypeAttributes.Sealed | Mono.Cecil.TypeAttributes.NotPublic, module.TypeSystem.Object);
            TypeReference sandbox = module.ImportReference(typeof(Sandbox));
            box = new FieldDefinition("box", Mono.Cecil.FieldAttributes.Assembly | Mono.Cecil.FieldAttributes.Static | Mono.Cecil.FieldAttributes.InitOnly, sandbox);
            helper.Fields.Add(box);
            var start = new MethodDefinition(".cctor", Mono.Cecil.MethodAttributes.Private | Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.HideBySig
                | Mono.Cecil.MethodAttributes.SpecialName | Mono.Cecil.MethodAttributes.RTSpecialName, module.TypeSystem.Void);
            ILProcessor il = start.Body.GetILProcessor();
            il.Emit(OpCodes.Ldstr, job.Key);
            il.Emit(OpCodes.Call, module.ImportReference(typeof(Sandbox).GetMethod("Of")));
            il.Emit(OpCodes.Stsfld, box);
            il.Emit(OpCodes.Ret);
            helper.Methods.Add(start);
            module.Types.Add(helper);
            demand = module.ImportReference(typeof(Sandbox).GetMethod("Demand"));
            refuse = module.ImportReference(typeof(Sandbox).GetMethod("Refuse"));
        }

        // ---- attributes ----

        /// <summary>
        /// Attributes are data, but others act on them: Json.NET, for example, makes the converter that one names, whatever
        /// class that is. Only those stay that the mod could have used in its code.
        /// </summary>
        private void CleanAttributes(ICustomAttributeProvider holder)
        {
            if (!holder.HasCustomAttributes) return;
            foreach (CustomAttribute attribute in holder.CustomAttributes.ToArray())
            {
                bool harmless;
                try
                {
                    harmless = RuleOf(attribute.Constructor).Verdict == Verdict.Allow
                        && attribute.ConstructorArguments.Concat(attribute.Properties.Select(p => p.Argument)).Concat(attribute.Fields.Select(f => f.Argument)).All(IsHarmless);
                }
                catch (Exception) { harmless = false; } // cannot be read
                if (!harmless) holder.CustomAttributes.Remove(attribute);
            }
        }

        /// <summary>An argument that names a class: it has to be one the mod could make an object of.</summary>
        private bool IsHarmless(CustomAttributeArgument argument)
        {
            if (argument.Value is CustomAttributeArgument inner) return IsHarmless(inner);
            if (argument.Value is CustomAttributeArgument[] many) return many.All(IsHarmless);
            if (!(argument.Value is TypeReference named)) return !(argument.Value is string text) || !(text.Contains(",") && HasPath(text));
            if (HasPath(named.Scope?.Name) || RuleOfType(named).Verdict != Verdict.Allow) return false;
            TypeDefinition definition = Resolve(named.GetElementType());
            return definition != null && (Outside(definition, out _) == Rule.Free || definition.Methods.Where(m => m.IsConstructor && !m.IsStatic && m.IsPublic).All(m => RuleOf(m).Verdict == Verdict.Allow));
        }

        // ---- things that cannot be allowed one call at a time ----

        /// <summary>Functions of the operating system have no code to look at. They are replaced by one that refuses.</summary>
        private void CutOff(MethodDefinition method)
        {
            string what = method.PInvokeInfo != null ? method.PInvokeInfo.Module.Name + ": " + (string.IsNullOrEmpty(method.PInvokeInfo.EntryPoint) ? method.Name : method.PInvokeInfo.EntryPoint) : method.FullName;
            Report("native", what);
            Empty(method, "native", what);
        }

        /// <summary>Whatever the function does, now it only refuses.</summary>
        private void Empty(MethodDefinition method, string kind, string what)
        {
            method.PInvokeInfo = null;
            method.IsPInvokeImpl = false;
            method.ImplAttributes = Mono.Cecil.MethodImplAttributes.IL | Mono.Cecil.MethodImplAttributes.Managed;
            method.Body = new MethodBody(method);
            ILProcessor il = method.Body.GetILProcessor();
            il.Emit(OpCodes.Ldsfld, box);
            il.Emit(OpCodes.Ldstr, kind);
            il.Emit(OpCodes.Ldstr, what);
            il.Emit(OpCodes.Callvirt, refuse);
            il.Emit(OpCodes.Throw);
        }

        /// <summary>A function that takes the place of another one has to look the same from outside. No compiler gets this wrong.</summary>
        private void CheckOverrides()
        {
            foreach (MethodDefinition method in module.GetTypes().SelectMany(t => t.Methods))
            foreach (MethodReference replaced in method.Overrides)
            {
                IList<TypeReference> arguments = (replaced.DeclaringType as GenericInstanceType)?.GenericArguments.ToArray();
                TypeReference Seen(TypeReference type) => Translate(type, p => p.Type == GenericParameterType.Type && arguments != null && p.Position < arguments.Count ? arguments[p.Position] : p);
                if (method.Parameters.Count != replaced.Parameters.Count || method.HasThis != replaced.HasThis || Text(Seen(replaced.ReturnType)) != Text(method.ReturnType)
                    || !replaced.Parameters.Select(p => Text(Seen(p.ParameterType))).SequenceEqual(method.Parameters.Select(p => Text(p.ParameterType))))
                    throw new BadImageFormatException(method.FullName + " pretends to be " + replaced.FullName);
            }
        }

        /// <summary>Two references in the same place would let a mod pass one kind of object off as another. The fields are moved apart.</summary>
        private void CheckLayout(TypeDefinition type)
        {
            if (!type.IsExplicitLayout || !type.Fields.Any(f => !f.IsStatic && HoldsReferences(f.FieldType, 0))) return;
            type.IsExplicitLayout = false;
            type.IsSequentialLayout = true;
            foreach (FieldDefinition field in type.Fields) field.Offset = -1;
            type.PackingSize = -1;
            type.ClassSize = -1;
            Report("native", "references that share their memory in " + type.FullName);
        }

        private static bool HoldsReferences(TypeReference type, int depth)
        {
            if (type.IsPrimitive || type.IsPointer) return false;
            if (!type.IsValueType || type.IsGenericParameter || depth > 8) return true;
            TypeDefinition definition = Resolve(type);
            return definition == null || !definition.IsEnum && definition.Fields.Any(f => !f.IsStatic && f.FieldType != type && HoldsReferences(f.FieldType, depth + 1));
        }

        private static bool IsUnsafe(MethodDefinition method)
        {
            if (method.Body.Variables.Any(v => HasPointer(v.VariableType)) || method.Parameters.Any(p => HasPointer(p.ParameterType)) || HasPointer(method.ReturnType)) return true;
            foreach (Instruction at in method.Body.Instructions)
            {
                switch (at.OpCode.Code)
                {
                    case Code.Calli: case Code.Cpblk: case Code.Initblk: case Code.Localloc: case Code.Jmp: case Code.Arglist:
                    case Code.Mkrefany: case Code.Refanytype: case Code.Refanyval: case Code.Unaligned:
                        return true;
                    case Code.Conv_U: case Code.Conv_I: case Code.Conv_U8: case Code.Conv_I8: // the address of a variable as a number
                        if (at.Previous != null && IsAddress(at.Previous, method)) return true;
                        break;
                }
                if (at.Operand is TypeReference type && HasPointer(type) || at.Operand is FieldReference field && HasPointer(field.FieldType)) return true;
            }
            return false;
        }

        private static bool IsAddress(Instruction at, MethodDefinition method)
        {
            switch (at.OpCode.Code)
            {
                case Code.Ldloca: case Code.Ldloca_S: case Code.Ldarga: case Code.Ldarga_S: case Code.Ldflda: case Code.Ldsflda: case Code.Ldelema: return true;
                case Code.Ldarg: case Code.Ldarg_S: return at.Operand is ParameterDefinition p && p.ParameterType.IsByReference;
                case Code.Ldloc: case Code.Ldloc_S: return at.Operand is VariableDefinition v && Address(v.VariableType);
                case Code.Ldloc_0: case Code.Ldloc_1: case Code.Ldloc_2: case Code.Ldloc_3: return Address(method.Body.Variables[at.OpCode.Code - Code.Ldloc_0].VariableType);
                case Code.Ldarg_0: case Code.Ldarg_1: case Code.Ldarg_2: case Code.Ldarg_3:
                    int n = at.OpCode.Code - Code.Ldarg_0 - (method.HasThis ? 1 : 0);
                    return n >= 0 ? n < method.Parameters.Count && method.Parameters[n].ParameterType.IsByReference : method.DeclaringType.IsValueType;
                default: return false;
            }
        }

        private static bool Address(TypeReference type) => type.IsByReference || type.IsPinned;

        private static bool HasPointer(TypeReference type)
        {
            for (; type != null; type = (type as TypeSpecification)?.ElementType)
            {
                if (type.IsPointer || type.IsFunctionPointer) return true;
                if (type is GenericInstanceType generic && generic.GenericArguments.Any(HasPointer)) return true;
            }
            return false;
        }

        // ---- the instructions ----

        private void Rewrite(MethodDefinition method)
        {
            MethodBody body = method.Body;
            body.InitLocals = true; // variables that start with whatever lies in memory are no use to anybody honest
            bool changed = false;
            Instruction[] instructions = body.Instructions.ToArray();
            foreach (Instruction at in instructions)
            {
                if (at.OpCode.Code == Code.Ldtoken) continue; // only a description; using it goes through reflection
                if (at.Operand is MethodReference called) changed |= RewriteCall(method, at, called);
                else if (at.Operand is FieldReference field)
                {
                    Rule rule = RuleOf(field);
                    if (rule.Verdict == Verdict.Allow && (at.OpCode.Code == Code.Ldfld || at.OpCode.Code == Code.Ldsfld || !rule.ReadOnly && !IsConstant(field))) continue;
                    if (rule.Verdict == Verdict.Allow && !rule.ReadOnly) rule = Rule.Ask("code");
                    changed = true;
                    if (rule == Gone && !field.ContainsGenericParameter && StandIn(at, field)) Report(Gone.Kind, Short(field));
                    else Ask(body, at, rule.Kind, Short(field));
                }
            }
            string reason = !fromSource && IsUnsafe(method) ? "work with raw memory" : TakesPartInCalls(method) ? "take part in how Unity makes calls" : null;
            if (reason != null)
            {
                Ask(body, body.Instructions[0], reason[0] == 'w' ? "native" : "code", reason + " in " + method.DeclaringType.Name + "." + method.Name);
                changed = true;
            }
            if (changed) LengthenJumps(body);
        }

        // An event class of its own could tell Unity to call any function at all.
        private static bool TakesPartInCalls(MethodDefinition method) =>
            method.IsVirtual && (method.Name == "FindMethod_Impl" || method.Name == "GetDelegate") && Bases(method.DeclaringType).Any(b => b.FullName == "UnityEngine.Events.UnityEventBase");

        private bool RewriteCall(MethodDefinition inside, Instruction at, MethodReference called)
        {
            bool changed = false;
            if (called is GenericInstanceMethod generic)
                foreach (TypeReference argument in generic.GenericArguments)
                {
                    Rule about = RuleOfType(argument);
                    if (about.Verdict != Verdict.Ask) continue;
                    Ask(inside.Body, at, about.Kind, argument.FullName);
                    return true;
                }

            MethodReference target = called is GenericInstanceMethod instance ? instance.ElementMethod : called;
            if (!fromSource && Replaced(target) is MethodReference newer) { at.Operand = newer; at.OpCode = OpCodes.Call; return true; }
            Rule rule = RuleOf(target);
            if (rule.Verdict == Verdict.Allow) return changed;

            string what = Short(target);
            if (rule == Gone && at.OpCode.Code != Code.Ldvirtftn && !(target.Name == ".ctor" && at.OpCode.Code == Code.Call))
            {
                Report(Gone.Kind, what);
                TypeReference[] takes = (target.HasThis && at.OpCode.Code != Code.Newobj ? new[] { Receiver(target.DeclaringType) } : new TypeReference[0]).Concat(target.Parameters.Select(p => p.ParameterType)).ToArray();
                TypeReference gives = at.OpCode.Code == Code.Newobj ? target.DeclaringType : target.ReturnType;
                if (!(called is GenericInstanceMethod) && !takes.Concat(new[] { gives }).Any(t => t.ContainsGenericParameter)) { StandIn(at, what, gives, takes); return true; }
            }
            if (rule.Verdict == Verdict.Ask) { Ask(inside.Body, at, rule.Kind, what); return true; }
            if (rule.Filters != null && rule.Filters.ContainsValue("url") && target.DeclaringType.FullName.StartsWith("System.Net.")) Report("internet", what);

            bool baseConstructor = target.Name == ".ctor" && at.OpCode.Code == Code.Call;
            bool constrained = at.Previous != null && at.Previous.OpCode.Code == Code.Constrained;
            MethodDefinition wrapper = baseConstructor || constrained || at.OpCode.Code == Code.Jmp ? null : Wrapper(target, at.OpCode, rule);
            if (wrapper == null) { Ask(inside.Body, at, rule.Kind, what); return true; }

            MethodReference use = wrapper;
            if (wrapper.HasGenericParameters)
            {
                var closed = new GenericInstanceMethod(wrapper);
                if (called is GenericInstanceMethod with) foreach (TypeReference argument in with.GenericArguments) closed.GenericArguments.Add(argument);
                foreach (GenericParameter argument in Borrowed(target.DeclaringType)) closed.GenericArguments.Add(argument);
                use = closed;
            }
            switch (at.OpCode.Code)
            {
                case Code.Ldftn:
                    at.Operand = use;
                    break;
                case Code.Ldvirtftn: // the object is on the stack once more; a plain function does not want it
                    at.OpCode = OpCodes.Pop;
                    at.Operand = null;
                    inside.Body.GetILProcessor().InsertAfter(at, Instruction.Create(OpCodes.Ldftn, use));
                    break;
                default:
                    at.OpCode = OpCodes.Call;
                    at.Operand = use;
                    break;
            }
            return true;
        }

        /// <summary>Puts "may I?" in front of an instruction. Jumps to the instruction lead to the question.</summary>
        private void Ask(MethodBody body, Instruction at, string kind, string what)
        {
            Report(kind, what);
            while (at.Previous != null && at.Previous.OpCode.OpCodeType == OpCodeType.Prefix) at = at.Previous; // "constrained" and the like belong to what follows
            ILProcessor il = body.GetILProcessor();
            Instruction moved = Instruction.Create(OpCodes.Nop);
            moved.OpCode = at.OpCode;
            moved.Operand = at.Operand;
            at.OpCode = OpCodes.Ldsfld;
            at.Operand = box;
            Instruction last = at;
            foreach (Instruction next in new[] { Instruction.Create(OpCodes.Ldstr, kind), Instruction.Create(OpCodes.Ldstr, what), Instruction.Create(OpCodes.Callvirt, demand), moved })
            {
                il.InsertAfter(last, next);
                last = next;
            }
        }

        private static readonly Dictionary<Code, OpCode> Long = new Dictionary<Code, OpCode>
        {
            { Code.Br_S, OpCodes.Br }, { Code.Brfalse_S, OpCodes.Brfalse }, { Code.Brtrue_S, OpCodes.Brtrue }, { Code.Beq_S, OpCodes.Beq }, { Code.Bge_S, OpCodes.Bge },
            { Code.Bgt_S, OpCodes.Bgt }, { Code.Ble_S, OpCodes.Ble }, { Code.Blt_S, OpCodes.Blt }, { Code.Bne_Un_S, OpCodes.Bne_Un }, { Code.Bge_Un_S, OpCodes.Bge_Un },
            { Code.Bgt_Un_S, OpCodes.Bgt_Un }, { Code.Ble_Un_S, OpCodes.Ble_Un }, { Code.Blt_Un_S, OpCodes.Blt_Un }, { Code.Leave_S, OpCodes.Leave }
        };

        private static void LengthenJumps(MethodBody body)
        {
            foreach (Instruction at in body.Instructions) if (Long.TryGetValue(at.OpCode.Code, out OpCode jump)) at.OpCode = jump;
        }

        // ---- functions that filter the arguments of a call ----

        /// <summary>One function per guarded call: takes the same arguments, looks at them, and makes the call. Null when there can be none.</summary>
        private MethodDefinition Wrapper(MethodReference target, OpCode call, Rule rule)
        {
            bool make = call.Code == Code.Newobj, hasThis = target.HasThis && !make;
            string key = (make ? "new " : call.Code == Code.Call ? "call " : "") + target.FullName;
            if (wrappers.TryGetValue(key, out MethodDefinition known)) return known;
            var wrapper = new MethodDefinition(target.Name.Trim('.') + "_" + wrappers.Count, Mono.Cecil.MethodAttributes.Assembly | Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.HideBySig, module.TypeSystem.Void);
            foreach (GenericParameter parameter in target.GenericParameters) wrapper.GenericParameters.Add(new GenericParameter(parameter.Name, wrapper));
            // An owner like Expression<Func<T>> mentions a T of the calling function. The wrapper gets it as a parameter of its own.
            GenericParameter[] borrowed = Borrowed(target.DeclaringType).ToArray();
            foreach (GenericParameter parameter in borrowed) wrapper.GenericParameters.Add(new GenericParameter(parameter.Name, wrapper));
            GenericParameter[] models = (target.HasGenericParameters ? target.Resolve().GenericParameters.ToArray() : new GenericParameter[0]).Concat(borrowed).ToArray();
            for (int i = 0; i < models.Length; i++) // "where T : Component" has to hold for the wrapper as well
            {
                wrapper.GenericParameters[i].Attributes = models[i].Attributes & Mono.Cecil.GenericParameterAttributes.SpecialConstraintMask;
                foreach (GenericParameterConstraint constraint in models[i].Constraints.Where(c => !c.ConstraintType.ContainsGenericParameter))
                    wrapper.GenericParameters[i].Constraints.Add(new GenericParameterConstraint(module.ImportReference(constraint.ConstraintType)));
            }
            TypeReference Own(TypeReference type) => Translate(type, p => { int at = Array.FindIndex(borrowed, b => Same(b, p)); return at < 0 ? p : wrapper.GenericParameters[target.GenericParameters.Count + at]; });
            TypeReference owner = Own(target.DeclaringType);
            TypeReference Here(TypeReference type) => Translate(type, p => p.Type == GenericParameterType.Method ? wrapper.GenericParameters[p.Position] : ((GenericInstanceType)owner).GenericArguments[p.Position]);

            wrapper.ReturnType = make ? owner : Here(target.ReturnType);
            if (hasThis) wrapper.Parameters.Add(new ParameterDefinition(owner.IsValueType ? new ByReferenceType(owner) : owner));
            foreach (ParameterDefinition parameter in target.Parameters) wrapper.Parameters.Add(new ParameterDefinition(Here(parameter.ParameterType)));

            MethodReference original = target;
            if (borrowed.Length > 0)
            {
                original = new MethodReference(target.Name, target.ReturnType, owner) { HasThis = target.HasThis, ExplicitThis = target.ExplicitThis, CallingConvention = target.CallingConvention };
                foreach (ParameterDefinition parameter in target.Parameters) original.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
                if (target.HasGenericParameters) return null;
            }
            else if (target.HasGenericParameters)
            {
                var instance = new GenericInstanceMethod(target);
                foreach (GenericParameter parameter in wrapper.GenericParameters) instance.GenericArguments.Add(parameter);
                original = instance;
            }

            ILProcessor il = wrapper.Body.GetILProcessor();
            if (rule.Verdict == Verdict.Swap)
            {
                MethodInfo ours = Functions.Replacement(rule.Function, wrapper.Parameters.Select(p => Text(p.ParameterType)).ToArray(), target.GenericParameters.Count);
                if (ours == null) return null;
                foreach (ParameterDefinition parameter in wrapper.Parameters) il.Emit(OpCodes.Ldarg, parameter);
                il.Emit(OpCodes.Ldsfld, box);
                il.Emit(OpCodes.Call, Close(module.ImportReference(ours), wrapper.GenericParameters));
            }
            else
            {
                for (int i = 0; i < wrapper.Parameters.Count; i++)
                {
                    ParameterDefinition parameter = wrapper.Parameters[i];
                    il.Emit(OpCodes.Ldarg, parameter);
                    if (rule.Filters.TryGetValue(hasThis ? i - 1 : i, out string filter) && !Emit(il, filter, parameter.ParameterType, wrapper)) return null;
                }
                il.Emit(call.Code == Code.Newobj ? OpCodes.Newobj : call.Code == Code.Call || !hasThis ? OpCodes.Call : OpCodes.Callvirt, original);
                if (rule.Filters.TryGetValue(Rule.Result, out string last) && !Emit(il, last, wrapper.ReturnType, wrapper)) return null;
            }
            il.Emit(OpCodes.Ret);
            helper.Methods.Add(wrapper);
            return wrappers[key] = wrapper;
        }

        /// <summary>Sends the value on top of the stack through a filter. False when that value needs permission instead.</summary>
        private bool Emit(ILProcessor il, string filter, TypeReference type, MethodDefinition wrapper)
        {
            string text = Text(type);
            if (Functions.Unfiltered(filter, text) != null) return false;
            MethodInfo ours = Functions.Filter(filter, text, !type.IsValueType);
            if (ours == null) return true; // nothing to look at, for example a stream instead of a path
            if (filter == "open")
            {
                LoadOption(il, wrapper, "System.IO.FileMode", (int)FileMode.OpenOrCreate);
                LoadOption(il, wrapper, "System.IO.FileAccess", (int)FileAccess.ReadWrite);
            }
            il.Emit(OpCodes.Ldsfld, box);
            il.Emit(OpCodes.Call, ours.IsGenericMethodDefinition ? Close(module.ImportReference(ours), new[] { type }) : module.ImportReference(ours));
            return true;
        }

        private static void LoadOption(ILProcessor il, MethodDefinition wrapper, string type, int otherwise)
        {
            ParameterDefinition given = wrapper.Parameters.FirstOrDefault(p => p.ParameterType.FullName == type);
            if (given != null) il.Emit(OpCodes.Ldarg, given); else il.Emit(OpCodes.Ldc_I4, otherwise);
        }

        private static MethodReference Close(MethodReference method, IEnumerable<TypeReference> arguments)
        {
            if (!method.HasGenericParameters) return method;
            var closed = new GenericInstanceMethod(method);
            foreach (TypeReference argument in arguments) closed.GenericArguments.Add(argument);
            return closed;
        }

        /// <summary>The type parameters of the calling function or class that the owner of a function mentions.</summary>
        private static IEnumerable<GenericParameter> Borrowed(TypeReference owner)
        {
            var found = new List<GenericParameter>();
            void Look(TypeReference type)
            {
                if (type is GenericParameter parameter) { if (!found.Any(f => Same(f, parameter))) found.Add(parameter); }
                else if (type is GenericInstanceType generic) foreach (TypeReference argument in generic.GenericArguments) Look(argument);
                else if (type is TypeSpecification special) Look(special.ElementType);
            }
            if (owner is GenericInstanceType closed) Look(closed);
            return found;
        }

        private static bool Same(GenericParameter a, GenericParameter b) => a.Type == b.Type && a.Position == b.Position;

        /// <summary>The type as seen from the wrapper: other type parameters in the place of the original ones.</summary>
        private static TypeReference Translate(TypeReference type, Func<GenericParameter, TypeReference> translate)
        {
            switch (type)
            {
                case GenericParameter parameter: return translate(parameter);
                case ByReferenceType reference: return new ByReferenceType(Translate(reference.ElementType, translate));
                case ArrayType array: return array.IsVector ? new ArrayType(Translate(array.ElementType, translate)) : new ArrayType(Translate(array.ElementType, translate), array.Rank);
                case GenericInstanceType generic:
                    var instance = new GenericInstanceType(generic.ElementType);
                    foreach (TypeReference argument in generic.GenericArguments) instance.GenericArguments.Add(Translate(argument, translate));
                    return instance;
                case RequiredModifierType required: return Translate(required.ElementType, translate);
                case OptionalModifierType optional: return Translate(optional.ElementType, translate);
                default: return type;
            }
        }

        /// <summary>The same text as Functions.Text() makes of a type at run time.</summary>
        private static string Text(TypeReference type)
        {
            switch (type)
            {
                case RequiredModifierType required: return Text(required.ElementType);
                case OptionalModifierType optional: return Text(optional.ElementType);
                case ByReferenceType reference: return Text(reference.ElementType) + "&";
                case ArrayType array: return Text(array.ElementType) + "[]";
                case GenericParameter parameter: return "!" + parameter.Position;
                case GenericInstanceType generic: return Name(generic.ElementType) + "<" + string.Join(",", generic.GenericArguments.Select(Text)) + ">";
                default: return Name(type);
            }
        }

        // ---- things that exist no longer ----

        private static readonly Rule Gone = Rule.Ask("missing");
        private static TypeReference Receiver(TypeReference type) => type.IsValueType ? new ByReferenceType(type) : type;

        /// <summary>
        /// Mods made for an older game use functions that are gone. One such call would keep the whole function around it from
        /// running, so it goes to a stand-in that only fails when it is really reached.
        /// </summary>
        private void StandIn(Instruction at, string what, TypeReference gives, params TypeReference[] takes)
        {
            string key = "gone " + what + "(" + string.Join(",", takes.Select(t => t.FullName)) + ")" + gives.FullName;
            if (!wrappers.TryGetValue(key, out MethodDefinition standIn))
            {
                wrappers[key] = standIn = new MethodDefinition("gone_" + wrappers.Count, Mono.Cecil.MethodAttributes.Assembly | Mono.Cecil.MethodAttributes.Static | Mono.Cecil.MethodAttributes.HideBySig, gives);
                foreach (TypeReference type in takes) standIn.Parameters.Add(new ParameterDefinition(type));
                ILProcessor il = standIn.Body.GetILProcessor();
                il.Emit(OpCodes.Ldsfld, box);
                il.Emit(OpCodes.Ldstr, Gone.Kind);
                il.Emit(OpCodes.Ldstr, what);
                il.Emit(OpCodes.Callvirt, refuse);
                il.Emit(OpCodes.Throw);
                helper.Methods.Add(standIn);
            }
            if (at.OpCode.Code != Code.Ldftn) at.OpCode = OpCodes.Call;
            at.Operand = standIn;
        }

        private bool StandIn(Instruction at, FieldReference field)
        {
            string what = Short(field);
            TypeReference owner = field.DeclaringType, type = field.FieldType, nothing = module.TypeSystem.Void;
            switch (at.OpCode.Code)
            {
                case Code.Ldsfld: StandIn(at, what, type); return true;
                case Code.Ldsflda: StandIn(at, what, new ByReferenceType(type)); return true;
                case Code.Stsfld: StandIn(at, what, nothing, type); return true;
                case Code.Ldfld when !owner.IsValueType: StandIn(at, what, type, owner); return true;
                case Code.Ldflda when !owner.IsValueType: StandIn(at, what, new ByReferenceType(type), owner); return true;
                case Code.Stfld when !owner.IsValueType: StandIn(at, what, nothing, owner, type); return true;
                default: return false;
            }
        }

        // ---- asking the policy ----

        private static string Name(TypeReference type) => Policy.Plain(type.FullName.Replace('/', '+'));
        private static string Short(MemberReference member) => member.DeclaringType.GetElementType().FullName + "." + member.Name;

        private static TypeDefinition Resolve(TypeReference type)
        {
            try { return type.Resolve(); }
            catch (AssemblyResolutionException) { return null; }
        }

        private static IEnumerable<TypeReference> Bases(TypeDefinition type)
        {
            for (TypeReference at = type.BaseType; at != null; at = Resolve(at)?.BaseType) yield return at.GetElementType();
        }

        private static bool IsDelegate(TypeDefinition type) => type.BaseType != null && type.BaseType.FullName == "System.MulticastDelegate";
        private static bool IsHarmless(TypeDefinition type) => type.IsEnum || IsDelegate(type) || type.FullName == "System.Exception" || Bases(type).Any(b => b.FullName == "System.Exception");
        private static bool IsVisible(TypeDefinition type) => type.IsNested ? (type.IsNestedPublic || type.IsNestedFamily || type.IsNestedFamilyOrAssembly) && IsVisible(type.DeclaringType) : type.IsPublic;

        /// <summary>A compiler does not let anybody change these. By hand it can be done, and the system relies on some of them.</summary>
        private bool IsConstant(FieldReference field)
        {
            FieldDefinition definition = field.Resolve();
            return definition != null && definition.IsInitOnly && Outside(definition.DeclaringType, out _) != Rule.Free;
        }

        /// <summary>Null for members that do not belong to the mod itself.</summary>
        private Rule Outside(TypeDefinition type, out string assembly)
        {
            assembly = type.Module.Assembly.Name.Name;
            if (type == helper) return Rule.Ask("loader");
            if (type.Module == module || libraries.IsOfMod(type.Module.Assembly)) return Rule.Free;
            if (assembly == "EasyModLoader") return type.FullName == "EasyModLoader.OldGame" || type.FullName == "Modification" ? Rule.Free : Rule.Ask("loader");
            return null;
        }

        private Rule RuleOf(MethodReference method)
        {
            if (method.DeclaringType.IsArray) return Rule.Free;
            string key = method.FullName;
            if (rules.TryGetValue(key, out Rule known)) return known;
            MethodDefinition definition = null;
            try { definition = method.Resolve(); }
            catch (AssemblyResolutionException) { }
            Rule rule;
            if (definition == null) rule = Gone;
            else if ((rule = Outside(definition.DeclaringType, out string assembly)) == null)
            {
                bool hidden = !(definition.IsPublic || definition.IsFamily || definition.IsFamilyOrAssembly) || !IsVisible(definition.DeclaringType);
                rule = IsHarmless(definition.DeclaringType) ? Rule.Free : Policy.ForMember(assembly, Name(definition.DeclaringType), definition.Name);
                if (hidden && Policy.ForHidden(assembly, null) is Rule secret && secret.Verdict == Verdict.Ask) rule = secret;
                if (rule.Verdict == Verdict.Allow && !IsHarmless(definition.DeclaringType) && definition.DeclaringType.FullName != "System.IntPtr" && definition.DeclaringType.FullName != "System.UIntPtr"
                    && definition.Parameters.Any(p => Policy.IsAddress(p.ParameterType.FullName))) rule = Rule.Ask("native");
            }
            return rules[key] = rule;
        }

        private Rule RuleOf(FieldReference field)
        {
            string key = field.FullName;
            if (rules.TryGetValue(key, out Rule known)) return known;
            FieldDefinition definition = null;
            try { definition = field.Resolve(); }
            catch (AssemblyResolutionException) { }
            Rule rule;
            if (definition == null) rule = Gone;
            else if ((rule = Outside(definition.DeclaringType, out string assembly)) == null)
            {
                bool hidden = !(definition.IsPublic || definition.IsFamily || definition.IsFamilyOrAssembly) || !IsVisible(definition.DeclaringType);
                rule = IsHarmless(definition.DeclaringType) && !hidden ? Rule.Free : Policy.ForMember(assembly, Name(definition.DeclaringType), definition.Name);
                if (rule.Verdict != Verdict.Allow) rule = Rule.Ask(rule.Kind);
                if (hidden && Policy.ForHidden(assembly, definition.FieldType.FullName) is Rule secret && secret.Verdict == Verdict.Ask) rule = secret;
            }
            return rules[key] = rule;
        }

        /// <summary>For type arguments such as the X of AddComponent&lt;X&gt;(). A class of the mod counts like the one it is built on.</summary>
        private Rule RuleOfType(TypeReference type)
        {
            while (type is TypeSpecification special) type = special.ElementType;
            if (type.IsGenericParameter || type.IsPrimitive) return Rule.Free;
            string key = "type " + type.FullName;
            if (rules.TryGetValue(key, out Rule known)) return known;
            TypeDefinition definition = Resolve(type);
            string assembly = null;
            while (definition != null && Outside(definition, out assembly) == Rule.Free && definition.BaseType != null) definition = Resolve(definition.BaseType);
            Rule rule = definition == null ? Gone : Outside(definition, out assembly)
                ?? (!IsVisible(definition) && Policy.ForHidden(assembly, null).Verdict == Verdict.Ask ? Rule.Ask("code")
                : IsHarmless(definition) || definition.IsValueType || definition.IsAbstract ? Rule.Free : Policy.ForType(assembly, Name(definition)));
            return rules[key] = rule;
        }

        // ---- libraries made for older versions of the game ----

        private void RenameOldTypes()
        {
            foreach (TypeReference type in module.GetTypeReferences().Where(t => t.Namespace == "" && t.Name == "Modification" && t.Scope.Name == "Assembly-CSharp")) type.Name = "SpawnableModification";
        }

        /// <summary>Functions the game no longer has, see OldGame.cs.</summary>
        private MethodReference Replaced(MethodReference method)
        {
            string type = method.DeclaringType.FullName;
            bool gone = type == "CatalogBehaviour" && (method.Name == "PerformMod" || method.Name == "PerformBeforeSpawn" || method.Name == "PerformAfterSpawn")
                || type == "ContraptionSerialiser" && method.Name == "SaveThumbnail";
            if (!gone || method.HasThis) return null;
            string[] wanted = method.Parameters.Select(p => Text(p.ParameterType)).ToArray();
            MethodInfo ours = typeof(OldGame).GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m => m.Name == method.Name && m.GetParameters().Select(p => Functions.Text(p.ParameterType)).SequenceEqual(wanted));
            return ours == null ? null : module.ImportReference(ours);
        }
    }
}

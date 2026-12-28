// Makes two libraries with code no compiler would write, for tests/mods/Attack: twisted.exe <folder with Mono.Cecil.dll> <folder for the libraries>
using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class Program
{
    private static void Main(string[] arguments)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) => Assembly.LoadFrom(Path.Combine(arguments[0], new AssemblyName(e.Name).Name + ".dll"));
        Run(arguments[1]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)] // otherwise Mono.Cecil is looked for before anybody can say where it is
    private static void Run(string folder) => Twister.Make(folder);
}

internal static class Twister
{
    public static void Make(string folder)
    {
        ModuleDefinition module = New("twisted");
        TypeSystem types = module.TypeSystem;
        TypeDefinition type = Class(module, "Twisted");
        // hands out a text as if it were a list of bytes
        Add(type, "Bytes", new ArrayType(types.Byte), types.String, il => { il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ret); });
        // the same with a variable in between
        MethodDefinition text = Add(type, "Text", types.String, types.Object, il => { il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Stloc_0); il.Emit(OpCodes.Ldloc_0); il.Emit(OpCodes.Ret); });
        text.Body.Variables.Add(new VariableDefinition(types.String));
        text.Body.InitLocals = true;
        // nothing wrong with this one
        Add(type, "Fine", types.String, types.Object, il => { il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Castclass, types.String); il.Emit(OpCodes.Ret); });
        // changes a value the whole system relies on
        var separator = new FieldReference("DirectorySeparatorChar", types.Char, new TypeReference("System.IO", "Path", module, types.CoreLibrary));
        Add(type, "Constant", types.Object, types.Object, il => { il.Emit(OpCodes.Ldc_I4, (int)'x'); il.Emit(OpCodes.Stsfld, separator); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ret); });
        // reaches for the class that the check adds to the library later on
        var box = new FieldReference("box", types.Object, new TypeReference("", "<EasyModLoader>", module, module));
        Add(type, "Box", types.Object, types.Object, il => { il.Emit(OpCodes.Ldsfld, box); il.Emit(OpCodes.Ret); });
        module.Write(Path.Combine(folder, "twisted.dll"));

        // a function that takes the place of another one, but gives back something else
        module = New("twisted2");
        types = module.TypeSystem;
        type = Class(module, "Twisted2");
        var pretender = new MethodDefinition("Pretender", Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Virtual | Mono.Cecil.MethodAttributes.NewSlot, new ArrayType(types.Byte));
        pretender.Body.GetILProcessor().Emit(OpCodes.Ldnull);
        pretender.Body.GetILProcessor().Emit(OpCodes.Ret);
        pretender.Overrides.Add(new MethodReference("ToString", types.String, types.Object) { HasThis = true });
        type.Methods.Add(pretender);
        module.Write(Path.Combine(folder, "twisted2.dll"));
    }

    private static ModuleDefinition New(string name) => AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, new Version(1, 0)), name, ModuleKind.Dll).MainModule;

    private static TypeDefinition Class(ModuleDefinition module, string name)
    {
        var type = new TypeDefinition("", name, Mono.Cecil.TypeAttributes.Public, module.TypeSystem.Object);
        module.Types.Add(type);
        return type;
    }

    private static MethodDefinition Add(TypeDefinition type, string name, TypeReference gives, TypeReference takes, Action<ILProcessor> write)
    {
        var method = new MethodDefinition(name, Mono.Cecil.MethodAttributes.Public | Mono.Cecil.MethodAttributes.Static, gives);
        method.Parameters.Add(new ParameterDefinition(takes));
        write(method.Body.GetILProcessor());
        type.Methods.Add(method);
        return method;
    }
}

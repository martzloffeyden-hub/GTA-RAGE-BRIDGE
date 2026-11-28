// PatchSig: post-build step. RPH is C++/CLI, so NativeString.Value returns
// "sbyte modopt(IsSignUnspecifiedByte)*" (char*). C# cannot declare a modopt, and member binding compares it, so the
// modifier is added to the compiled RageBridge.dll with Mono.Cecil. Usage: PatchSig.exe <RageBridge.dll>
using System;
using System.IO;
using System.Linq;
using Mono.Cecil;

static class PatchSig
{
    static int Main(string[] args)
    {
        string path = args[0];
        byte[] bytes = File.ReadAllBytes(path);
        ModuleDefinition m = ModuleDefinition.ReadModule(new MemoryStream(bytes));
        TypeDefinition t = m.GetType("Rage.Native.NativeString");
        MethodDefinition get = t == null ? null : t.Methods.FirstOrDefault(x => x.Name == "get_Value");
        if (get == null) { Console.WriteLine("PatchSig: NativeString.get_Value not found"); return 1; }
        if (get.ReturnType is PointerType && ((PointerType)get.ReturnType).ElementType is OptionalModifierType) { Console.WriteLine("PatchSig: already patched"); return 0; }
        TypeReference modifier = m.Import(typeof(System.Runtime.CompilerServices.IsSignUnspecifiedByte));
        get.ReturnType = new PointerType(new OptionalModifierType(modifier, m.TypeSystem.SByte));
        var outStream = new MemoryStream();
        m.Write(outStream);
        File.WriteAllBytes(path, outStream.ToArray());
        Console.WriteLine("PatchSig: NativeString.get_Value now returns sbyte modopt(IsSignUnspecifiedByte)*");
        return 0;
    }
}

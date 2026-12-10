using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using valheimCLI;
using Xunit;

namespace valheimCLI.Tests;

/// <summary>
/// A method compiled against an old version of an assembly can reference a field or method that the
/// loaded version does not have. UnresolvableMembers.Find must report that reference, and must report
/// nothing when every reference resolves.
/// </summary>
public class UnresolvableMembersTests
{
    [Fact]
    public void ReportsFieldMissingFromTheLoadedAssembly()
    {
        MethodInfo method = LoadUserMethod("ReadsField", libraryHasMembers: false);
        Assert.NotNull(UnresolvableMembers.Find(method));
    }

    [Fact]
    public void ReportsMethodMissingFromTheLoadedAssembly()
    {
        MethodInfo method = LoadUserMethod("CallsMethod", libraryHasMembers: false);
        string? missing = UnresolvableMembers.Find(method);
        Assert.NotNull(missing);
        Assert.Contains("RemovedMethod", missing);
    }

    [Theory]
    [InlineData("ReadsField")]
    [InlineData("CallsMethod")]
    public void ReportsNothingWhenTheMembersExist(string name)
    {
        Assert.Null(UnresolvableMembers.Find(LoadUserMethod(name, libraryHasMembers: true)));
    }

    [Fact]
    public void ReadsLongMethodsWithSwitchesAndBranches()
    {
        MethodInfo method = typeof(UnresolvableMembersTests).GetMethod(nameof(SwitchAndFields), BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.Null(UnresolvableMembers.Find(method));
    }

    private static int counter;

    private static int SwitchAndFields(int value, long wide, double real)
    {
        switch (value)
        {
            case 0: counter += 1; break;
            case 1: counter += (int)wide; break;
            case 2: counter += (int)real; break;
            case 3: counter = Math.Max(counter, value); break;
            default: counter = string.Concat("a", value.ToString()).Length; break;
        }

        for (int i = 0; i < 300; i++)
        {
            counter += i % 7 == 0 ? 1 : 2;
        }

        return counter;
    }

    // Builds "Lib" with and without Library.Removed and Library.RemovedMethod, compiles "User" against
    // the full version, then loads "User" next to the chosen version.
    private static MethodInfo LoadUserMethod(string name, bool libraryHasMembers)
    {
        byte[] fullLibrary = BuildLibrary(withMembers: true);
        byte[] loadedLibrary = libraryHasMembers ? fullLibrary : BuildLibrary(withMembers: false);

        AssemblyLoadContext compileContext = new AssemblyLoadContext("compile", isCollectible: true);
        Type library = compileContext.LoadFromStream(new MemoryStream(fullLibrary)).GetType("Library")!;
        byte[] user = BuildUser(library);
        compileContext.Unload();

        LibraryContext runContext = new LibraryContext(loadedLibrary);
        Assembly userAssembly = runContext.LoadFromStream(new MemoryStream(user));
        return userAssembly.GetType("User")!.GetMethod(name)!;
    }

    private static byte[] BuildLibrary(bool withMembers)
    {
        PersistedAssemblyBuilder assembly = new PersistedAssemblyBuilder(new AssemblyName("Lib"), typeof(object).Assembly);
        TypeBuilder type = assembly.DefineDynamicModule("Lib").DefineType("Library", TypeAttributes.Public | TypeAttributes.Class);
        if (withMembers)
        {
            type.DefineField("Removed", typeof(int), FieldAttributes.Public | FieldAttributes.Static);
            MethodBuilder method = type.DefineMethod("RemovedMethod", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
            method.GetILGenerator().Emit(OpCodes.Ret);
        }

        type.CreateType();
        return Save(assembly);
    }

    private static byte[] BuildUser(Type library)
    {
        PersistedAssemblyBuilder assembly = new PersistedAssemblyBuilder(new AssemblyName("User"), typeof(object).Assembly);
        TypeBuilder type = assembly.DefineDynamicModule("User").DefineType("User", TypeAttributes.Public | TypeAttributes.Class);

        ILGenerator readsField = type.DefineMethod("ReadsField", MethodAttributes.Public | MethodAttributes.Static, typeof(int), Type.EmptyTypes).GetILGenerator();
        readsField.Emit(OpCodes.Ldc_I4, 1234);
        readsField.Emit(OpCodes.Pop);
        readsField.Emit(OpCodes.Ldsfld, library.GetField("Removed")!);
        readsField.Emit(OpCodes.Ret);

        ILGenerator callsMethod = type.DefineMethod("CallsMethod", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes).GetILGenerator();
        callsMethod.Emit(OpCodes.Call, library.GetMethod("RemovedMethod")!);
        callsMethod.Emit(OpCodes.Ret);

        type.CreateType();
        return Save(assembly);
    }

    private static byte[] Save(PersistedAssemblyBuilder assembly)
    {
        using MemoryStream stream = new MemoryStream();
        assembly.Save(stream);
        return stream.ToArray();
    }

    private sealed class LibraryContext : AssemblyLoadContext
    {
        private readonly byte[] library;

        public LibraryContext(byte[] library) : base(isCollectible: true)
        {
            this.library = library;
        }

        protected override Assembly? Load(AssemblyName name)
        {
            return name.Name == "Lib" ? LoadFromStream(new MemoryStream(library)) : null;
        }
    }
}

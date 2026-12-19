using System;
using System.IO;
using System.Linq;
using Mono.Cecil;

// 读 src，追加 InternalsVisibleTo(friend...)，写到 dst（绝不原地写）。
// 通过 DefaultAssemblyResolver + 多搜索目录解析依赖，避免 Write 时 AssemblyResolutionException。
internal static class PatchIvt
{
    static int Main(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("usage: PatchIvt <src.dll> <dst.dll> <friend> [friend...] (IVT_SEARCH_PATH=dir:dir)");
            return 2;
        }
        var src = args[0];
        var dst = args[1];
        var friends = args.Skip(2).ToArray();

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetFullPath(Path.GetDirectoryName(src)));
        var extra = Environment.GetEnvironmentVariable("IVT_SEARCH_PATH");
        if (!string.IsNullOrEmpty(extra))
            foreach (var d in extra.Split(Path.PathSeparator).Where(Directory.Exists))
                resolver.AddSearchDirectory(Path.GetFullPath(d));

        var asm = AssemblyDefinition.ReadAssembly(src,
            new ReaderParameters { AssemblyResolver = resolver, ReadWrite = false });
        var module = asm.MainModule;
        var ctorRef = module.ImportReference(
            typeof(System.Runtime.CompilerServices.InternalsVisibleToAttribute)
                .GetConstructor(new[] { typeof(string) }));

        foreach (var friend in friends)
        {
            bool exists = asm.CustomAttributes.Any(a =>
                a.AttributeType.FullName ==
                    "System.Runtime.CompilerServices.InternalsVisibleToAttribute" &&
                a.ConstructorArguments.Count == 1 &&
                string.Equals(a.ConstructorArguments[0].Value as string, friend,
                    StringComparison.Ordinal));
            if (exists) { Console.WriteLine($"SKIP  IVT({friend})"); continue; }
            var attr = new CustomAttribute(ctorRef);
            attr.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, friend));
            asm.CustomAttributes.Add(attr);
            Console.WriteLine($"ADD   IVT({friend})");
        }
        asm.Write(dst, new WriterParameters { });
        Console.WriteLine($"WROTE {dst} ({new FileInfo(dst).Length} bytes)");
        return 0;
    }
}

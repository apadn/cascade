using System.Diagnostics;
using Cascade.Core.Archives;

namespace Cascade.Tests;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var only = args.FirstOrDefault(a => !a.StartsWith('-'));

        var root = Path.Combine(Path.GetTempPath(), "cascade-tests", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);

        var watch = Stopwatch.StartNew();
        Console.WriteLine($"Cascade 测试 · 临时目录 {root}");

        try
        {
            if (Include("path")) PathGuardTests.Run();
            if (Include("format")) FormatDetectorTests.Run();
            if (Include("engine")) EngineTests.Run(root);
            if (Include("security")) SecurityTests.Run(root);
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine($"运行中断: {ex}");
            return 2;
        }
        finally
        {
            TryDelete(root);
        }

        var code = Check.Summary(watch.Elapsed);
        Console.WriteLine($"引擎: 7-Zip SDK + libarchive · 平台 {Environment.OSVersion.VersionString}");
        return code;

        bool Include(string group) => only == null || string.Equals(only, group, StringComparison.OrdinalIgnoreCase);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch
        {
            // leftover temp files are harmless
        }
    }
}

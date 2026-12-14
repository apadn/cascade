using Cascade.Core.Archives;
using Cascade.Core.Models;
using Cascade.Core.Safety;

namespace Cascade.Cli;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args.Length == 0) { Usage(); return 1; }

        try
        {
            return args[0].ToLowerInvariant() switch
            {
                "list" or "l" => List(args),
                "extract" or "x" => Extract(args),
                "test" or "t" => Test(args),
                "info" => Info(args),
                "create" or "a" => Create(args),
                "engines" => Engines(args),
                _ => Unknown(args[0]),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"错误: {ex.Message}");
            return 2;
        }
    }

    private static int Unknown(string cmd) { Console.Error.WriteLine($"未知命令: {cmd}"); return 1; }

    private static int Engines(string[] args)
    {
        var files = Positional(args);
        if (files.Count == 0) { Usage(); return 1; }
        Console.WriteLine($"文件: {files[0]}  签名: {FormatDetector.DetectBySignature(files[0])}");
        try
        {
            using var r = SevenZipReader.Open(files[0], ArgValue(args, "--password"));
            Console.WriteLine($"[7-Zip SDK] OK  格式={r.Format} 条目={r.Entries.Count} 加密={r.HasEncryptedEntries} 固实={r.IsSolid}");
        }
        catch (Exception ex) { Console.WriteLine($"[7-Zip SDK] FAIL: {ex}"); }
        try
        {
            using var r = LibArchiveReader.Open(files[0], ArgValue(args, "--password"));
            Console.WriteLine($"[libarchive] OK  条目={r.Entries.Count} 加密={r.HasEncryptedEntries}");
        }
        catch (Exception ex) { Console.WriteLine($"[libarchive] FAIL {ex.GetType().Name}: {ex.Message}"); }
        return 0;
    }

    private static void Usage()
    {
        Console.WriteLine("""
        cascade-cli 1.0 - Cascade 压缩包引擎命令行
          cascade-cli list <archive> [--password p]
          cascade-cli extract <archive> -o <dir> [--password p] [--overwrite|--skip|--rename] [--encoding gbk]
          cascade-cli test <archive> [--password p]
          cascade-cli info <archive>
          cascade-cli create <output.7z|zip|tar.gz> <file...> [--level 5] [--password p]
        """);
    }

    private static string ArgValue(string[] args, string name, string fallback = "")
    {
        int i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }

    private static bool HasFlag(string[] args, string name) =>
        Array.Exists(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    private static List<string> Positional(string[] args)
    {
        var skip = new HashSet<int>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith('-') && i + 1 < args.Length && !args[i + 1].StartsWith('-'))
            {
                skip.Add(i);
                skip.Add(i + 1);
            }
        }
        var result = new List<string>();
        for (int i = 1; i < args.Length; i++)
        {
            if (skip.Contains(i) || args[i].StartsWith('-')) continue;
            result.Add(args[i]);
        }
        return result;
    }

    private static int List(string[] args)
    {
        var files = Positional(args);
        if (files.Count == 0) { Usage(); return 1; }
        using var reader = ArchiveService.OpenReader(files[0], ArgValue(args, "--password"));
        Console.WriteLine($"格式: {FormatDetector.DisplayName(reader.Format)}   引擎: {reader.EngineName}   条目: {reader.Entries.Count}");
        Console.WriteLine($"{"大小",12}  {"压缩后",12}  {"修改时间",-19}  路径");
        foreach (var e in reader.Entries)
        {
            Console.WriteLine($"{e.Size,12}  {e.PackedSize,12}  {e.Modified?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-",-19}  {e.Path}{(e.IsDirectory ? "/" : "")}");
        }
        return 0;
    }

    private static int Info(string[] args)
    {
        var files = Positional(args);
        if (files.Count == 0) { Usage(); return 1; }
        using var reader = ArchiveService.OpenReader(files[0], ArgValue(args, "--password"));
        var info = reader.CreateInfo();
        Console.WriteLine($"文件      : {info.FilePath}");
        Console.WriteLine($"格式      : {info.FormatDisplayName} ({info.Format})");
        Console.WriteLine($"引擎      : {info.EngineName}");
        Console.WriteLine($"条目      : {info.EntryCount} (文件 {info.FileCount} / 目录 {info.DirectoryCount})");
        Console.WriteLine($"原始大小  : {info.TotalSize:N0} 字节");
        Console.WriteLine($"压缩后    : {info.TotalPackedSize:N0} 字节");
        Console.WriteLine($"物理大小  : {info.PhysicalSize:N0} 字节");
        Console.WriteLine($"固实      : {(info.IsSolid ? "是" : "否")}");
        Console.WriteLine($"加密      : {(info.HasEncryptedEntries ? "内容加密" : "否")}{(info.IsEncryptedHeader ? " / 头部加密" : "")}");
        if (!string.IsNullOrEmpty(info.Comment)) Console.WriteLine($"注释      : {info.Comment}");
        return 0;
    }

    private static int Extract(string[] args)
    {
        var files = Positional(args);
        var dest = ArgValue(args, "--output", ArgValue(args, "-o", ""));
        if (files.Count == 0) { Usage(); return 1; }
        if (string.IsNullOrEmpty(dest)) dest = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(files[0]))!, Path.GetFileNameWithoutExtension(files[0]));

        var enc = ArgValue(args, "--encoding");
        var options = new ExtractOptions
        {
            Destination = dest,
            Password = ArgValue(args, "--password"),
            Overwrite = HasFlag(args, "--skip") ? OverwriteMode.Skip : HasFlag(args, "--rename") ? OverwriteMode.Rename : OverwriteMode.Overwrite,
            Encoding = enc.ToLowerInvariant() switch
            {
                "gbk" or "gb18030" => NameEncodingMode.Gb18030,
                "big5" => NameEncodingMode.Big5,
                "sjis" => NameEncodingMode.ShiftJis,
                "utf8" => NameEncodingMode.Utf8,
                "cp437" => NameEncodingMode.Cp437,
                _ => NameEncodingMode.Auto,
            },
        };

        using var reader = ArchiveService.OpenReader(files[0], options.Password, options.Encoding);
        var progress = new Progress<OperationProgress>(p =>
        {
            Console.Write($"\r  {p.Percent,5:F1}%  {p.CurrentEntry,-50}".PadRight(80));
            if (p.CompletedBytes >= p.TotalBytes) Console.WriteLine();
        });
        var result = reader.Extract(reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(), options, progress);
        Console.WriteLine();
        Console.WriteLine($"完成: 成功 {result.Succeeded}, 跳过 {result.Skipped}, 失败 {result.Failed}, 危险 {result.Dangerous}, 写入 {result.BytesWritten:N0} 字节, 用时 {result.Elapsed.TotalSeconds:F1}s");
        foreach (var err in result.Errors.Take(20)) Console.WriteLine("  ! " + err);
        return result.Failed > 0 ? 3 : 0;
    }

    private static int Test(string[] args)
    {
        var files = Positional(args);
        if (files.Count == 0) { Usage(); return 1; }
        using var reader = ArchiveService.OpenReader(files[0], ArgValue(args, "--password"));
        var result = reader.Test(reader.Entries.Select(e => e.Index).ToList());
        Console.WriteLine($"测试完成: 通过 {result.Succeeded}, 失败 {result.Failed}, 用时 {result.Elapsed.TotalSeconds:F1}s");
        foreach (var err in result.Errors.Take(20)) Console.WriteLine("  ! " + err);
        return result.Failed > 0 ? 3 : 0;
    }

    private static int Create(string[] args)
    {
        var files = Positional(args);
        if (files.Count < 2) { Usage(); return 1; }
        var output = files[0];
        var sources = files.Skip(1).ToList();
        var options = new CreateOptions
        {
            Format = FormatDetector.GuessByExtension(output),
            Level = int.TryParse(ArgValue(args, "--level", "5"), out var lv) ? lv : 5,
            Password = ArgValue(args, "--password"),
            EncryptFileNames = !HasFlag(args, "--names-plain"),
        };
        ArchiveService.CreateArchive(output, sources, options,
            new Progress<OperationProgress>(p => Console.Write($"\r  {p.Percent,5:F1}%   ")));
        Console.WriteLine($"\n已创建: {output}");
        return 0;
    }
}

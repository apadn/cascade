using System.Text;
using Cascade.Core.Archives;
using Cascade.Core.Models;

namespace Cascade.Tests;

internal static class SecurityTests
{
    public static void Run(string root)
    {
        Check.Section("安全防护 / 恶意压缩包");

        SlugTraversal(root, "aa/b.txt", "../b.txt");
        SlugTraversal(root, "aaaaaa/b.txt", "aa/b.txt:ads");
        AbsolutePathEntry(root);
        BombZip(root);
        BombSevenZip(root);
    }

    /// <summary>Rewrites an entry name in place inside a ZIP so the payload keeps a valid container.</summary>
    private static void SlugTraversal(string root, string storedName, string maliciousName)
    {
        if (storedName.Length != maliciousName.Length)
            throw new InvalidOperationException("测试样本名称长度必须一致");

        Check.That($"阻止路径穿越：{maliciousName}", () =>
        {
            var archive = BuildPatchedZip(root, storedName, maliciousName, out var destinationParent);
            var destination = Path.Combine(destinationParent, "out");

            using var reader = ArchiveService.OpenReader(archive);
            var result = reader.Extract(
                reader.Entries.Select(e => e.Index).ToList(),
                new ExtractOptions
                {
                    Destination = destination,
                    Overwrite = OverwriteMode.Overwrite,
                    PathPolicy = PathTraversalPolicy.Sanitize,
                });

            var escaped = Path.Combine(destinationParent, "b.txt");
            Check.True(!File.Exists(escaped), "文件逃逸到了目标目录之外");
            Check.True(result.Dangerous > 0 || result.Succeeded > 0, "未产生任何结果记录");
            Check.True(result.Failed == 0, "不应有失败条目");
        });
    }

    private static void AbsolutePathEntry(string root)
    {
        Check.That("阻止绝对路径写入", () =>
        {
            var archive = BuildPatchedZip(root, "aa/b.txt", "/a/b.txt", out var destinationParent);
            var destination = Path.Combine(destinationParent, "out-abs");

            using var reader = ArchiveService.OpenReader(archive);
            reader.Extract(
                reader.Entries.Select(e => e.Index).ToList(),
                new ExtractOptions { Destination = destination, Overwrite = OverwriteMode.Overwrite });

            Check.True(!File.Exists("/a/b.txt"), "写入了根路径");
            Check.True(Directory.Exists(destination), "目标目录未创建");
            var escaped = Directory.EnumerateFiles(destinationParent, "b.txt", SearchOption.TopDirectoryOnly).Any();
            Check.True(!escaped, "文件逃逸到上级目录");
        });
    }

    private static void BombZip(string root)
    {
        Check.That("ZIP 压缩炸弹被中止", () =>
        {
            var dir = Path.Combine(root, "bomb-src");
            Directory.CreateDirectory(dir);
            var payload = Path.Combine(dir, "zeros.bin");
            using (var stream = File.Create(payload)) stream.SetLength(40L * 1024 * 1024);

            var archive = Path.Combine(root, "bomb.zip");
            ArchiveService.CreateArchive(archive, new[] { payload }, new CreateOptions { Format = ArchiveFormat.Zip, Level = 9 });

            var destination = Path.Combine(root, "out-bomb-zip");
            using var reader = ArchiveService.OpenReader(archive);
            var result = reader.Extract(
                reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
                new ExtractOptions { Destination = destination, Overwrite = OverwriteMode.Overwrite, MaxCompressionRatio = 5 });

            Check.True(result.Cancelled, "未中止解压");
            Check.True(result.Errors.Any(e => e.Contains("压缩比", StringComparison.Ordinal)), "缺少压缩比告警");
        });
    }

    private static void BombSevenZip(string root)
    {
        Check.That("7z 压缩炸弹在写入前被拒绝", () =>
        {
            var dir = Path.Combine(root, "bomb7-src");
            Directory.CreateDirectory(dir);
            var payload = Path.Combine(dir, "zeros.bin");
            using (var stream = File.Create(payload)) stream.SetLength(40L * 1024 * 1024);

            var archive = Path.Combine(root, "bomb.7z");
            ArchiveService.CreateArchive(archive, new[] { payload }, new CreateOptions { Format = ArchiveFormat.SevenZip, Level = 9 });

            var destination = Path.Combine(root, "out-bomb-7z");
            using var reader = ArchiveService.OpenReader(archive);
            var result = reader.Extract(
                reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
                new ExtractOptions { Destination = destination, Overwrite = OverwriteMode.Overwrite, MaxCompressionRatio = 5 });

            Check.True(result.Cancelled, "未中止解压");
            Check.Equal(0, result.Succeeded, "不应写出任何条目");
        });

        Check.That("阈值为 0 时不做限制", () =>
        {
            var archive = Path.Combine(root, "bomb.7z");
            var destination = Path.Combine(root, "out-bomb-off");
            using var reader = ArchiveService.OpenReader(archive);
            var result = reader.Extract(
                reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
                new ExtractOptions { Destination = destination, Overwrite = OverwriteMode.Overwrite, MaxCompressionRatio = 0 });

            Check.True(!result.Cancelled, "不应中止");
            Check.Equal(1, result.Succeeded, "成功条目");
        });
    }

    /// <summary>Builds a real ZIP then overwrites the stored entry name with a hostile one.</summary>
    private static string BuildPatchedZip(string root, string storedName, string maliciousName, out string parent)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var work = Path.Combine(root, "slip-" + tag);
        Directory.CreateDirectory(work);

        // The folder becomes the entry prefix, so the stored name matches what gets patched.
        var separator = storedName.LastIndexOf('/');
        var folder = Path.Combine(work, storedName[..separator]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, storedName[(separator + 1)..]), "payload", new UTF8Encoding(false));

        var archive = Path.Combine(work, "payload.zip");
        ArchiveService.CreateArchive(archive, new[] { folder }, new CreateOptions { Format = ArchiveFormat.Zip });

        var bytes = File.ReadAllBytes(archive);
        var from = Encoding.UTF8.GetBytes(storedName);
        var to = Encoding.UTF8.GetBytes(maliciousName);
        int patched = 0;
        for (int i = 0; i <= bytes.Length - from.Length; i++)
        {
            var match = true;
            for (int j = 0; j < from.Length; j++)
            {
                if (bytes[i + j] != from[j]) { match = false; break; }
            }
            if (!match) continue;

            for (int j = 0; j < to.Length; j++) bytes[i + j] = to[j];
            patched++;
            i += from.Length - 1;
        }

        if (patched == 0) throw new InvalidOperationException("未能改写压缩包条目名");
        File.WriteAllBytes(archive, bytes);

        parent = work;
        return archive;
    }
}

using System.Security.Cryptography;
using System.Text;
using Cascade.Core.Archives;
using Cascade.Core.Models;

namespace Cascade.Tests;

internal static class EngineTests
{
    private const string Password = "Cascade-2024";

    public static void Run(string root)
    {
        Check.Section("引擎回环 / 7-Zip SDK + libarchive");

        var source = Path.Combine(root, "source");
        BuildSourceTree(source);

        RoundTrip(root, "archive.7z", ArchiveFormat.SevenZip);
        RoundTrip(root, "archive.zip", ArchiveFormat.Zip);
        RoundTrip(root, "archive.tar", ArchiveFormat.Tar);
        RoundTrip(root, "archive.tar.gz", ArchiveFormat.GZip);
        RoundTrip(root, "archive.tar.xz", ArchiveFormat.Xz);
        RoundTrip(root, "archive.tar.zst", ArchiveFormat.Zstd);

        EncryptedSevenZip(root, source);
        EncryptedZip(root, source);
        VolumeSet(root, source);
        Integrity(root, source);
        OverwritePolicies(root, source);
        UnicodeNames(root);
        LargeFile(root);
        Preview(root, source);
        Errors(root);
    }

    private static void RoundTrip(string root, string name, ArchiveFormat format)
    {
        Check.That($"{name} 创建 / 列出 / 解压", () =>
        {
            var archive = Path.Combine(root, name);
            ArchiveService.CreateArchive(archive, new[] { Path.Combine(root, "source") }, new CreateOptions
            {
                Format = format,
                Level = 5,
            });

            Check.True(File.Exists(archive), "压缩包未生成");

            var destination = Path.Combine(root, "out-" + name.Replace('.', '_'));
            using (var reader = ArchiveService.OpenReader(archive))
            {
                Check.True(reader.Entries.Count(e => !e.IsDirectory) >= 3, $"条目数不足：{reader.Entries.Count}");
                var result = reader.Extract(
                    reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
                    new ExtractOptions { Destination = destination, Overwrite = OverwriteMode.Overwrite });

                Check.Equal(0, result.Failed, "失败条目");
                Check.True(!result.Cancelled, "不应被取消");
            }

            AssertSameContent(Path.Combine(root, "source"), Path.Combine(destination, "source"));
        });
    }

    private static void EncryptedSevenZip(string root, string source)
    {
        Check.That("7z 加密（含文件名）往返", () =>
        {
            var archive = Path.Combine(root, "secret.7z");
            ArchiveService.CreateArchive(archive, new[] { source }, new CreateOptions
            {
                Format = ArchiveFormat.SevenZip,
                Level = 5,
                Password = Password,
                EncryptFileNames = true,
            });

            using (var reader = ArchiveService.OpenReader(archive, Password))
            {
                Check.True(reader.HasEncryptedEntries, "应标记为内容加密");
                Check.True(reader.HeaderIsEncrypted, "文件名应被加密");
                var destination = Path.Combine(root, "out-secret");
                var result = reader.Extract(
                    reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
                    new ExtractOptions { Destination = destination, Password = Password, Overwrite = OverwriteMode.Overwrite });
                Check.Equal(0, result.Failed, "失败条目");
            }

            AssertSameContent(source, Path.Combine(root, "out-secret", "source"));
        });

        Check.That("7z 错误密码被拒绝", () =>
        {
            var archive = Path.Combine(root, "secret.7z");
            Check.True(!CanRead(archive, "wrong-password"), "错误密码不应成功读出内容");
        });
    }

    private static void EncryptedZip(string root, string source)
    {
        Check.That("ZIP AES-256 往返", () =>
        {
            var archive = Path.Combine(root, "secret.zip");
            ArchiveService.CreateArchive(archive, new[] { source }, new CreateOptions
            {
                Format = ArchiveFormat.Zip,
                Level = 5,
                Password = Password,
            });

            var destination = Path.Combine(root, "out-secret-zip");
            using (var reader = ArchiveService.OpenReader(archive, Password))
            {
                var result = reader.Extract(
                    reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
                    new ExtractOptions { Destination = destination, Password = Password, Overwrite = OverwriteMode.Overwrite });
                Check.Equal(0, result.Failed, "失败条目");
            }

            AssertSameContent(source, Path.Combine(destination, "source"));
        });

        Check.That("ZIP 错误密码被拒绝", () =>
        {
            Check.True(!CanRead(Path.Combine(root, "secret.zip"), "nope"), "错误密码不应成功读出内容");
        });
    }

    private static void VolumeSet(string root, string source)
    {
        Check.That("分卷压缩包读取", () =>
        {
            var archive = Path.Combine(root, "archive.7z");
            var bytes = File.ReadAllBytes(archive);
            var volumeSize = Math.Max(64 * 1024, bytes.Length / 3);
            var index = 1;
            for (int offset = 0; offset < bytes.Length; offset += volumeSize, index++)
            {
                var chunk = bytes.Skip(offset).Take(volumeSize).ToArray();
                File.WriteAllBytes(Path.Combine(root, $"volume.7z.{index:000}"), chunk);
            }
            Check.True(index > 2, "应生成多个分卷");

            using var reader = ArchiveService.OpenReader(Path.Combine(root, "volume.7z.001"));
            Check.True(reader.FilePath.EndsWith(".001", StringComparison.OrdinalIgnoreCase), "应从第一个分卷读取");
            var destination = Path.Combine(root, "out-volume");
            var result = reader.Extract(
                reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
                new ExtractOptions { Destination = destination, Overwrite = OverwriteMode.Overwrite });
            Check.Equal(0, result.Failed, "失败条目");
            AssertSameContent(source, Path.Combine(destination, "source"));
        });
    }

    private static void Integrity(string root, string source)
    {
        Check.That("完整压缩包通过校验", () =>
        {
            using var reader = ArchiveService.OpenReader(Path.Combine(root, "archive.zip"));
            var result = reader.Test(reader.Entries.Select(e => e.Index).ToList());
            Check.Equal(0, result.Failed, "失败条目");
        });

        Check.That("损坏数据被检出", () =>
        {
            var broken = Path.Combine(root, "broken.zip");
            File.Copy(Path.Combine(root, "archive.zip"), broken, overwrite: true);
            var bytes = File.ReadAllBytes(broken);
            for (int i = 200; i < Math.Min(bytes.Length, 400); i++) bytes[i] ^= 0xFF;
            File.WriteAllBytes(broken, bytes);

            bool detected;
            try
            {
                using var reader = ArchiveService.OpenReader(broken);
                var result = reader.Test(reader.Entries.Select(e => e.Index).ToList());
                detected = result.Failed > 0 || result.Errors.Count > 0;
            }
            catch (Exception)
            {
                detected = true;
            }

            Check.True(detected, "损坏数据未被检出");
        });
    }

    private static void OverwritePolicies(string root, string source)
    {
        var archive = Path.Combine(root, "archive.zip");
        var destination = Path.Combine(root, "out-overwrite");

        Check.That("覆盖策略 Skip 保留原文件", () =>
        {
            ExtractTo(archive, destination, OverwriteMode.Overwrite);
            var target = Path.Combine(destination, "source", "readme.txt");
            File.WriteAllText(target, "本地修改");

            var result = ExtractTo(archive, destination, OverwriteMode.Skip);
            Check.True(result.Skipped > 0, "应跳过已存在文件");
            Check.Equal("本地修改", File.ReadAllText(target), "内容");
        });

        Check.That("覆盖策略 Rename 生成副本", () =>
        {
            var result = ExtractTo(archive, destination, OverwriteMode.Rename);
            Check.True(result.Succeeded > 0, "应写入新文件");
            Check.True(File.Exists(Path.Combine(destination, "source", "readme (1).txt")), "未生成副本文件");
        });

        Check.That("覆盖策略 Overwrite 替换内容", () =>
        {
            ExtractTo(archive, destination, OverwriteMode.Overwrite);
            Check.Equal("hello cascade", File.ReadAllText(Path.Combine(destination, "source", "readme.txt")).Trim(), "内容");
        });
    }

    private static void UnicodeNames(string root)
    {
        Check.That("中文文件名往返", () =>
        {
            var dir = Path.Combine(root, "unicode");
            Directory.CreateDirectory(Path.Combine(dir, "文档"));
            File.WriteAllText(Path.Combine(dir, "文档", "说明 中文.txt"), "中文内容", new UTF8Encoding(false));

            var archive = Path.Combine(root, "unicode.7z");
            ArchiveService.CreateArchive(archive, new[] { dir }, new CreateOptions { Format = ArchiveFormat.SevenZip, Level = 3 });

            using (var reader = ArchiveService.OpenReader(archive))
            {
                Check.True(reader.Entries.Any(e => e.Path.Contains("说明 中文.txt", StringComparison.Ordinal)),
                    "条目名未保留中文：" + string.Join(", ", reader.Entries.Select(e => e.Path)));
                var destination = Path.Combine(root, "out-unicode");
                var result = reader.Extract(
                    reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
                    new ExtractOptions { Destination = destination, Overwrite = OverwriteMode.Overwrite });
                Check.Equal(0, result.Failed, "失败条目");
            }

            Check.True(File.Exists(Path.Combine(root, "out-unicode", "unicode", "文档", "说明 中文.txt")), "中文路径未落地");
        });
    }

    private static void LargeFile(string root)
    {
        Check.That("24 MB 大体量文件流式往返", () =>
        {
            var dir = Path.Combine(root, "large");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "blob.bin");
            var payload = new byte[24 * 1024 * 1024];
            Random.Shared.NextBytes(payload);
            File.WriteAllBytes(path, payload);

            var archive = Path.Combine(root, "large.tar.zst");
            ArchiveService.CreateArchive(archive, new[] { dir }, new CreateOptions { Format = ArchiveFormat.Zstd, Level = 3 });

            var destination = Path.Combine(root, "out-large");
            using (var reader = ArchiveService.OpenReader(archive))
            {
                var result = reader.Extract(
                    reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
                    new ExtractOptions { Destination = destination, Overwrite = OverwriteMode.Overwrite });
                Check.Equal(0, result.Failed, "失败条目");
            }

            var extracted = Path.Combine(destination, "large", "blob.bin");
            Check.True(File.Exists(extracted), "文件未解压");
            Check.Equal(Convert.ToHexString(SHA256.HashData(payload)),
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(extracted))), "SHA256");
        });
    }

    private static void Preview(string root, string source)
    {
        Check.That("条目内存预览", () =>
        {
            using var reader = ArchiveService.OpenReader(Path.Combine(root, "archive.zip"));
            var entry = reader.Entries.First(e => e.Path.EndsWith("readme.txt", StringComparison.Ordinal));
            var bytes = reader.ReadEntry(entry.Index, 1 << 20);
            Check.NotNull(bytes, "预览数据");
            Check.True(Encoding.UTF8.GetString(bytes!).Contains("hello cascade", StringComparison.Ordinal), "预览内容不符");
        });
    }

    private static void Errors(string root)
    {
        Check.That("压缩级别影响体积", () =>
        {
            var dir = Path.Combine(root, "level");
            Directory.CreateDirectory(dir);
            var text = Path.Combine(dir, "repeat.txt");
            var builder = new System.Text.StringBuilder(12 * 1024 * 1024);
            for (int i = 0; i < 120_000; i++) builder.Append("line ").Append(i % 97).Append(' ').Append("the quick brown fox jumps lazily over ");
            File.WriteAllText(text, builder.ToString());

            var low = Path.Combine(root, "level-1.7z");
            var high = Path.Combine(root, "level-9.7z");
            ArchiveService.CreateArchive(low, new[] { text }, new CreateOptions { Format = ArchiveFormat.SevenZip, Level = 1 });
            ArchiveService.CreateArchive(high, new[] { text }, new CreateOptions { Format = ArchiveFormat.SevenZip, Level = 9 });

            var lowSize = new FileInfo(low).Length;
            var highSize = new FileInfo(high).Length;
            Check.True(highSize < lowSize, $"级别 9 ({highSize}) 应小于级别 1 ({lowSize})");
        });

        Check.That("不存在的文件抛出 ArchiveException", () =>
            Check.Throws<ArchiveException>(() => ArchiveService.OpenReader(Path.Combine(root, "missing.7z")), "打开缺失文件"));

        Check.That("空来源给出明确错误", () =>
        {
            var empty = Path.Combine(root, "empty");
            Directory.CreateDirectory(empty);
            Check.Throws<ArchiveException>(
                () => ArchiveService.CreateArchive(Path.Combine(root, "empty.zip"), new[] { empty },
                    new CreateOptions { Format = ArchiveFormat.Zip }),
                "空目录不应静默产出空包");
        });
    }

    private static void BuildSourceTree(string source)
    {
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        File.WriteAllText(Path.Combine(source, "readme.txt"), "hello cascade", new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(source, "sub", "notes.md"), "# notes\nbody", new UTF8Encoding(false));

        var random = new byte[256 * 1024];
        Random.Shared.NextBytes(random);
        File.WriteAllBytes(Path.Combine(source, "sub", "data.bin"), random);
    }

    private static ExtractResult ExtractTo(string archive, string destination, OverwriteMode mode)
    {
        using var reader = ArchiveService.OpenReader(archive);
        return reader.Extract(
            reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
            new ExtractOptions { Destination = destination, Overwrite = mode });
    }

    private static bool CanRead(string archive, string password)
    {
        try
        {
            using var reader = ArchiveService.OpenReader(archive, password);
            var destination = Path.Combine(Path.GetTempPath(), "cascade-wrongpw-" + Guid.NewGuid().ToString("N")[..6]);
            try
            {
                var result = reader.Extract(
                    reader.Entries.Where(e => !e.IsDirectory).Select(e => e.Index).ToList(),
                    new ExtractOptions { Destination = destination, Password = password, Overwrite = OverwriteMode.Overwrite });

                var wrote = Directory.Exists(destination)
                    && Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories).Any(f => new FileInfo(f).Length > 0);
                return result.Failed == 0 && !result.PasswordRequired && wrote;
            }
            finally
            {
                if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void AssertSameContent(string expectedRoot, string actualRoot)
    {
        foreach (var file in Directory.EnumerateFiles(expectedRoot, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(expectedRoot, file);
            var actual = Path.Combine(actualRoot, relative);
            Check.True(File.Exists(actual), $"缺少文件 {relative}");
            Check.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))),
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(actual))), $"{relative} 内容");
        }
    }
}

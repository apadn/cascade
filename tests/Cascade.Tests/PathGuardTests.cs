using Cascade.Core.Safety;

namespace Cascade.Tests;

internal static class PathGuardTests
{
    public static void Run()
    {
        Check.Section("路径防护 / PathGuard");

        Check.That("拒绝父目录穿越", () =>
        {
            var safe = PathGuard.SanitizeRelative("../../windows/system32/evil.dll", out bool dangerous);
            Check.True(dangerous, "应标记为危险");
            Check.Equal(@"windows\system32\evil.dll", safe, "清洗结果");
        });

        Check.That("剥离盘符", () =>
        {
            var safe = PathGuard.SanitizeRelative(@"C:\Windows\notepad.exe", out bool dangerous);
            Check.True(dangerous, "应标记为危险");
            Check.Equal(@"Windows\notepad.exe", safe, "清洗结果");
        });

        Check.That("剥离 UNC 前缀", () =>
        {
            var safe = PathGuard.SanitizeRelative(@"\\server\share\file.txt", out bool dangerous);
            Check.True(dangerous, "应标记为危险");
            Check.Equal(@"server\share\file.txt", safe, "清洗结果");
        });

        Check.That("中和 NTFS 数据流", () =>
        {
            var safe = PathGuard.SanitizeRelative("report.txt:hidden", out _);
            Check.Equal("report.txt_hidden", safe, "数据流应被替换");
        });

        Check.That("转义保留设备名", () =>
        {
            Check.Equal("_CON.txt", PathGuard.SanitizeRelative("CON.txt", out _), "CON");
            Check.Equal("_nul.log", PathGuard.SanitizeRelative("nul.log", out _), "nul");
        });

        Check.That("去掉结尾空格与点", () =>
        {
            Check.Equal("notes", PathGuard.SanitizeRelative("notes.  ", out _), "结尾清理");
        });

        Check.That("压缩冗余分隔符与当前目录", () =>
        {
            Check.Equal(@"a\b\c.txt", PathGuard.SanitizeRelative("a/./b//c.txt", out bool dangerous), "规范路径");
            Check.True(!dangerous, "普通路径不应标记危险");
        });

        Check.That("Combine 拒绝逃逸目标目录", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "cascade-guard");
            var target = PathGuard.Combine(root, @"..\..\escape.txt", out bool dangerous);
            Check.True(dangerous, "应标记为危险");
            Check.True(target is null, "不应返回路径");
        });

        Check.That("Combine 正常拼接", () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "cascade-guard");
            var target = PathGuard.Combine(root, @"sub\file.txt", out bool dangerous);
            Check.True(!dangerous, "不应标记危险");
            Check.True(target!.EndsWith(@"sub\file.txt", StringComparison.Ordinal), "路径拼接");
        });

        Check.That("IsDangerous 判定", () =>
        {
            Check.True(PathGuard.IsDangerous("../x", out _), "父目录");
            Check.True(PathGuard.IsDangerous(@"\\host\share", out _), "UNC");
            Check.True(PathGuard.IsDangerous(@"D:\x", out _), "盘符");
            Check.True(PathGuard.IsDangerous(@"\rooted", out _), "根路径");
            Check.True(!PathGuard.IsDangerous(@"docs/readme.txt", out _), "普通相对路径");
        });

        Check.That("MakeUnique 生成不冲突名称", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "cascade-unique-" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "a.txt");
                File.WriteAllText(file, "1");
                var unique = PathGuard.MakeUnique(file);
                Check.Equal("a (1).txt", Path.GetFileName(unique), "首个候选名");
                File.WriteAllText(unique, "2");
                Check.Equal("a (2).txt", Path.GetFileName(PathGuard.MakeUnique(file)), "第二个候选名");
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });

        Check.That("炸弹阈值判定", () =>
        {
            Check.True(!BombGuard.Exceeded(10_000_000, 10_000, 400), "低于下限不触发");
            Check.True(BombGuard.Exceeded(64L * 1024 * 1024, 1024, 400), "高压缩比触发");
            Check.True(!BombGuard.Exceeded(64L * 1024 * 1024, 1024, 0), "阈值为 0 表示不限制");
            Check.True(!BombGuard.Exceeded(64L * 1024 * 1024, 64L * 1024 * 1024, 400), "正常压缩比不触发");
        });
    }
}

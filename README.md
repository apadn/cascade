# Cascade

Windows 10/11 桌面压缩包管理器。C# + WinUI 3 前端，7-Zip SDK 与 libarchive 双引擎，
自包含发布，无需预装 .NET 或 Visual Studio。

## 功能

- 格式：ZIP、7z、RAR/RAR5、TAR、GZ、BZ2、XZ、Zstandard、CAB、ISO、ARJ、LZH，以及 `.001` 分卷
- 创建：7z、ZIP（含 AES-256）、TAR、TAR.GZ、TAR.BZ2、TAR.XZ、TAR.ZST，可设压缩级别与密码，7z 可加密文件名
- 打开与安全：路径穿越清洗、NTFS 数据流中和、保留设备名转义、符号链接默认禁止、压缩比炸弹拦截、压缩包大小上限
- 解压：覆盖策略（覆盖 / 跳过 / 重命名 / 逐个询问）、时间戳与属性恢复、解到同名子文件夹、按条目选择解压、取消与进度
- 预览：文本、图片、十六进制三种方式在内存中查看条目，不解压到磁盘
- 集成：资源管理器右键菜单（打开 / 解压到此处 / 创建压缩包 / 在此创建）、文件关联、拖放、系统通知
- 界面：Mica 材质、浅色/深色主题跟随系统、自绘标题栏、统一设计系统与按压微动画

## 安装

运行 `dist/CascadeSetup-1.0.0.exe`。安装到 `%LOCALAPPDATA%\Programs\Cascade`，写入
当前用户的卸载项、开始菜单与桌面快捷方式，并注册右键菜单与文件关联。全程不需要管理员权限。

卸载：设置 → 应用 → 已安装的应用 → Cascade → 卸载，或执行
`"%LOCALAPPDATA%\Programs\Cascade\Cascade.exe" --uninstall`。

## 命令行

```
Cascade.exe [压缩包路径]            打开压缩包
Cascade.exe --extract "%1"          解压到此处（右键菜单使用）
Cascade.exe --compress "%1"         用所选文件/文件夹创建压缩包
Cascade.exe --compress-here "%V"    在当前目录创建压缩包
Cascade.exe --install [--quiet] [--no-desktop-shortcut]
Cascade.exe --uninstall [--quiet]
Cascade.exe --screenshot <目录> [压缩包]   巡览各页面并截图（自检用）
```

## 构建

需要 .NET 8 SDK 与 Windows 10 SDK（`dotnet build` 会自动还原 `Microsoft.WindowsAppSDK`）。
本仓库不解包任何原生依赖：`native/7z.dll` 与 `native/archive.dll` 已随仓库提供。

```
dotnet build Cascade.sln -c Debug                 # 编译全部工程
dotnet build tests/Cascade.Tests -c Debug         # 测试运行器
dotnet run --project tests/Cascade.Tests -c Debug # 运行测试（退出码 0 表示全部通过）

dotnet publish src/Cascade.App -c Release -r win-x64 --self-contained true -o dist/Cascade
dotnet publish tools/Cascade.Setup -c Release -o dist/setup
powershell -ExecutionPolicy Bypass -File build/package-setup.ps1 -Version 1.0.0
```

最后一条命令产出 `dist/CascadeSetup-<版本>.exe`（约 22 MB）：`dist/setup/CascadeSetup.exe`
后面追加 tar.xz 载荷与 16 字节尾部标记（`CSCDPAY2` + 载荷长度）。引导程序用系统自带
`tar.exe` 解包到临时目录后调用 `Cascade.exe --install`，由主程序完成复制、快捷方式与注册表写入。

安装后占用约 82 MB：其中 Windows App SDK 的 XAML 运行时约 40 MB，.NET 8 运行时约 20 MB，
两个解压引擎 4.8 MB，程序自身不到 1 MB。云原生运行时是 WinUI 3 的固有成本，这部分无法通过
裁剪消除。

运行环境：Windows 10 1809 及以上 / Windows 11，x64。程序以 `asInvoker` 运行，不请求提权。

## 目录

```
src/Cascade.Core        引擎与模型：7-Zip COM 互操作、libarchive P/Invoke、安全防护、格式识别
src/Cascade.App         WinUI 3 界面：页面、设计系统、设置、通知、外壳集成、安装器
tools/Cascade.Cli       命令行验证工具（list / extract / test / info / create / engines）
tools/Cascade.Setup     安装引导程序
tests/Cascade.Tests     零依赖测试运行器（47 项：路径防护、格式识别、引擎回环、安全用例）
native                  7z.dll、archive.dll
build                   打包脚本
docs                    架构说明、更新清单示例
```

## 测试

```
dotnet run --project tests/Cascade.Tests -c Debug            # 全部
dotnet run --project tests/Cascade.Tests -c Debug -- security  # 只跑安全用例
```

覆盖：路径清洗与 `Combine` 逃逸检测、7 种格式创建/列出/解压回环（SHA-256 比对）、
加密 7z 与 AES ZIP（正确与错误密码）、分卷读取、完整性校验与损坏检出、覆盖策略、
中文文件名、24 MB 流式往返、条目预览、Zip Slip 与绝对路径样本、压缩炸弹中止。

## 许可

Cascade 自身代码采用 MIT 许可，详见 `LICENSE`。

程序内嵌或随包分发的第三方组件按各自原始许可使用：7-Zip（LGPL + unRAR 限制）、
libarchive（BSD-2）、Windows App SDK 与 .NET 运行时（MIT）。详见 `THIRD-PARTY-NOTICES.md`。

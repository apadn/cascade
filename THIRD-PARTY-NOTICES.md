# Cascade 第三方组件与许可

Cascade 自身代码由 Cascade Labs 发布。程序内嵌或随包分发以下第三方组件，均按其原始许可使用。

## 7-Zip（7z.dll）

- 版权：Copyright (C) 1999-2024 Igor Pavlov
- 许可：GNU LGPL v2.1 及部分组件适用的 unRAR 限制条款
- 用途：7z / RAR / CAB / ISO 等格式的读写与加密支持
- 说明：`7z.dll` 以内嵌动态库方式被进程内调用，未修改其二进制内容。
- 许可全文：https://www.7-zip.org/licenses.txt
- unRAR 限制条款摘要：不得使用 unRAR 源码开发 RAR 压缩程序；不得使用其开发 RAR 解压程序并将其用于商业用途以外的逆向工程用途。Cascade 仅使用其读取 RAR。
- 获取源码：https://www.7-zip.org/download.html

## libarchive（archive.dll）

- 版权：Copyright (C) 2003-2024 Tim Kientzle 及贡献者
- 许可：BSD 2-Clause
- 用途：ZIP、TAR 及 GZip / BZip2 / XZ / Zstandard 系列格式的流式读写
- 分发来源：LibArchive.Net 0.3.2（NuGet）中的 `runtimes/win-x64/native/archive.dll`
- 许可全文：https://github.com/libarchive/libarchive/blob/master/COPYING

## Windows App SDK / WinUI 3

- 版权：Microsoft Corporation
- 许可：MIT
- 用途：应用 UI 框架、Mica / Acrylic 材质、窗口与通知 API
- 许可全文：https://github.com/microsoft/WindowsAppSDK/blob/main/LICENSE

## .NET 运行时（自包含发布时）

- 版权：.NET Foundation 及贡献者
- 许可：MIT
- 用途：自包含发布模式随包携带的运行时，使目标机器无需预装 .NET
- 许可全文：https://github.com/dotnet/runtime/blob/main/LICENSE.TXT

## 7-Zip SFX 模块（仅安装包）

- 安装包 `CascadeSetup.exe` 由 7-Zip SFX 模块（`7z.sfx`）生成，用于自解压并调用安装程序。
- 版权与许可同 7-Zip（LGPL）。

---

完整许可文本随程序安装在应用目录下；也可在“关于 Cascade”页面查看摘要。

# 架构

## 分层

```
Cascade.App   WinUI 3 界面、页面、设置、外壳集成、安装器
      │
Cascade.Core  ArchiveService（格式路由与回退）
              ├─ SevenZipReader / SevenZipWriter   进程内 7z.dll（手写 COM vtable）
              ├─ LibArchiveReader / LibArchiveWriter   archive.dll P/Invoke
              ├─ PathGuard / BombGuard             安全防护
              └─ FormatDetector                    签名与扩展名识别
```

`Cascade.Core` 不引用 WinUI，可被命令行工具与测试直接驱动。

## 引擎选择

| 格式 | 读取 | 写入 |
| --- | --- | --- |
| 7z | 7-Zip SDK | 7-Zip SDK |
| ZIP | libarchive | libarchive（AES-256 由 libarchive 提供） |
| RAR / RAR5 / CAB / ISO / ARJ / LZH / NSIS / DMG / 分卷 | 7-Zip SDK | — |
| TAR 与 GZ / BZ2 / XZ / ZST | libarchive | libarchive |

`ArchiveService.OpenReader` 先按签名判格式，扩展名兜底；`.001` 且存在下一分卷时强制按分卷处理
（首个分片的字节里带着容器签名，会让普通判断走错引擎）。7-Zip 优先的格式在打开失败时回退到
libarchive，反之亦然。

## 7-Zip 互操作

`7z.dll` 只导出 `CreateObject`。`Interop/ComHost.cs` 手写负偏移不安全的 COM 对象：内存布局为
`[0]=vtable, [8]=GCHandle, [16]=refcount`，函数指针用 `[UnmanagedCallersOnly]` 静态方法填充，
调用侧用 `delegate* unmanaged<...>` 直呼槽位，避免 `dynamic` 与 `IDispatch`。

密码通过两个独立对象提供：`ICryptoGetTextPassword` 与 `ICryptoGetTextPassword2` 的方法都在
vtable 槽 3，但签名不同（后者多一个 `BOOL* passwordIsDefined`）。用同一个对象同时实现两个
接口会让 7-Zip 把 "已定义" 标志与密码指针错位，写出用空密码加密的数据。`PasswordPair`
按请求的 IID 返回对应对象。

打开阶段若 7-Zip 索取密码，说明头部已加密，该信号即 `HeaderIsEncrypted`。
归档属性读取使用 `kpidSolid=13`、`kpidPhySize=44`、`kpidHeadersSize=45`。

压缩参数经 `ISetProperties` 下发。`x`（级别）与 `v`（分卷大小）必须是整数型 PROPVARIANT，
传 BSTR 会被拒绝并返回 `E_INVALIDARG`，此时 7-Zip 静默丢弃全部参数（级别、固实、头部加密
一起失效）。`ArchiveService` 现在把非零返回值当作错误抛出，不再静默降级。

## libarchive

流式读取，`archive_read_data_block` 逐块回调，写入走 `archive_write_data`。
句柄不可复用：需要复位时销毁并重建（`EnsurePositionedAtStart`）。
文件名编码通过 `archive_read_set_options("hdrcharset=...")` 指定，AES ZIP 用
`archive_read_add_passphrase`，创建 ZIP 时的加密走 `zip:encryption=aes256`。

## 安全模型

解压前逐条目过 `PathGuard.SanitizeRelative`：

- `..` 段就地消解并按策略计数，UNC / 盘符 / 根路径前缀剥离
- `:` 等非法字符替换为 `_`，控制字符丢弃，结尾空格与点去除
- `CON`、`NUL`、`COM1`… 等保留设备名加前缀转义
- `PathGuard.Combine` 再次用 `Path.GetFullPath` 校验结果仍在目标根目录之内

`BombGuard` 以「产出字节 / 消耗字节」判定：产出少于 32 MB 不判定，超过阈值倍数（默认 400:1，
可在设置中调整，0 表示不限制）即中止。7-Zip 读得到条目声明大小与打包大小，因此在写入任何
字节之前就能拒绝；libarchive 是流式的，改用 `archive_filter_bytes` 实时测量已消耗的输入字节。

符号链接默认不创建；目录穿越策略可选清洗 / 中止 / 跳过单条。解压大小上限独立于压缩比阈值。

## 界面

`DesignSystem.xaml` 集中定义主题画刷、字体与控件样式（`ThemeDictionaries` 提供浅色/深色两套）。
页面根节点是 `ScrollViewer`，内容列宽由 `PageLayout.Constrain` 按滚动视口计算：`StackPanel`
不会拉伸子元素，只靠 `MaxWidth` + `Stretch` 会得到错位的排布。

主窗口用 `ExtendsContentIntoTitleBar` + `SetTitleBar` 自绘标题栏，背景为 Mica；窗口初始尺寸
按 `XamlRoot.RasterizationScale` 换算成物理像素，避免高 DPI 下逻辑宽度被压缩。

## 安装与更新

安装包 = 引导程序 + tar.xz 载荷 + 16 字节尾部标记（`CSCDPAY2` + 载荷长度）。引导程序
（`tools/Cascade.Setup`）目标为 .NET Framework 4.7.2——Win10 1809 起系统自带，因此引导程序
只有 28 KB，不需要自带运行时；它用系统 `tar.exe`（bsdtar，原生读 xz）解包到临时目录，
再调用 `Cascade.exe --install`。主程序复制到 `%LOCALAPPDATA%\Programs\Cascade`，
写 `HKCU` 卸载项、快捷方式（`IShellLink` + `IPersistFile`，不走反射）、右键菜单与文件关联。
卸载时程序自身文件被占用，改用临时目录下的子 shell 延迟删除（子进程的工作目录不能停在
安装目录，否则根目录删不掉）。

体积由三处决定：`PublishTrimmed`（partial）把 165 MB 的发布目录压到 82 MB，主要是裁掉
`Microsoft.Windows.SDK.NET.dll` 的未用投影（24 MB → 368 KB）；xz（LZMA2）把这 82 MB 压到
22 MB；引导程序换 .NET Framework 目标后从 11.7 MB 降到 28 KB。`TrimMode=full` 实测只再省
0.6 MB（WinUI 的描述符已把依赖图全部标记为可达），不值得承担 XAML 反射风险。

`UpdateService` 读取 JSON 清单，比对版本后下载安装包并做 SHA-256 校验，再启动安装程序。
清单格式见 `docs/update-manifest.example.json`。

using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Cascade.Setup
{
    /// <summary>
    /// Setup stub: the launcher executable has the app payload appended as a tar.xz stream,
    /// followed by a 16-byte trailer ("CSCDPAY2" + payload length). Windows ships bsdtar,
    /// which reads xz, so the stub carries no decompressor of its own.
    /// Targets .NET Framework 4.7.2 so it needs no bundled runtime.
    /// </summary>
    internal static class Program
    {
        private const string PayloadMagic = "CSCDPAY2";
        private const int TrailerSize = 16;

        [STAThread]
        private static int Main(string[] args)
        {
            string work = null;
            try
            {
                var self = GetExecutablePath();
                if (string.IsNullOrEmpty(self) || !File.Exists(self))
                {
                    Fail("无法定位安装程序。");
                    return 2;
                }

                long offset;
                long length;
                using (var container = File.OpenRead(self))
                {
                    if (!TryReadPayload(container, out offset, out length))
                    {
                        Fail("安装包已损坏：找不到内置载荷。");
                        return 3;
                    }

                    work = Path.Combine(Path.GetTempPath(), "CascadeSetup-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    var target = Path.Combine(work, "app");
                    Directory.CreateDirectory(target);

                    var payload = Path.Combine(work, "payload.tar.xz");
                    WritePayload(container, payload, offset, length);

                    if (!Extract(payload, target))
                    {
                        Fail("安装包解压失败。");
                        return 4;
                    }

                    var app = Path.Combine(target, "Cascade.exe");
                    if (!File.Exists(app))
                    {
                        Fail("安装包已损坏：缺少主程序。");
                        return 5;
                    }

                    var info = new ProcessStartInfo(app, "--install");
                    info.WorkingDirectory = target;
                    info.UseShellExecute = false;

                    using (var process = Process.Start(info))
                    {
                        if (process != null)
                        {
                            process.WaitForExit();
                            var code = process.ExitCode;
                            TryDelete(work);
                            return code;
                        }
                    }
                }

                TryDelete(work);
                return 0;
            }
            catch (Exception ex)
            {
                TryDelete(work);
                Fail(ex.Message);
                return 6;
            }
        }

        private static string GetExecutablePath()
        {
            try
            {
                var module = Process.GetCurrentProcess().MainModule;
                if (module != null && !string.IsNullOrEmpty(module.FileName)) return module.FileName;
            }
            catch
            {
                // fall through to the assembly location
            }

            return System.Reflection.Assembly.GetEntryAssembly() != null
                ? System.Reflection.Assembly.GetEntryAssembly().Location
                : null;
        }

        private static bool TryReadPayload(FileStream container, out long offset, out long length)
        {
            offset = 0;
            length = 0;
            if (container.Length < TrailerSize) return false;

            var trailer = new byte[TrailerSize];
            container.Seek(-TrailerSize, SeekOrigin.End);
            if (container.Read(trailer, 0, TrailerSize) != TrailerSize) return false;
            if (Encoding.ASCII.GetString(trailer, 0, 8) != PayloadMagic) return false;

            length = BitConverter.ToInt64(trailer, 8);
            if (length <= 0 || length > container.Length - TrailerSize) return false;

            offset = container.Length - TrailerSize - length;
            return true;
        }

        private static void WritePayload(FileStream container, string path, long offset, long length)
        {
            container.Seek(offset, SeekOrigin.Begin);
            using (var output = File.Create(path))
            {
                var buffer = new byte[1 << 20];
                var remaining = length;
                while (remaining > 0)
                {
                    var want = (int)Math.Min(buffer.Length, remaining);
                    var read = container.Read(buffer, 0, want);
                    if (read <= 0) break;
                    output.Write(buffer, 0, read);
                    remaining -= read;
                }
            }
        }

        private static bool Extract(string archive, string target)
        {
            var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
            if (!File.Exists(tar)) return false;

            // tar.exe lives in System32 and reads xz natively on Windows 10 1803+.
            var info = new ProcessStartInfo(tar, "-xf \"" + archive + "\" -C \"" + target + "\"");
            info.UseShellExecute = false;
            info.CreateNoWindow = true;

            using (var process = Process.Start(info))
            {
                if (process == null) return false;
                process.WaitForExit();
                return process.ExitCode == 0;
            }
        }

        private static void TryDelete(string directory)
        {
            if (string.IsNullOrEmpty(directory)) return;

            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            catch
            {
                // the installer copies files out; leftovers are harmless
            }
        }

        private static void Fail(string message)
        {
            MessageBoxW(IntPtr.Zero, message, "Cascade 安装程序", 0x00000010);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
    }
}

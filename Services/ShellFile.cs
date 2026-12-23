using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 删除与定位文件的那点系统调用。
    ///
    /// 资源页、扩展页删的都是用户自己的文件（角色卡、聊天记录、扩展目录），
    /// <c>Directory.Delete</c> 一按就没了，误删只能靠备份。这里统一走回收站
    /// （<c>SHFileOperation</c> + <c>FOF_ALLOWUNDO</c>），删错了还能从回收站捡回来；
    /// 只有回收站本身失败（网络盘、权限）才退回直接删除，并把结果如实返回给界面。
    /// </summary>
    public static class ShellFile
    {
        private const uint FOF_SILENT = 0x0004;
        private const uint FOF_NOCONFIRMATION = 0x0010;
        private const uint FOF_ALLOWUNDO = 0x0040;
        private const uint FOF_NOERRORUI = 0x0400;

        /// <summary>
        /// 把文件或目录送进回收站。返回是否成功；<paramref name="error"/> 里是失败原因。
        /// </summary>
        public static Task<(bool Ok, string? Error)> MoveToRecycleBinAsync(string path)
        {
            return Task.Run(() => MoveToRecycleBin(path));
        }

        /// <summary>同步版：调用方在后台线程时用。</summary>
        public static (bool Ok, string? Error) MoveToRecycleBin(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return (false, L.Get("Miss.PathEmpty"));
            }

            bool exists = File.Exists(path) || Directory.Exists(path);
            if (!exists)
            {
                return (false, L.Get("Miss.FileGone"));
            }

            try
            {
                // SHFileOperation 要双 null 结尾的路径，且不能带 \\?\ 前缀
                var operation = new ShFileOpStruct
                {
                    wFunc = 3, // FO_DELETE
                    pFrom = path + "\0\0",
                    fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI),
                };

                int code = SHFileOperation(ref operation);

                if (code == 0 && !operation.fAnyOperationsAborted)
                {
                    return (true, null);
                }

                return (false, code == 0 ? L.Get("Miss.Cancelled") : L.F("Miss.SystemError", code.ToString("X")));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException)
            {
                return (false, ex.Message);
            }
        }

        private const int AssocStrExecutable = 1;

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int AssocQueryStringW(
            int flags,
            int str,
            string assoc,
            string? extra,
            StringBuilder? outBuf,
            ref int outLen);

        /// <summary>
        /// 这个文件类型有没有「真正能打开它」的系统关联。
        ///
        /// 没关联时 ShellExecute 不会报错，而是拉起「打开方式」选择框（<c>OpenWith.exe</c>），
        /// 用户点了「打开配置文件」却只看到一列程序可选，体感就是「没打开」。这里先查一遍，
        /// 查不到真实编辑器就由调用方直接回退记事本。
        /// </summary>
        public static bool HasUsableAssociation(string path)
        {
            try
            {
                string extension = Path.GetExtension(path);
                if (extension.Length == 0)
                {
                    return false;
                }

                var buffer = new StringBuilder(1024);
                int length = buffer.Capacity;
                if (AssocQueryStringW(0, AssocStrExecutable, extension, null, buffer, ref length) != 0)
                {
                    return false;
                }

                string command = buffer.ToString();
                return command.Length > 0
                    && command.IndexOf("OpenWith.exe", StringComparison.OrdinalIgnoreCase) < 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 在资源管理器里打开一个目录（不存在就建）。
        ///
        /// 必须把目录本身交给 ShellExecute（<c>UseShellExecute</c> + 目录路径），
        /// **不能**再拼 <c>explorer.exe "路径"</c>：explorer 的命令行参数解析并不可靠，
        /// 在部分机器上会无视参数直接落到「文档」（实测复现）。失败时异常交给调用方决定是否提示。
        /// </summary>
        public static void OpenFolder(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("path is empty", nameof(path));
            }

            Directory.CreateDirectory(path);

            Process.Start(new ProcessStartInfo
            {
                FileName = ToShellPath(path),
                UseShellExecute = true,
                Verb = "open",
            });
        }

        /// <summary>
        /// 在资源管理器里显示某个文件或目录。
        /// 目录直接打开；文件用 <c>SHOpenFolderAndSelectItems</c> 定位并选中它，省得用户自己在一堆文件里翻。
        /// 整条链路都不依赖 explorer 的命令行参数；失败就退回打开所在目录，不把异常抛给界面。
        /// </summary>
        public static void Reveal(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    OpenFolder(path);
                    return;
                }

                if (!File.Exists(path))
                {
                    return;
                }

                if (SelectInExplorer(path))
                {
                    return;
                }

                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                {
                    OpenFolder(directory);
                }
            }
            catch
            {
                // 资源管理器起不来（被策略挡、系统精简过）也没办法，调用方已经给了提示
            }
        }

        /// <summary>用系统外壳 API 打开父目录并选中该文件；成功返回 true。</summary>
        private static bool SelectInExplorer(string path)
        {
            IntPtr pidl = ILCreateFromPathW(ToShellPath(path));
            if (pidl == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                // 传项目自己的 PIDL + cidl=0：外壳会打开它的父目录并把它选中
                return SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0) == 0;
            }
            finally
            {
                ILFree(pidl);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr ILCreateFromPathW(string pszPath);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, StringBuilder? packageFullName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetCurrentPackageFamilyName(ref uint packageFamilyNameLength, StringBuilder? packageFamilyName);

        /// <summary>
        /// 交给资源管理器（普通进程，不在包容器里）的真实路径。
        ///
        /// 打包（MSIX / VS 的「打包」调试配置）运行时，进程对 AppData 的读写会被静默重定向到
        /// <c>%LocalAppData%\Packages\{包族名}\LocalCache</c> 里；进程自己一直看到逻辑路径，
        /// 但资源管理器看不懂这条路径——目录在它眼里并不存在，就会退到「文档」。
        /// 未打包运行时原样返回。
        /// </summary>
        public static string ToShellPath(string path)
        {
            if (string.IsNullOrEmpty(path) || !IsPackaged())
            {
                return path;
            }

            string? family = PackageFamilyName();
            if (family is null)
            {
                return path;
            }

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (local.Length == 0)
            {
                return path;
            }

            string cache = Path.Combine(local, "Packages", family, "LocalCache");

            if (roaming.Length > 0
                && path.Length > roaming.Length
                && path.StartsWith(roaming, StringComparison.OrdinalIgnoreCase)
                && (path[roaming.Length] == Path.DirectorySeparatorChar || path[roaming.Length] == Path.AltDirectorySeparatorChar))
            {
                return Path.Combine(cache, "Roaming", path[(roaming.Length + 1)..]);
            }

            if (path.Length > local.Length
                && path.StartsWith(local, StringComparison.OrdinalIgnoreCase)
                && (path[local.Length] == Path.DirectorySeparatorChar || path[local.Length] == Path.AltDirectorySeparatorChar))
            {
                return Path.Combine(cache, "Local", path[(local.Length + 1)..]);
            }

            return path;
        }

        private static bool IsPackaged()
        {
            uint length = 0;
            return GetCurrentPackageFullName(ref length, null) == 122; // ERROR_INSUFFICIENT_BUFFER
        }

        private static string? PackageFamilyName()
        {
            uint length = 0;
            if (GetCurrentPackageFamilyName(ref length, null) != 122)
            {
                return null;
            }

            var buffer = new StringBuilder((int)length);
            return GetCurrentPackageFamilyName(ref length, buffer) == 0 ? buffer.ToString() : null;
        }

        [DllImport("shell32.dll")]
        private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr apidl, uint dwFlags);

        [DllImport("shell32.dll")]
        private static extern void ILFree(IntPtr pidl);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShFileOpStruct
        {
            public IntPtr hwnd;

            public uint wFunc;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string pFrom;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string? pTo;

            public ushort fFlags;

            [MarshalAs(UnmanagedType.Bool)]
            public bool fAnyOperationsAborted;

            public IntPtr hNameMappings;

            [MarshalAs(UnmanagedType.LPWStr)]
            public string? lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHFileOperation(ref ShFileOpStruct fileOp);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace AstraBrew_Launcher.Services;

/// <summary>
/// 未打包应用（unpackaged）里的文件 / 文件夹选择。
///
/// **为什么不用 WinRT 的两套选择器**：
/// 1. <c>Windows.Storage.Pickers.FileOpenPicker</c> + <c>InitializeWithWindow</c>：
///    初始化能过，但 <c>PickMultipleFilesAsync</c> 直接抛 <c>COMException 0x80004005</c>；
/// 2. App SDK 的 <c>Microsoft.Windows.Storage.Pickers.FileOpenPicker</c>：
///    构造能过，调用会一直挂着不返回、也不弹窗。
/// 两种表现对用户都是「点了没反应」，而 Win32 的 <c>GetOpenFileNameW</c> 实测稳定。
///
/// 因此这里统一走 Win32：不依赖 PackageIdentity，也不需要窗口句柄初始化。
/// 调用必须在 UI（STA）线程上——它是模态对话框，会阻塞到用户选完。
/// </summary>
public static class FilePicker
{
    private const int OFN_NOCHANGEDIR = 0x00000008;
    private const int OFN_ALLOWMULTISELECT = 0x00000200;
    private const int OFN_PATHMUSTEXIST = 0x00000800;
    private const int OFN_FILEMUSTEXIST = 0x00001000;
    private const int OFN_EXPLORER = 0x00080000;

    private const int BIF_RETURNONLYFSDIRS = 0x0001;
    private const int BIF_NEWDIALOGSTYLE = 0x0040;

    private const int MaxPathChars = 65536;

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);

    [DllImport("comdlg32.dll")]
    private static extern int CommDlgExtendedError();

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHBrowseForFolderW(ref BROWSEINFO bi);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SHGetPathFromIDListW(IntPtr pidl, [Out] char[] path);

    /// <summary>
    /// 打开文件选择框。<paramref name="filter"/> 是 Win32 双 null 结尾的过滤器串，
    /// 例如 <c>"角色卡 (*.png;*.json)\0*.png;*.json\0所有文件 (*.*)\0*.*\0\0"</c>。
    /// 返回 <c>null</c> 表示用户取消。
    /// </summary>
    public static string[]? PickFiles(IntPtr owner, string? title, string filter, bool multiple)
    {
        IntPtr fileBuffer = Marshal.AllocHGlobal(MaxPathChars * sizeof(char));
        IntPtr titleBuffer = Marshal.AllocHGlobal(1024 * sizeof(char));

        try
        {
            // 必须清零：GetOpenFileNameW 把结果写进这块缓冲，残留内容会被当成初始文件名
            Marshal.Copy(new char[MaxPathChars], 0, fileBuffer, MaxPathChars);
            Marshal.Copy(new char[1024], 0, titleBuffer, 1024);

            int flags = OFN_EXPLORER | OFN_PATHMUSTEXIST | OFN_FILEMUSTEXIST | OFN_NOCHANGEDIR;
            if (multiple)
            {
                flags |= OFN_ALLOWMULTISELECT;
            }

            var ofn = new OPENFILENAME
            {
                lStructSize = Marshal.SizeOf<OPENFILENAME>(),
                hwndOwner = owner,
                lpstrFilter = filter,
                nFilterIndex = 1,
                lpstrFile = fileBuffer,
                nMaxFile = MaxPathChars,
                lpstrFileTitle = titleBuffer,
                nMaxFileTitle = 1024,
                lpstrTitle = title,
                Flags = flags,
            };

            if (!GetOpenFileNameW(ref ofn))
            {
                int error = CommDlgExtendedError();
                if (error != 0)
                {
                    throw new InvalidOperationException(
                        $"文件对话框打开失败（0x{error:X}）");
                }

                // 扩展错误为 0 表示用户点了取消
                return null;
            }

            return ParseSelection(fileBuffer);
        }
        finally
        {
            Marshal.FreeHGlobal(fileBuffer);
            Marshal.FreeHGlobal(titleBuffer);
        }
    }

    /// <summary>选择文件夹。返回 <c>null</c> 表示用户取消。</summary>
    public static string? PickFolder(IntPtr owner, string? title)
    {
        const int nameChars = 1024;
        IntPtr displayName = Marshal.AllocHGlobal(nameChars * sizeof(char));

        try
        {
            Marshal.Copy(new char[nameChars], 0, displayName, nameChars);

            var bi = new BROWSEINFO
            {
                hwndOwner = owner,
                pszDisplayName = displayName,
                lpszTitle = title,
                ulFlags = BIF_RETURNONLYFSDIRS | BIF_NEWDIALOGSTYLE,
            };

            IntPtr pidl = SHBrowseForFolderW(ref bi);
            if (pidl == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var path = new char[32768];
                return SHGetPathFromIDListW(pidl, path)
                    ? new string(path).TrimEnd('\0')
                    : null;
            }
            finally
            {
                Marshal.FreeCoTaskMem(pidl);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(displayName);
        }
    }

    /// <summary>
    /// 解析 GetOpenFileNameW 写回的内容。
    /// 单选时是一整条路径；多选时是「目录 + 若干文件名」，各项以 \0 分隔、整体以 \0\0 结束。
    /// </summary>
    private static string[] ParseSelection(IntPtr buffer)
    {
        var parts = new List<string>();
        int offset = 0;

        while (offset < MaxPathChars)
        {
            string? piece = Marshal.PtrToStringUni(buffer + (offset * sizeof(char)));
            if (string.IsNullOrEmpty(piece))
            {
                break;
            }

            parts.Add(piece);
            offset += piece.Length + 1;
        }

        if (parts.Count == 0)
        {
            return Array.Empty<string>();
        }

        if (parts.Count == 1)
        {
            return new[] { parts[0] };
        }

        // 第一段是目录，后面都是文件名
        string directory = parts[0];
        return parts
            .Skip(1)
            .Select(name => Path.Combine(directory, name))
            .ToArray();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OPENFILENAME
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public string lpstrFilter;
        public string? lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        public IntPtr lpstrFileTitle;
        public int nMaxFileTitle;
        public string? lpstrInitialDir;
        public string? lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        public string? lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public string? lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BROWSEINFO
    {
        public IntPtr hwndOwner;
        public IntPtr pidlRoot;
        public IntPtr pszDisplayName;
        public string? lpszTitle;
        public uint ulFlags;
        public IntPtr lpfn;
        public IntPtr lParam;
        public int iImage;
    }
}

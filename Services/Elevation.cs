using System;
using System.Runtime.InteropServices;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 进程是否以管理员身份运行（提权）。用原生令牌查询而不是
    /// <c>WindowsPrincipal.IsInRole</c>：未提权的管理员账户下后者并不可靠，
    /// 而且这里还要查**别的进程**（PM2 daemon）有没有提权。
    /// </summary>
    public static class Elevation
    {
        private const uint TokenQuery = 0x0008;
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const int TokenElevationClass = 20;

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(
            IntPtr tokenHandle,
            int tokenInformationClass,
            out TokenElevationInfo tokenInformation,
            int tokenInformationLength,
            out int returnLength);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        private struct TokenElevationInfo
        {
            public int TokenIsElevated;
        }

        /// <summary>当前进程是否有管理员权限。</summary>
        public static bool IsElevated { get; } = DetectCurrent();

        /// <summary>指定进程是否有管理员权限；查不到（进程已退、无权限）按否处理。</summary>
        public static bool IsProcessElevated(int processId)
        {
            if (processId <= 0)
            {
                return false;
            }

            IntPtr process = IntPtr.Zero;

            try
            {
                process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
                if (process == IntPtr.Zero)
                {
                    return false;
                }

                return ReadElevation(process);
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                if (process != IntPtr.Zero)
                {
                    CloseHandle(process);
                }
            }
        }

        private static bool DetectCurrent()
        {
            try
            {
                return ReadElevation(GetCurrentProcess());
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool ReadElevation(IntPtr process)
        {
            if (!OpenProcessToken(process, TokenQuery, out IntPtr token))
            {
                return false;
            }

            try
            {
                int size = Marshal.SizeOf<TokenElevationInfo>();
                if (!GetTokenInformation(token, TokenElevationClass, out TokenElevationInfo info, size, out _))
                {
                    return false;
                }

                return info.TokenIsElevated != 0;
            }
            finally
            {
                CloseHandle(token);
            }
        }
    }
}

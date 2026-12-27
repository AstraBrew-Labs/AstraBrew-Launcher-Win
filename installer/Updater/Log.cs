using System.Globalization;
using System.Text;

namespace AstraBrewUpdater;

/// <summary>
/// 更新器自己的日志。
///
/// 不写进启动器的日志目录：那一份由启动器按天管理，更新器在它退出后才工作，
/// 混进去反而会把「更新这段时间发生了什么」拆散。这里固定追加到
/// <c>%TEMP%\astrabrew-launcher\update.log</c>，失败界面上直接把路径给用户。
/// </summary>
internal static class Log
{
    private static readonly object Gate = new();

    private static string? _path;

    public static string Path
    {
        get
        {
            if (_path is not null)
            {
                return _path;
            }

            string root = Environment.GetEnvironmentVariable("TEMP")
                ?? System.IO.Path.GetTempPath();

            _path = System.IO.Path.Combine(root, "astrabrew-launcher", "update.log");
            return _path;
        }
    }

    public static void Init(string? custom)
    {
        if (!string.IsNullOrWhiteSpace(custom))
        {
            _path = custom;
        }

        try
        {
            string? dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // 超过 2 MB 就换一份，避免反复更新把临时目录撑大
            var info = new FileInfo(Path);
            if (info.Exists && info.Length > 2 * 1024 * 1024)
            {
                File.Move(Path, Path + ".old", overwrite: true);
            }
        }
        catch
        {
            // 日志写不了也不能挡住更新
        }

        string[] args = Environment.GetCommandLineArgs();
        Info(args.Contains("--handoff")
            ? $"migration start pid={Environment.ProcessId}"
            : $"updater start pid={Environment.ProcessId} args={string.Join(' ', args.Skip(1))}");
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message) => Write("ERROR", message);

    public static void Error(string message, Exception ex) =>
        Write("ERROR", message + " | " + ex.GetType().Name + ": " + ex.Message);

    private static void Write(string level, string message)
    {
        lock (Gate)
        {
            try
            {
                string line = string.Create(
                    CultureInfo.InvariantCulture,
                    $"[{DateTime.Now:HH:mm:ss.fff}] {level} {message}{Environment.NewLine}");

                File.AppendAllText(Path, line, Encoding.UTF8);
            }
            catch
            {
                // 同上：日志失败不影响主流程
            }
        }
    }
}

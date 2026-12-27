using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AstraBrew_Launcher.Services
{
    /// <summary>
    /// 目录/文件的「剪切」搬运：同盘走原子改名，跨盘走逐个复制后删源。
    ///
    /// 注意 .NET 的 <c>Directory.Move</c> 跨卷时抛的是 <c>IOException</c>（HResult 0x80131620），
    /// 不是 Win32 的 <c>ERROR_NOT_SAME_DEVICE</c>（17），因此必须按路径根判断，不能只看 HResult。
    /// 跨盘复制全程记账：任一步失败都把已经搬走的文件搬回源目录，避免留下「半在旧位置半在新位置」。
    /// </summary>
    internal static class DirectoryMover
    {
        /// <summary>两个路径是否在同一个卷（按盘符 / UNC 根比较）。</summary>
        public static bool SameVolume(string source, string target) =>
            string.Equals(
                Path.GetPathRoot(Path.GetFullPath(source)),
                Path.GetPathRoot(Path.GetFullPath(target)),
                StringComparison.OrdinalIgnoreCase);

        /// <summary>移动目录。目标必须不存在；失败时尽量把源目录恢复原样。</summary>
        public static void MoveDirectory(string source, string target, Action<long>? onCopied = null)
        {
            if (!Directory.Exists(source))
            {
                throw new DirectoryNotFoundException(source);
            }

            if (Directory.Exists(target) || File.Exists(target))
            {
                throw new IOException("目标路径已存在：" + target);
            }

            if (!SameVolume(source, target) || !TryRename(source, target))
            {
                // 跨盘（映射盘 / junction 等同根不同卷也一样）或同盘改名被拒：
                // 退回复制后删源。打包（MSIX）运行时 AppData 被重定向到包容器，那里
                // 目录改名一律 Access denied，创建/复制/删除却正常，所以必须有这条退路。
                MoveDirectoryByCopy(source, target, onCopied);
            }
        }

        /// <summary>先试原生的目录改名；成功返回 true，失败返回 false（由调用方决定是否复制搬迁）。</summary>
        private static bool TryRename(string source, string target)
        {
            try
            {
                Directory.Move(source, target);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (Directory.Exists(target) || File.Exists(target))
                {
                    // 冲突不是「改名被拒」，交给调用方按目标已存在处理
                    throw;
                }

                return false;
            }
        }

        /// <summary>移动单个文件。目标必须不存在。</summary>
        public static void MoveFile(string source, string target)
        {
            if (!File.Exists(source))
            {
                throw new FileNotFoundException(source);
            }

            if (File.Exists(target) || Directory.Exists(target))
            {
                throw new IOException("目标路径已存在：" + target);
            }

            if (SameVolume(source, target))
            {
                File.Move(source, target, overwrite: false);
                return;
            }

            FileAttributes attributes = File.GetAttributes(source);
            File.Copy(source, target, overwrite: false);
            File.SetAttributes(target, attributes);

            try
            {
                DeleteFile(source);
            }
            catch
            {
                TryDeleteFile(target);
                throw;
            }
        }

        /// <summary>逐个复制到目标、再把源删掉；失败按记账逆序回滚，源目录保持完整。</summary>
        private static void MoveDirectoryByCopy(string source, string target, Action<long>? onCopied = null)
        {
            // Do not follow junctions during a copy-and-delete move. Managed library links are
            // detached by DataDirMigration; any remaining reparse point belongs to the user.
            var directories = new List<string>();
            var files = new List<string>();
            void Collect(string path)
            {
                var attributes = File.GetAttributes(path);
                if (attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException(L.F("Versions.TT.Conflict", path));
                if (!attributes.HasFlag(FileAttributes.Directory)) { files.Add(path); return; }
                if (path != source) directories.Add(path);
                foreach (var child in Directory.EnumerateFileSystemEntries(path)) Collect(child);
            }
            Collect(source);

            var createdDirectories = new List<string>();
            var movedFiles = new List<(string From, string To, bool SourceRemoved)>();

            try
            {
                Directory.CreateDirectory(target);
                createdDirectories.Add(target);

                foreach (string directory in directories)
                {
                    string destination = Path.Combine(target, Path.GetRelativePath(source, directory));
                    Directory.CreateDirectory(destination);
                    createdDirectories.Add(destination);
                }

                foreach (string file in files)
                {
                    string destination = Path.Combine(target, Path.GetRelativePath(source, file));
                    string? parent = Path.GetDirectoryName(destination);
                    if (parent is { Length: > 0 } && !Directory.Exists(parent))
                    {
                        Directory.CreateDirectory(parent);
                        createdDirectories.Add(parent);
                    }

                    FileAttributes attributes = File.GetAttributes(file);
                    long length = new FileInfo(file).Length;
                    File.Copy(file, destination, overwrite: false);
                    File.SetAttributes(destination, attributes);
                    movedFiles.Add((file, destination, false));

                    DeleteFile(file);
                    movedFiles[^1] = (file, destination, true);
                    onCopied?.Invoke(length);
                }

                // 源文件都搬走后，自底向上清掉空目录（含只读目录）
                foreach (string directory in directories.OrderByDescending(item => item.Length))
                {
                    DeleteDirectory(directory);
                }

                DeleteDirectory(source);
            }
            catch
            {
                Rollback(movedFiles, createdDirectories);
                throw;
            }
        }

        private static void Rollback(
            List<(string From, string To, bool SourceRemoved)> movedFiles,
            List<string> createdDirectories)
        {
            for (int index = movedFiles.Count - 1; index >= 0; index--)
            {
                (string from, string to, bool sourceRemoved) = movedFiles[index];

                try
                {
                    if (sourceRemoved && !File.Exists(from))
                    {
                        string? parent = Path.GetDirectoryName(from);
                        if (parent is { Length: > 0 })
                        {
                            Directory.CreateDirectory(parent);
                        }

                        File.Copy(to, from, overwrite: false);
                        File.SetAttributes(from, File.GetAttributes(to));
                    }

                    TryDeleteFile(to);
                }
                catch (Exception)
                {
                    // 回滚尽力而为：回不去的文件留在目标位置，至少不丢数据
                }
            }

            // 目标里已没有文件后，把这次新建的空目录按逆序删掉；还有残留就留着
            for (int index = createdDirectories.Count - 1; index >= 0; index--)
            {
                try
                {
                    string directory = createdDirectories[index];
                    if (Directory.Exists(directory)
                        && !Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        Directory.Delete(directory, recursive: false);
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        private static void DeleteFile(string path)
        {
            FileAttributes attributes = File.GetAttributes(path);
            bool readOnly = (attributes & FileAttributes.ReadOnly) != 0;

            if (readOnly)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }

            try
            {
                File.Delete(path);
            }
            catch
            {
                if (readOnly)
                {
                    try
                    {
                        File.SetAttributes(path, attributes);
                    }
                    catch (Exception)
                    {
                    }
                }

                throw;
            }
        }

        private static void DeleteDirectory(string path)
        {
            FileAttributes attributes = File.GetAttributes(path);
            bool readOnly = (attributes & FileAttributes.ReadOnly) != 0;

            if (readOnly)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }

            Directory.Delete(path, recursive: false);
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    DeleteFile(path);
                }
            }
            catch (Exception)
            {
            }
        }
    }
}

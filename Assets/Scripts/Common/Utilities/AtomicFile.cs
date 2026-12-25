using System;
using System.IO;
using System.Text;

namespace Common.Utilities
{
    /// <summary>
    /// 原子写文件：先写同目录下的临时文件并刷盘，再一步替换目标文件。
    /// 任何时刻目标路径上要么是完整的旧文件，要么是完整的新文件，不会出现「写了一半」。
    ///
    /// 用法：<code>AtomicFile.WriteAllText(path, json, keepBackup: true)</code>
    /// </summary>
    public static class AtomicFile
    {
        public const string TempSuffix = ".tmp";
        public const string BackupSuffix = ".bak";

        public static string TempPathFor(string path) => path + TempSuffix;

        public static string BackupPathFor(string path) => path + BackupSuffix;

        /// <summary>写文本（UTF-8）。keepBackup = true 时把被替换掉的旧文件留成 .bak。</summary>
        public static void WriteAllText(string path, string content, bool keepBackup = false)
        {
            WriteAllBytes(path, Encoding.UTF8.GetBytes(content ?? string.Empty), keepBackup);
        }

        /// <summary>写字节。keepBackup = true 时把被替换掉的旧文件留成 .bak。</summary>
        public static void WriteAllBytes(string path, byte[] data, bool keepBackup = false)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var temp = TempPathFor(path);
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(data, 0, data.Length);
                // 内容确实落盘之后再替换：断电也不会拿空文件换掉好文件
                fs.Flush(true);
            }

            Replace(temp, path, keepBackup);
        }

        /// <summary>
        /// 用 source 替换 destination（两者须在同一目录）。
        /// 目标不存在 → 直接改名；存在 → File.Replace（底层是一次重命名）；
        /// 平台不支持时退回「留备份 → 删旧 → 移新」。
        /// </summary>
        public static void Replace(string source, string destination, bool keepBackup)
        {
            var backup = keepBackup ? BackupPathFor(destination) : null;
            if (!File.Exists(destination))
            {
                File.Move(source, destination);
                return;
            }

            try
            {
                if (backup != null && File.Exists(backup))
                {
                    File.Delete(backup);
                }

                File.Replace(source, destination, backup);
                return;
            }
            catch (Exception e) when (e is IOException || e is PlatformNotSupportedException ||
                                      e is UnauthorizedAccessException)
            {
                // 换成下面的回退方案
            }

            if (backup != null)
            {
                try
                {
                    File.Copy(destination, backup, true);
                }
                catch (Exception)
                {
                    // 备份失败不阻塞写入
                }
            }

            File.Delete(destination);
            try
            {
                File.Move(source, destination);
            }
            catch
            {
                if (backup != null && File.Exists(backup))
                {
                    try
                    {
                        File.Copy(backup, destination, true);
                    }
                    catch (Exception)
                    {
                        // 尽力恢复备份，原异常继续抛出
                    }
                }
                throw;
            }
        }
    }
}

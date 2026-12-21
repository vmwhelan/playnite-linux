using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Playnite.Linux
{
    public static class LinuxExecutables
    {
        private static readonly byte[] elfMagic = { 0x7F, (byte)'E', (byte)'L', (byte)'F' };

        /// <summary>
        /// Finds programs a game in <paramref name="directory"/> may run as: Windows
        /// .exe files (run through Wine/Proton) and native ELF binaries with the
        /// execute bit set. Shell scripts are skipped: they show up as the shell
        /// process, not under their own name.
        /// </summary>
        public static List<string> FindExecutables(string directory)
        {
            var result = new List<string>();
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            foreach (var file in Directory.EnumerateFiles(directory, "*", options))
            {
                if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || IsNativeExecutable(file))
                {
                    result.Add(file);
                }
            }

            return result;
        }

        public static bool IsNativeExecutable(string path)
        {
            try
            {
                var mode = File.GetUnixFileMode(path);
                if ((mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) == 0)
                {
                    return false;
                }

                Span<byte> header = stackalloc byte[4];
                using var stream = File.OpenRead(path);
                return stream.Read(header) == 4 && header.SequenceEqual(elfMagic);
            }
            catch
            {
                return false;
            }
        }
    }
}

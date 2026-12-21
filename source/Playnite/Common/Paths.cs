using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Playnite.Linux;
using System.IO.Enumeration;

namespace Playnite.Common
{
    public class Paths
    {
        private const string longPathPrefix = @"\\?\";
        private const string longPathUncPrefix = @"\\?\UNC\";
        public static readonly char[] DirectorySeparators = new char[] { '\\', '/' };

        public static string GetFinalPathName(string path)
        {
            // Linux port: realpath(3) instead of GetFinalPathNameByHandle.
            return LinuxProc.RealPath(path);
        }

        public static bool IsValidFilePath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    return false;
                }

                // Linux port: native executables usually have no extension, so a
                // missing extension no longer makes a path invalid.
                string drive = Path.GetPathRoot(path);
                if (!string.IsNullOrEmpty(drive) && !Directory.Exists(drive))
                {
                    return false;
                }

                return true;
            }
            catch
            {
                // Any of Path methods can throw exception in case that path is some weird string
                return false;
            }
        }

        public static string FixSeparators(string path)
        {
            if (path.IsNullOrWhiteSpace())
            {
                return path;
            }

            char prev = default;
            var sb = new StringBuilder(path.Length);
            for (int i = 0; i < path.Length; i++)
            {
                var current = path[i];
                // Linux port: both separators are '/' on Linux, so convert Windows
                // backslashes (e.g. from imported Windows libraries) explicitly.
                if (current == '\\' || current == Path.AltDirectorySeparatorChar)
                {
                    current = Path.DirectorySeparatorChar;
                }

                if (prev != current || current != Path.DirectorySeparatorChar ||
                    (current == Path.DirectorySeparatorChar && prev != Path.DirectorySeparatorChar))
                {
                    prev = current;
                    sb.Append(current);
                    continue;
                }
            }

            return sb.ToString();
        }

        private static string Normalize(string path)
        {
            var formatted = path;
            try
            {
                formatted = new Uri(path).LocalPath;
            }
            catch
            {
                // this shound't happen
            }

            // Linux port: paths are case-sensitive, so no ToUpperInvariant().
            return Path.GetFullPath(formatted).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public static bool AreEqual(string path1, string path2)
        {
            if (string.IsNullOrEmpty(path1) && !string.IsNullOrEmpty(path2))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(path1) && string.IsNullOrEmpty(path2))
            {
                return false;
            }

            // Empty string is not valid path, return false even when both are null
            if (string.IsNullOrEmpty(path1) && string.IsNullOrEmpty(path2))
            {
                return false;
            }

            try
            {
                return Normalize(path1) == Normalize(path2);
            }
            catch
            {
                return false;
            }
        }

        public static bool ContainsInvalidPathChars(string path)
        {
            return path.Intersect(Path.GetInvalidPathChars()).Any();
        }

        public static string GetSafePathName(string filename)
        {
            var path = string.Join(" ", filename.Split(Path.GetInvalidFileNameChars()));
            return Regex.Replace(path, @"\s+", " ").Trim();
        }

        public static bool IsFullPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            // Linux port: rooted at '/'.
            return Path.IsPathFullyQualified(path);
        }

        public static string GetCommonDirectory(string[] paths)
        {
            int k = paths[0].Length;
            for (int i = 1; i < paths.Length; i++)
            {
                k = Math.Min(k, paths[i].Length);
                for (int j = 0; j < k; j++)
                {
                    if (paths[i][j] != paths[0][j])
                    {
                        k = j;
                        break;
                    }
                }
            }

            var common = paths[0].Substring(0, k);
            if (common.Length == 0)
            {
                return string.Empty;
            }

            if (common[common.Length -1] == Path.DirectorySeparatorChar)
            {
                return common;
            }
            else
            {
                return common.Substring(0, common.LastIndexOf(Path.DirectorySeparatorChar) + 1);
            }
        }

        public static bool MathcesFilePattern(string filePath, string pattern)
        {
            if (filePath.IsNullOrEmpty() || pattern.IsNullOrEmpty())
            {
                return false;
            }

            // Linux port: replaces Shlwapi.PathMatchSpecExW. Like Windows, matching is
            // case-insensitive and ';' separates multiple patterns.
            var fileName = Path.GetFileName(filePath);
            foreach (var part in pattern.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (FileSystemName.MatchesSimpleExpression(part, fileName, ignoreCase: true) ||
                    FileSystemName.MatchesSimpleExpression(part, filePath, ignoreCase: true))
                {
                    return true;
                }
            }

            return false;
        }

        public static string FixPathLength(string path, bool forcePrefix = false)
        {
            // Linux port: no MAX_PATH limit and no \\?\ prefix on Linux.
            return path;
        }

        public static string TrimLongPathPrefix(string path)
        {
            if (path.IsNullOrWhiteSpace())
            {
                return path;
            }

            if (path.StartsWith(longPathUncPrefix))
            {
                return path.Replace(longPathUncPrefix, @"\\");
            }
            else
            {
                return path.Replace(longPathPrefix, string.Empty);
            }
        }
    }
}

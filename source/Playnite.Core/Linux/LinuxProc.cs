using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Playnite.Linux
{
    /// <summary>
    /// Process inspection through /proc. Replaces the Win32/WMI calls upstream
    /// Playnite used, and understands processes running under Wine/Proton.
    /// </summary>
    public static class LinuxProc
    {
        [DllImport("libc", SetLastError = true)]
        private static extern uint geteuid();

        [DllImport("libc", SetLastError = true, EntryPoint = "realpath")]
        private static extern IntPtr realpath_native(string path, IntPtr resolved);

        [DllImport("libc")]
        private static extern void free(IntPtr ptr);

        private static readonly uint currentUid = geteuid();

        /// <summary>Resolves symlinks and relative segments, like realpath(3).</summary>
        public static string RealPath(string path)
        {
            var ptr = realpath_native(path, IntPtr.Zero);
            if (ptr == IntPtr.Zero)
            {
                throw new IOException($"realpath failed for {path} (errno {Marshal.GetLastWin32Error()})");
            }

            try
            {
                return Marshal.PtrToStringUTF8(ptr);
            }
            finally
            {
                free(ptr);
            }
        }

        /// <summary>Processes owned by the current user, i.e. ones a game we launched can be.</summary>
        public static IEnumerable<Process> GetUserProcesses()
        {
            foreach (var proc in Process.GetProcesses())
            {
                if (IsOwnedByCurrentUser(proc.Id))
                {
                    yield return proc;
                }
                else
                {
                    proc.Dispose();
                }
            }
        }

        public static bool IsOwnedByCurrentUser(int pid)
        {
            try
            {
                foreach (var line in File.ReadLines($"/proc/{pid}/status"))
                {
                    if (line.StartsWith("Uid:", StringComparison.Ordinal))
                    {
                        // Uid: real effective saved fs
                        var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        return parts.Length > 2 && uint.TryParse(parts[2], out var euid) && euid == currentUid;
                    }
                }
            }
            catch
            {
                // Process exited or is inaccessible.
            }

            return false;
        }

        public static bool TryGetParentId(int pid, out int parentId)
        {
            parentId = 0;
            try
            {
                // /proc/<pid>/stat: "pid (comm) state ppid ...". comm may contain spaces/parens.
                var stat = File.ReadAllText($"/proc/{pid}/stat");
                var close = stat.LastIndexOf(')');
                if (close < 0)
                {
                    return false;
                }

                var fields = stat.Substring(close + 2).Split(' ');
                return fields.Length > 1 && int.TryParse(fields[1], out parentId);
            }
            catch
            {
                return false;
            }
        }

        public static string[] GetCommandLineArgs(int pid)
        {
            try
            {
                var raw = File.ReadAllBytes($"/proc/{pid}/cmdline");
                return Encoding.UTF8.GetString(raw).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        public static Dictionary<string, string> GetEnvironment(int pid)
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                var raw = Encoding.UTF8.GetString(File.ReadAllBytes($"/proc/{pid}/environ"));
                foreach (var entry in raw.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = entry.IndexOf('=');
                    if (eq > 0)
                    {
                        env[entry.Substring(0, eq)] = entry.Substring(eq + 1);
                    }
                }
            }
            catch
            {
                // Not ours or exited.
            }

            return env;
        }

        /// <summary>
        /// Path of the program a process is running. For Wine/Proton processes this is
        /// the Linux path of the Windows .exe, not the Wine loader binary.
        /// </summary>
        public static bool TryGetImagePath(int pid, out string path)
        {
            path = null;
            string exe;
            try
            {
                exe = new FileInfo($"/proc/{pid}/exe").LinkTarget;
            }
            catch
            {
                return false;
            }

            if (exe == null)
            {
                return false;
            }

            if (IsWineLoader(exe) && TryGetWineImagePath(pid, out var winePath))
            {
                path = winePath;
                return true;
            }

            path = exe;
            return true;
        }

        private static bool IsWineLoader(string exePath)
        {
            var name = Path.GetFileName(exePath);
            return name.StartsWith("wine", StringComparison.Ordinal) &&
                (name.EndsWith("-preloader", StringComparison.Ordinal) || name == "wine" || name == "wine64");
        }

        private static bool TryGetWineImagePath(int pid, out string path)
        {
            path = null;
            var args = GetCommandLineArgs(pid);
            var winExe = args.FirstOrDefault(a => a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (winExe == null)
            {
                return false;
            }

            var env = GetEnvironment(pid);
            var prefix = GetWinePrefix(env);
            path = WinePathToUnix(winExe, prefix);
            return path != null;
        }

        /// <summary>Wine prefix of a process: WINEPREFIX, Proton's compat data dir, or ~/.wine.</summary>
        public static string GetWinePrefix(IReadOnlyDictionary<string, string> env)
        {
            if (env.TryGetValue("WINEPREFIX", out var prefix) && !string.IsNullOrEmpty(prefix))
            {
                return prefix;
            }

            if (env.TryGetValue("STEAM_COMPAT_DATA_PATH", out var compat) && !string.IsNullOrEmpty(compat))
            {
                return Path.Combine(compat, "pfx");
            }

            var home = env.TryGetValue("HOME", out var h) ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, ".wine");
        }

        /// <summary>
        /// Converts a Windows path seen inside Wine (C:\Games\x.exe, Z:\home\me\x.exe)
        /// to a Linux path via the prefix's dosdevices symlinks. Paths that are
        /// already Unix-style are returned unchanged.
        /// </summary>
        public static string WinePathToUnix(string windowsPath, string prefix)
        {
            if (windowsPath.StartsWith("/", StringComparison.Ordinal))
            {
                return windowsPath;
            }

            if (windowsPath.Length < 3 || windowsPath[1] != ':')
            {
                return null;
            }

            var drive = char.ToLowerInvariant(windowsPath[0]);
            var rest = windowsPath.Substring(3).Replace('\\', '/');
            var driveLink = Path.Combine(prefix ?? string.Empty, "dosdevices", $"{drive}:");
            string driveRoot;
            try
            {
                driveRoot = RealPath(driveLink);
            }
            catch
            {
                if (drive == 'z')
                {
                    driveRoot = "/";
                }
                else if (drive == 'c' && prefix != null)
                {
                    driveRoot = Path.Combine(prefix, "drive_c");
                }
                else
                {
                    return null;
                }
            }

            return Path.Combine(driveRoot, rest);
        }
    }
}

using Playnite.Linux;
using System.Linq;
using System.Text.RegularExpressions;

namespace System.Diagnostics
{
    // Linux port: implemented over /proc (see Playnite.Linux.LinuxProc) instead of Win32/WMI.
    public static class ProcessExtensions
    {
        /// <summary>
        /// Gets the program a process runs. For Wine/Proton processes this is the
        /// Linux path of the game's .exe rather than the Wine loader.
        /// </summary>
        public static bool TryGetMainModuleFileName(this Process process, out string fileName, int buffer = 1024)
        {
            return LinuxProc.TryGetImagePath(process.Id, out fileName);
        }

        public static bool TryGetParentId(this Process process, out int processId)
        {
            return LinuxProc.TryGetParentId(process.Id, out processId);
        }

        public static bool IsRunning(string processPattern)
        {
            return Process.GetProcesses().FirstOrDefault(a => Regex.IsMatch(a.ProcessName, processPattern, RegexOptions.IgnoreCase)) != null;
        }

        public static string GetCommandLine(this Process process)
        {
            return string.Join(" ", LinuxProc.GetCommandLineArgs(process.Id));
        }
    }
}

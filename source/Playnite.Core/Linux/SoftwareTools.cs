using Playnite.Common;
using Playnite.SDK.Models;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Playnite.Linux
{
    /// <summary>
    /// Upstream's software tools (Library › Software Tools…, run from the Tools menu): programs kept in the library.
    /// Linux programs start directly, Windows ones through umu/Wine in the shared default prefix.
    /// </summary>
    public static class SoftwareTools
    {
        /// <summary>Why a tool can't start, or null.</summary>
        public static string Problem(AppSoftware tool)
        {
            if (tool == null)
            {
                return "No tool.";
            }

            if (tool.AppType == AppSoftwareType.Script)
            {
                return "it's a PowerShell script tool from Windows Playnite, and scripts don't run here.";
            }

            if (tool.Path.IsNullOrWhiteSpace())
            {
                return "no program is set.";
            }

            var path = tool.Path.Trim();
            var isUrl = Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile;
            if (!isUrl && Path.IsPathRooted(path) && !File.Exists(path))
            {
                return $"{path} doesn't exist.";
            }

            return null;
        }

        /// <summary>
        /// Starts the tool: a link opens in its handler, a Windows program through WindowsCompat, anything else as a
        /// program (an absolute path, or a name on PATH).
        /// </summary>
        public static Process Start(AppSoftware tool)
        {
            var problem = Problem(tool);
            if (problem != null)
            {
                throw new InvalidOperationException(problem);
            }

            var path = tool.Path.Trim();
            var workDir = tool.WorkingDir.IsNullOrWhiteSpace()
                ? (Path.IsPathRooted(path) ? Path.GetDirectoryName(path) : null)
                : tool.WorkingDir.Trim();
            if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile)
            {
                return ProcessStarter.StartUrl(path);
            }

            if (WindowsCompat.IsWindowsProgram(path))
            {
                return WindowsCompat.Start(null, path, tool.Arguments ?? string.Empty, workDir);
            }

            return ProcessStarter.StartProcess(path, tool.Arguments ?? string.Empty, workDir ?? string.Empty);
        }
    }

    /// <summary>About this build.</summary>
    public static class AppInfo
    {
        /// <summary>The commit this build was made from (short), when the build recorded it.</summary>
        public static string Commit
        {
            get
            {
                var version = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                var plus = version?.IndexOf('+') ?? -1;
                if (plus < 0 || plus == version.Length - 1)
                {
                    return null;
                }

                var hash = version.Substring(plus + 1);
                return hash.Length > 8 ? hash.Substring(0, 8) : hash;
            }
        }

        /// <summary>The release version (linux/package.sh sets it), or null for a development build.</summary>
        public static string Version
        {
            get
            {
                var version = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                var plus = version?.IndexOf('+') ?? -1;
                var number = plus < 0 ? version : version.Substring(0, plus);
                return number.IsNullOrEmpty() || number == "1.0.0" ? null : number;
            }
        }

        /// <summary>"Version 0.1.0 (commit)" or "Development build (commit)".</summary>
        public static string Describe()
        {
            var name = Version == null ? "Development build" : $"Version {Version}";
            return Commit == null ? name : $"{name} ({Commit})";
        }

        public const string RepositoryUrl = "https://github.com/vmwhelan/playnite-linux";
        public const string GuideUrl = RepositoryUrl + "/blob/linux/linux/README.md";
        public const string UpstreamUrl = "https://github.com/JosefNemec/Playnite";
    }
}

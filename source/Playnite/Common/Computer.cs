using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// Linux port: rewritten. Upstream used WMI, the Registry, WinForms Screen and
// user32 power APIs. Public members keep their names so callers compile; the
// Windows* members describe the Linux distribution instead.
namespace Playnite.Common
{
    public class SystemInfo
    {
        public bool Is64Bit { get; set; }

        /// <summary>Kernel version string (uname -r).</summary>
        public string WindowsVersion { get; set; }

        /// <summary>Distribution name from /etc/os-release, e.g. "CachyOS Linux".</summary>
        public string ActualWindowsVersion { get; set; }

        /// <summary>Desktop session, e.g. "KDE (wayland)".</summary>
        public string WindowsEdition { get; set; }

        public int WindowsBuildVersion { get; set; }

        public string Cpu { get; set; }

        public int Ram { get; set; }

        public List<string> Gpus { get; set; }

        public List<ComputerScreen> Screens { get; set; }
    }

    public class ComputerScreen
    {
        public System.Drawing.Rectangle WorkingArea { get; set; }
        public bool Primary { get; set; }
        public string DeviceName { get; set; }
        public System.Drawing.Rectangle Bounds { get; set; }
        public int BitsPerPixel { get; set; } = 32;
        public double Dpi { get; set; } = 1;
    }

    public enum WindowsVersion
    {
        Unknown,
        Win7,
        Win8,
        Win10,
        Win11
    }

    public enum HwCompany
    {
        Intel,
        AMD,
        Nvidia,
        VMware,
        Uknown
    }

    public static class Computer
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public static readonly (string path, string args) ShutdownCmd = ("systemctl", "poweroff");
        public static readonly (string path, string args) RestartCmd = ("systemctl", "reboot");

        /// <summary>
        /// Set by the UI layer, which knows the monitor layout. Core code has no
        /// windowing system access.
        /// </summary>
        public static Func<List<ComputerScreen>> ScreenProvider { get; set; }

        /// <summary>Set by the UI layer to hide/show the pointer (fullscreen mode).</summary>
        public static Action<bool> CursorVisibilityHandler { get; set; }

        /// <summary>Always Unknown on Linux; kept so shared code compiles.</summary>
        public static WindowsVersion WindowsVersion => WindowsVersion.Unknown;

        public static bool IsTLS13SystemWideEnabled()
        {
            // OpenSSL on every supported distribution enables TLS 1.3.
            return true;
        }

        public static int GetWindowsReleaseId()
        {
            return Environment.OSVersion.Version.Major * 100 + Environment.OSVersion.Version.Minor;
        }

        public static string GetWindowsProductName()
        {
            return GetOsRelease().TryGetValue("PRETTY_NAME", out var name) ? name : "Linux";
        }

        public static Dictionary<string, string> GetOsRelease()
        {
            var result = new Dictionary<string, string>();
            foreach (var path in new[] { "/etc/os-release", "/usr/lib/os-release" })
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                foreach (var line in File.ReadLines(path))
                {
                    var eq = line.IndexOf('=');
                    if (eq > 0)
                    {
                        result[line.Substring(0, eq)] = line.Substring(eq + 1).Trim('"');
                    }
                }

                break;
            }

            return result;
        }

        public static Guid GetMachineGuid()
        {
            try
            {
                // 32 hex chars, same shape as a GUID.
                var id = File.ReadAllText("/etc/machine-id").Trim();
                if (Guid.TryParseExact(id, "N", out var guid))
                {
                    return guid;
                }
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to read machine id.");
            }

            return Guid.Empty;
        }

        public static SystemInfo GetSystemInfo()
        {
            var session = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "unknown";
            var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "unknown";
            var info = new SystemInfo
            {
                Is64Bit = Environment.Is64BitOperatingSystem,
                WindowsVersion = ReadFirstLine("/proc/sys/kernel/osrelease") ?? Environment.OSVersion.VersionString,
                ActualWindowsVersion = GetWindowsProductName(),
                WindowsBuildVersion = GetWindowsReleaseId(),
                WindowsEdition = $"{session} ({sessionType})",
                Cpu = GetCpuName(),
                Ram = GetTotalRamMb(),
                Gpus = GetGpus().Select(a => a.name).ToList(),
                Screens = GetScreens()
            };

            return info;
        }

        private static string ReadFirstLine(string path)
        {
            try
            {
                return File.ReadLines(path).FirstOrDefault()?.Trim();
            }
            catch
            {
                return null;
            }
        }

        private static string GetCpuName()
        {
            try
            {
                var line = File.ReadLines("/proc/cpuinfo").FirstOrDefault(a => a.StartsWith("model name"));
                return line?.Substring(line.IndexOf(':') + 1).Trim();
            }
            catch
            {
                return null;
            }
        }

        private static int GetTotalRamMb()
        {
            try
            {
                var line = File.ReadLines("/proc/meminfo").First(a => a.StartsWith("MemTotal:"));
                var kb = long.Parse(Regex.Match(line, @"\d+").Value);
                return (int)(kb / 1024);
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// GPUs from /sys/class/drm. Uses PCI vendor ids; names come from lspci when
        /// it's installed, otherwise the vendor name.
        /// </summary>
        private static List<(HwCompany vendor, string name)> GetGpus()
        {
            var gpus = new List<(HwCompany, string)>();
            try
            {
                foreach (var card in Directory.GetDirectories("/sys/class/drm", "card*").Where(a => Regex.IsMatch(Path.GetFileName(a), @"^card\d+$")))
                {
                    var vendorId = ReadFirstLine(Path.Combine(card, "device", "vendor"));
                    var vendor = vendorId switch
                    {
                        "0x8086" => HwCompany.Intel,
                        "0x1002" => HwCompany.AMD,
                        "0x10de" => HwCompany.Nvidia,
                        "0x15ad" => HwCompany.VMware,
                        _ => HwCompany.Uknown
                    };

                    var slot = Path.GetFileName(new DirectoryInfo(Path.Combine(card, "device")).ResolveLinkTarget(true)?.FullName ?? string.Empty);
                    gpus.Add((vendor, GetLspciName(slot) ?? vendor.ToString()));
                }
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to enumerate GPUs.");
            }

            return gpus;
        }

        private static string GetLspciName(string pciSlot)
        {
            if (pciSlot.IsNullOrEmpty())
            {
                return null;
            }

            try
            {
                var info = new ProcessStartInfo("lspci", $"-s {pciSlot}")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false
                };
                using var proc = Process.Start(info);
                var output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(2000);
                // "01:00.0 VGA compatible controller: Advanced Micro Devices ... [Radeon RX 7900 XTX]"
                var idx = output.IndexOf(": ", StringComparison.Ordinal);
                return idx > 0 ? output.Substring(idx + 2).Trim() : null;
            }
            catch
            {
                return null;
            }
        }

        public static List<ComputerScreen> GetScreens()
        {
            return ScreenProvider?.Invoke() ?? new List<ComputerScreen>();
        }

        public static ComputerScreen GetPrimaryScreen()
        {
            var screens = GetScreens();
            return screens.FirstOrDefault(a => a.Primary) ?? screens.FirstOrDefault();
        }

        public static int GetGetPrimaryScreenIndex()
        {
            var screens = GetScreens();
            var index = screens.FindIndex(a => a.Primary);
            return index < 0 ? 0 : index;
        }

        public static void SetMouseCursorVisibility(bool show)
        {
            CursorVisibilityHandler?.Invoke(show);
        }

        private static bool RunPowerCommand(string program, params string[] args)
        {
            try
            {
                var info = new ProcessStartInfo(program) { UseShellExecute = false };
                foreach (var arg in args)
                {
                    info.ArgumentList.Add(arg);
                }

                using var proc = Process.Start(info);
                proc.WaitForExit(10000);
                return proc.HasExited && proc.ExitCode == 0;
            }
            catch (Exception e)
            {
                logger.Error(e, $"Failed to run {program} {string.Join(" ", args)}");
                return false;
            }
        }

        public static void Shutdown()
        {
            RunPowerCommand("systemctl", "poweroff");
        }

        public static void Restart()
        {
            RunPowerCommand("systemctl", "reboot");
        }

        public static bool Sleep()
        {
            return RunPowerCommand("systemctl", "suspend");
        }

        public static bool Hibernate()
        {
            return RunPowerCommand("systemctl", "hibernate");
        }

        public static bool Lock()
        {
            return RunPowerCommand("loginctl", "lock-session");
        }

        public static bool Logout()
        {
            var sessionId = Environment.GetEnvironmentVariable("XDG_SESSION_ID");
            return sessionId.IsNullOrEmpty()
                ? RunPowerCommand("loginctl", "terminate-user", Environment.UserName)
                : RunPowerCommand("loginctl", "terminate-session", sessionId);
        }

        public static List<HwCompany> GetGpuVendors()
        {
            var vendors = GetGpus().Select(a => a.vendor).Distinct().ToList();
            if (vendors.Count == 0)
            {
                vendors.Add(HwCompany.Uknown);
            }

            return vendors;
        }

        public static bool GetScreenReaderActive()
        {
            // No portable way to detect Orca etc.; accessibility is handled by Avalonia's AT-SPI support.
            return false;
        }
    }
}

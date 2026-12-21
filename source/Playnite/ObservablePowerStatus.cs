using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using Playnite.Common;
using System.IO;

namespace Playnite
{
    public enum BatteryChargeLevel
    {
        Critical,
        Low,
        Medium,
        High
    }

    public class ObservablePowerStatus : ObservableObject, IDisposable
    {
        private SynchronizationContext context;
        private CancellationTokenSource watcherToken;
        private Task currentTask;

        // Linux port: battery state from /sys/class/power_supply instead of WinForms
        // SystemInformation. Handhelds (Steam Deck, Legion Go...) expose BAT0/BAT1.
        private static string FindBattery()
        {
            try
            {
                foreach (var dir in Directory.GetDirectories("/sys/class/power_supply"))
                {
                    var type = ReadValue(Path.Combine(dir, "type"));
                    var scope = ReadValue(Path.Combine(dir, "scope"));
                    // Skip controller/mouse batteries, which report scope "Device".
                    if (type == "Battery" && scope != "Device")
                    {
                        return dir;
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        private static string ReadValue(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
            }
            catch
            {
                return null;
            }
        }

        private static readonly string batteryDir = FindBattery();

        public int PercentCharge
        {
            get => int.TryParse(ReadValue(Path.Combine(batteryDir ?? string.Empty, "capacity")), out var percent) ? percent : 100;
        }

        public BatteryChargeLevel Charge
        {
            get
            {
                var charge = PercentCharge;
                if (charge > 85)
                {
                    return BatteryChargeLevel.High;
                }
                else if (charge > 40)
                {
                    return BatteryChargeLevel.Medium;
                }
                else if (charge > 10)
                {
                    return BatteryChargeLevel.Low;
                }
                else
                {
                    return BatteryChargeLevel.Critical;
                }
            }
        }

        public bool IsCharging
        {
            get => batteryDir != null && ReadValue(Path.Combine(batteryDir, "status")) is "Charging" or "Full";
        }

        public bool IsBatteryAvailable
        {
            get => batteryDir != null;
        }

        public ObservablePowerStatus()
        {
            context = SynchronizationContext.Current;
            if (!DesignerTools.IsInDesignMode && IsBatteryAvailable)
            {
                StartWatcher();
            }
        }

        public async void StartWatcher()
        {
            watcherToken?.Cancel();
            if (currentTask != null)
            {
                await currentTask;
            }

            watcherToken = new CancellationTokenSource();
            currentTask = Task.Run(async () =>
            {
                while (true)
                {
                    if (watcherToken.IsCancellationRequested)
                    {
                        return;
                    }

                    context.Post((a) => OnPropertyChanged(nameof(PercentCharge)), null);
                    context.Post((a) => OnPropertyChanged(nameof(Charge)), null);
                    context.Post((a) => OnPropertyChanged(nameof(IsCharging)), null);
                    await Task.Delay(10000);
                }
            }, watcherToken.Token);
        }

        public async void StopWatcher()
        {
            watcherToken?.Cancel();
            if (currentTask != null)
            {
                await currentTask;
            }
        }

        public void Dispose()
        {
            StopWatcher();
        }
    }
}

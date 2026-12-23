using Avalonia.Controls;
using Avalonia.Interactivity;
using Playnite.Common;
using Playnite.Linux;
using System;
using System.IO;
using System.Linq;

namespace Playnite.UI.Views
{
    public partial class AboutWindow : Window
    {
        /// <summary>Opens a link; tests replace it.</summary>
        public Action<string> OpenUrl { get; set; } = url => ProcessStarter.StartUrl(url);

        public AboutWindow()
        {
            InitializeComponent();
            VersionText.Text = AppInfo.Describe();
            Contributors.Text = string.Join(", ", ReadContributors());
        }

        /// <summary>Upstream's contributors.txt, shipped next to the program.</summary>
        public static string[] ReadContributors()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "contributors.txt");
            return File.Exists(path)
                ? File.ReadAllLines(path).Select(a => a.Trim().Trim('\uFEFF')).Where(a => a.Length > 0).ToArray()
                : Array.Empty<string>();
        }

        private void OnProject(object sender, RoutedEventArgs e) => OpenUrl(AppInfo.RepositoryUrl);

        /// <summary>Asks GitHub for the latest release; tests replace it.</summary>
        public Func<System.Threading.Tasks.Task<ReleaseInfo>> CheckForUpdate { get; set; } = () => UpdateChecker.CheckAsync();

        private string releaseUrl;

        private async void OnCheck(object sender, RoutedEventArgs e) => await RunCheck();

        public async System.Threading.Tasks.Task RunCheck()
        {
            CheckButton.IsEnabled = false;
            UpdateText.IsVisible = true;
            UpdateText.Text = "Checking…";
            DownloadButton.IsVisible = false;
            try
            {
                var release = await CheckForUpdate();
                if (release == null)
                {
                    UpdateText.Text = "Couldn't read the latest release from GitHub.";
                }
                else if (release.IsNewer)
                {
                    releaseUrl = release.Url;
                    DownloadButton.IsVisible = true;
                    UpdateText.Text = AppInfo.Version == null
                        ? $"The latest release is {release.Version}."
                        : $"Playnite for Linux {release.Version} is out (you have {AppInfo.Version}).";
                }
                else
                {
                    UpdateText.Text = $"You have the latest release ({release.Version}).";
                }
            }
            catch (Exception ex)
            {
                UpdateText.Text = $"Couldn't reach GitHub: {ex.Message}";
            }
            finally
            {
                CheckButton.IsEnabled = true;
            }
        }

        private void OnDownload(object sender, RoutedEventArgs e)
        {
            if (releaseUrl != null)
            {
                OpenUrl(releaseUrl);
            }
        }

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}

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
            var commit = AppInfo.Commit;
            VersionText.Text = commit == null ? "Development build" : $"Development build {commit}";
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

        private void OnClose(object sender, RoutedEventArgs e) => Close();
    }
}

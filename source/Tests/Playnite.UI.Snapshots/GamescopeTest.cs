using Avalonia.Controls;
using Avalonia.VisualTree;
using Playnite.Linux;
using Playnite.UI.Services;
using Playnite.UI.ViewModels;
using Playnite.UI.Views;
using System.IO;
using System.Linq;

namespace Playnite.UI.Snapshots
{
    internal static partial class Program
    {
        /// <summary>Settings › Gamescope and a game's own choice in Edit Game.</summary>
        private static bool GamescopeTest(PlayniteSession session, LibraryViewModel library, string outDir)
        {
            var ok = true;
            var linux = session.AppSettings.Linux;
            linux.Apply();
            var settings = new SettingsViewModel(session.AppSettings, session.Importer, session.Database);
            var page = settings.AllPages.FirstOrDefault(a => a.IsGamescopePage);
            ok &= Check(page != null && page.Items.Any(a => a.Section == SettingsViewModel.SectionGamescopeSession) && page.Items.Any(a => a.Section == SettingsViewModel.SectionGamescopeGames),
                "Settings has a Gamescope page with the session's and games' options");
            var window = new SettingsWindow { DataContext = settings, Width = 1000, Height = 1500 };
            settings.SelectedPage = page;
            Snapshot(window, Path.Combine(outDir, "settings-gamescope.png"));
            var status = window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(a => a.Name == "GamescopeStatus");
            ok &= Check(status?.IsEffectivelyVisible == true && status.Text.Contains("gamescope"), $"it says whether gamescope is installed ({status?.Text})");

            var runGames = page.Items.OfType<ChoiceSetting>().First(a => a.Title == "Run games in gamescope");
            runGames.IsOn = true;
            var resolution = page.Items.OfType<ChoiceSetting>().First(a => a.Section == SettingsViewModel.SectionGamescopeGames && a.Title == "Game resolution");
            resolution.Selected = resolution.Options.First(a => (string)a.Value == "1280x720");
            var filter = page.Items.OfType<ChoiceSetting>().First(a => a.Title == "Upscaling");
            filter.Selected = filter.Options.First(a => Equals(a.Value, GamescopeFilter.Fsr));
            var limit = page.Items.OfType<ChoiceSetting>().First(a => a.Section == SettingsViewModel.SectionGamescopeSession && a.Title == "Frame limit");
            limit.Selected = limit.Options.First(a => Equals(a.Value, 60));
            ok &= Check(linux.RunGamesInGamescope && linux.GamescopeGameOptions.GameWidth == 1280 && linux.GamescopeGameOptions.Filter == GamescopeFilter.Fsr
                && linux.GamescopeSession.FrameLimit == 60, "its options change the settings");
            ok &= Check(string.Join(" ", Gamescope.SessionArguments(linux.GamescopeSession, false)) == "-e -r 60", "and the session's command line");
            settings.Cancel();
            linux = session.AppSettings.Linux; // Cancel puts back a copy of the settings as they were
            ok &= Check(!linux.RunGamesInGamescope && linux.GamescopeGameOptions.GameWidth == 0 && linux.GamescopeSession.FrameLimit == 0 && Gamescope.Settings == linux,
                $"Cancel puts them back ({linux.RunGamesInGamescope}, {linux.GamescopeGameOptions.GameWidth}, {linux.GamescopeSession.FrameLimit})");
            window.Close();

            var game = library.AllGames.First();
            var editor = new EditGameWindow { DataContext = library.CreateEditor(game.Id), AppSettings = session.AppSettings };
            var model = (EditGameViewModel)editor.DataContext;
            ok &= Check(model.GamescopeChoice == 0 && model.GamescopeChoices[0] == "As in Settings (off)", "Edit Game › Advanced has the game's gamescope choice");
            model.GamescopeChoice = 1;
            model.Save();
            ok &= Check(Gamescope.GetGameChoice(linux, game.Id) == true, "a game can always run in gamescope");
            var again = library.CreateEditor(game.Id);
            ok &= Check(again.GamescopeChoice == 1, "and the choice shows next time");
            again.GamescopeChoice = 0;
            again.Save();
            ok &= Check(Gamescope.GetGameChoice(linux, game.Id) == null && !linux.GamescopeGames.ContainsKey(game.Id), "back to following Settings");
            return ok;
        }
    }
}

using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Playnite.UI.Services
{
    /// <summary>A theme to pick in Settings: the built-in look (no manifest) or one from a Themes folder.</summary>
    public sealed record ThemeChoice(string Id, string Name, ThemeManifest Manifest)
    {
        public bool IsDefault => Manifest == null;
    }

    /// <summary>
    /// Themes for the Linux port. Upstream's themes are WPF XAML and can't load here, so a theme is a folder
    /// with upstream's theme.yaml (Id, Name, Author, Version, Mode, ThemeApiVersion 3.x) and a Theme.axaml:
    /// Avalonia styles, or just a resource dictionary, that override the Pn* (desktop) or Fs* (fullscreen)
    /// colours and fonts by key, and may restyle anything else. Folders: Themes/Desktop and Themes/Fullscreen,
    /// in the user data folder and next to the program (built-in themes).
    /// </summary>
    public static class Themes
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        public const string StylesFileName = "Theme.axaml";

        public static string DefaultId(ApplicationMode mode) =>
            mode == ApplicationMode.Desktop ? ThemeManager.DefaultDesktopThemeId : ThemeManager.DefaultFullscreenThemeId;

        /// <summary>The built-in look first, then the themes found, by name. Incompatible ones (upstream's WPF themes) are left out.</summary>
        public static IReadOnlyList<ThemeChoice> Available(ApplicationMode mode)
        {
            var choices = new List<ThemeChoice> { new(DefaultId(mode), "Default", null) };
            try
            {
                choices.AddRange(ThemeManager.GetAvailableThemes(mode)
                    .Where(a => a.IsCompatible && a.Mode == mode && a.Id != DefaultId(mode) && File.Exists(Path.Combine(a.DirectoryPath, StylesFileName)))
                    .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(a => new ThemeChoice(a.Id, a.Name.IsNullOrWhiteSpace() ? a.Id : a.Name, a)));
            }
            catch (Exception e)
            {
                logger.Error(e, "Failed to list themes.");
            }

            return choices;
        }

        /// <summary>Upstream themes found that can't be used here (WPF), so Settings can say why they're missing.</summary>
        public static IReadOnlyList<string> Incompatible(ApplicationMode mode)
        {
            try
            {
                return ThemeManager.GetAvailableThemes(mode).Where(a => !a.IsCompatible).Select(a => a.Name ?? a.Id).ToList();
            }
            catch
            {
                return Array.Empty<string>();
            }
        }

        /// <summary>Reads a theme's Theme.axaml. Throws with the reason when it can't be used.</summary>
        public static IStyle Load(ThemeManifest manifest)
        {
            var file = Path.Combine(manifest.DirectoryPath, StylesFileName);
            var root = AvaloniaRuntimeXamlLoader.Load(File.ReadAllText(file), typeof(Themes).Assembly, null, new Uri(file), false);
            return root switch
            {
                IStyle style => style,
                ResourceDictionary resources => new Styles { Resources = resources },
                _ => throw new InvalidDataException($"{StylesFileName} must hold <Styles> or <ResourceDictionary>, not {root?.GetType().Name ?? "nothing"}.")
            };
        }

        /// <summary>
        /// Loads the theme with this id for a mode: null for the built-in look (or an id not found). A theme that
        /// fails to load gives null and the reason in <paramref name="error"/>.
        /// </summary>
        public static IStyle Resolve(ApplicationMode mode, string id, out string error)
        {
            error = null;
            var choice = Available(mode).FirstOrDefault(a => a.Id == id);
            if (choice == null || choice.IsDefault)
            {
                return null;
            }

            try
            {
                return Load(choice.Manifest);
            }
            catch (Exception e)
            {
                logger.Error(e, $"Failed to load theme {choice.Id} from {choice.Manifest.DirectoryPath}.");
                error = $"The theme \"{choice.Name}\" couldn't be loaded, so the default look is used: {e.Message}";
                return null;
            }
        }
    }
}

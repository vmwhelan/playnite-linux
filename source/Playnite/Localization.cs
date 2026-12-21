using Playnite.Common;
using Playnite.SDK;
using Playnite.Settings;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite
{
    public class PlayniteLanguage
    {
        public int TranslatedPercentage
        {
            get; set;
        } = -1;

        public string LocaleString
        {
            get; set;
        }

        public string Id
        {
            get; set;
        }

        public string DisplayString
        {
            get => ToString();
        }

        public override string ToString()
        {
            if (TranslatedPercentage == -1 || TranslatedPercentage == 100)
            {
                return LocaleString;
            }
            else
            {
                return $"{LocaleString}   ({Id}, {TranslatedPercentage}%)";
            }
        }
    }

    public static class Localization
    {
        private static ILogger logger = LogManager.GetLogger();
        public const string SourceLanguageId = "english";

        public static List<PlayniteLanguage> AvailableLanguages
        {
            get
            {
                return GetLanguagesFromFolder(PlaynitePaths.LocalizationsPath);
            }
        }

        public static string CurrentLanguage
        {
            get; private set;
        } = SourceLanguageId;

        public static CultureInfo ApplicationLanguageCultureInfo
        {
            get; private set;
        } = CultureInfo.CurrentCulture;

        public static bool IsRightToLeft
        {
            get
            {
                return ApplicationLanguageCultureInfo.TextInfo.IsRightToLeft;
            }
        }

        public static List<PlayniteLanguage> GetLanguagesFromFolder(string path)
        {
            var coverage = Serialization.FromJsonFile<Dictionary<string, int>>(PlaynitePaths.LocalizationsStatusPath);
            var langs = new List<PlayniteLanguage>() {
                new PlayniteLanguage()
                {
                    Id = SourceLanguageId,
                    LocaleString = "English"
                }
            };

            if (!Directory.Exists(path))
            {
                return langs;
            }

            foreach (var file in Directory.GetFiles(path, "*.xaml"))
            {
                if (!Regex.IsMatch(file, "[a-zA-Z]+_[a-zA-Z]+"))
                {
                    continue;
                }

                var fileCode = Path.GetFileNameWithoutExtension(file);
                if (!coverage.TryGetValue(fileCode.Replace('_', '-'), out var lngCov))
                {
                    coverage.TryGetValue(fileCode.Split('_')[0], out lngCov);
                }

                var langPath = Path.Combine(path, file);
                var localeString = "";
                try
                {
                    foreach (var line in File.ReadLines(langPath, Encoding.UTF8))
                    {
                        var match = Regex.Match(line, @"LanguageName""\>(.+)\<");
                        if (match.Success)
                        {
                            localeString = match.Groups[1].Value;
                            break;
                        }
                    }
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, $"Failed to parse localization file {file}");
                    continue;
                }

                langs.Add(new PlayniteLanguage()
                {
                    Id = Path.GetFileNameWithoutExtension(langPath),
                    LocaleString = localeString,
                    TranslatedPercentage = lngCov
                });
            }

            return langs.OrderBy(a => a.LocaleString).ToList();
        }

        // Linux port: localization files stay in upstream's XAML format, but are read
        // as XML into a dictionary instead of being merged into WPF resources.
        private static readonly object stringsLock = new object();
        private static Dictionary<string, string> sourceStrings = new Dictionary<string, string>();
        private static Dictionary<string, string> languageStrings = new Dictionary<string, string>();
        private static readonly Dictionary<string, string> addonStrings = new Dictionary<string, string>();

        /// <summary>Raised after the language changes so the UI can refresh bound text.</summary>
        public static event EventHandler LanguageChanged;

        private static readonly System.Xml.Linq.XNamespace xamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

        /// <summary>Reads x:Key/value pairs from a localization XAML file. Empty values are skipped.</summary>
        public static Dictionary<string, string> ParseStringsFile(string path)
        {
            var result = new Dictionary<string, string>();
            var doc = System.Xml.Linq.XDocument.Load(path);
            foreach (var element in doc.Root.Elements())
            {
                var key = (string)element.Attribute(xamlNs + "Key");
                if (key != null && !element.Value.IsNullOrEmpty())
                {
                    result[key] = element.Value;
                }
            }

            return result;
        }

        /// <summary>Loads the English source strings (LocSource.xaml). Call once at startup.</summary>
        public static void LoadSourceStrings(string locSourcePath)
        {
            var strings = ParseStringsFile(locSourcePath);
            lock (stringsLock)
            {
                sourceStrings = strings;
            }
        }

        /// <summary>Gets a localized string, falling back to English, or null when the key is unknown.</summary>
        public static string GetString(string key)
        {
            lock (stringsLock)
            {
                if (languageStrings.TryGetValue(key, out var value) ||
                    addonStrings.TryGetValue(key, out value) ||
                    sourceStrings.TryGetValue(key, out value))
                {
                    return value;
                }
            }

            return null;
        }

        public static void SetLanguage(string language)
        {
            var strings = new Dictionary<string, string>();
            var langFile = Path.Combine(PlaynitePaths.LocalizationsPath, language + ".xaml");
            if (File.Exists(langFile) && language != SourceLanguageId)
            {
                try
                {
                    // Untranslated strings are imported as empty entries by Crowdin;
                    // ParseStringsFile drops them so English is shown instead.
                    strings = ParseStringsFile(langFile);
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, $"Failed to parse localization file {langFile}");
                    return;
                }

                ApplicationLanguageCultureInfo = new CultureInfo(language.Replace("_", "-"), false);
            }
            else
            {
                ApplicationLanguageCultureInfo = new CultureInfo("en-US", false); // english is the default language
            }

            lock (stringsLock)
            {
                languageStrings = strings;
            }

            CurrentLanguage = language;
            LanguageChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void LoadAddonLocalization(string addonDir)
        {
            void loadStrings(string xamlPath)
            {
                try
                {
                    var strings = ParseStringsFile(xamlPath);
                    lock (stringsLock)
                    {
                        foreach (var pair in strings)
                        {
                            addonStrings[pair.Key] = pair.Value;
                        }
                    }
                }
                catch (Exception e) when (!PlayniteEnvironment.ThrowAllErrors)
                {
                    logger.Error(e, $"Failed to parse localization file {xamlPath}");
                }
            }

            var localDir = Path.Combine(addonDir, PlaynitePaths.LocalizationsDirName);
            if (!Directory.Exists(localDir))
            {
                return;
            }

            var enXaml = Path.Combine(localDir, "en_US.xaml");
            if (!File.Exists(enXaml))
            {
                return;
            }

            loadStrings(enXaml);
            if (CurrentLanguage != "english" && CurrentLanguage != "en_US")
            {
                var langXaml = Path.Combine(localDir, $"{CurrentLanguage}.xaml");
                if (File.Exists(langXaml))
                {
                    loadStrings(langXaml);
                }
            }
        }
    }
}

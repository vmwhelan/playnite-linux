using Playnite.SDK;
using Playnite.Settings;
using System.Collections.Generic;
using System.IO;

namespace Playnite.Tests
{
    // Linux port of upstream TestResourceProvider: reads LocSource.xaml as XML.
    public class TestResourceProvider : IResourceProvider
    {
        private readonly Dictionary<string, string> engStrings;

        public static readonly TestResourceProvider Instance = new TestResourceProvider();

        public TestResourceProvider()
        {
            var engSource = Path.Combine(PlaynitePaths.LocalizationsPath, PlaynitePaths.EngLocSourceFileName);
            engStrings = File.Exists(engSource) ? Localization.ParseStringsFile(engSource) : new Dictionary<string, string>();
        }

        public object GetResource(string key)
        {
            return null;
        }

        public string GetString(string key)
        {
            return engStrings.TryGetValue(key, out var value) ? value : key;
        }
    }
}

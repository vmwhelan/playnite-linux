using NUnit.Framework;
using Playnite.Common;
using Playnite.SDK;
using System.Reflection;

namespace Playnite.Tests
{
    // Linux port of upstream TestsSetupClass: no WPF Application (pack:// scheme) needed.
    [SetUpFixture]
    public class TestsSetupClass
    {
        public static void OneTimeSetUp()
        {
            FileSystem.CreateDirectory(PlayniteTests.TempPath, true);
            // Keep the log and any settings files out of the user's real ~/.local/share/playnite.
            PlaynitePaths.UpdateUserDataDir(System.IO.Path.Combine(PlayniteTests.TempPath, "userdata"));
            NLogLogger.IsTraceEnabled = true;
            PlayniteSettings.ConfigureLogger();
            SDK.Data.Serialization.Init(new DataSerializer());
            SDK.Data.SQLite.Init((a, b) => new Sqlite(a, b));
            ResourceProvider.SetGlobalProvider(TestResourceProvider.Instance);
            Assert.AreEqual("Filters", ResourceProvider.GetString(LOC.Filters));
        }

        [OneTimeSetUp]
        public void GlobalSetup()
        {
            PlayniteTests.SetEntryAssembly(Assembly.GetExecutingAssembly());
            OneTimeSetUp();
        }
    }
}

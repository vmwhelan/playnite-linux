using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using YamlDotNet.RepresentationModel;

namespace Playnite.Libraries
{
    /// <summary>
    /// Programs added to Bottles (native or Flatpak): every bottle's bottle.yml lists them under
    /// External_Programs. Files are only read. Games start through bottles-cli, so the bottle's
    /// runner, DXVK and environment apply; Playnite follows the game by its folder (Wine processes
    /// resolve to their .exe). Upstream Playnite has no Bottles library, so the id is this port's own.
    /// </summary>
    public class BottlesLibrary : LocalLibraryPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        public static readonly Guid PluginId = Guid.Parse("6b0b3d9e-1f43-4b8e-9a8c-b0771e5b0771");
        public const string FlatpakId = "com.usebottles.bottles";

        private readonly (string dataDir, bool flatpak)[] candidates;
        private (string dataDir, bool flatpak)? found;
        private bool searched;

        public override Guid Id => PluginId;
        public override string Name => "Bottles";

        public BottlesLibrary() : this(null)
        {
        }

        /// <param name="dataDir">Bottles' data folder (the one with bottles/ and data.yml); null to find it.</param>
        public BottlesLibrary(string dataDir, bool flatpak = false)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            candidates = dataDir != null
                ? new[] { (dataDir, flatpak) }
                : new[]
                {
                    (Path.Combine(xdgData.IsNullOrEmpty() ? Path.Combine(home, ".local/share") : xdgData, "bottles"), false),
                    (Path.Combine(home, ".var/app", FlatpakId, "data/bottles"), true)
                };
        }

        private (string dataDir, bool flatpak)? Location
        {
            get
            {
                if (!searched)
                {
                    searched = true;
                    found = candidates.Where(a => Directory.Exists(Path.Combine(a.dataDir, "bottles")) || File.Exists(Path.Combine(a.dataDir, "data.yml")))
                        .Cast<(string, bool)?>().FirstOrDefault();
                }

                return found;
            }
        }

        public override bool IsAvailable => Location != null;

        /// <summary>A bottle: its name (what bottles-cli -b takes) and folder.</summary>
        public class Bottle
        {
            public string Name;
            public string Folder;
            public YamlMappingNode Config;
        }

        /// <summary>A program in a bottle's External_Programs.</summary>
        public class BottleProgram
        {
            public Bottle Bottle;
            public string Id;
            public string Name;
            public string Executable;
            public string Folder;
        }

        private static YamlMappingNode LoadYaml(string path)
        {
            using var reader = new StreamReader(path);
            var yaml = new YamlStream();
            yaml.Load(reader);
            return yaml.Documents.FirstOrDefault()?.RootNode as YamlMappingNode;
        }

        private static YamlNode Child(YamlMappingNode node, string key) =>
            node != null && node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

        private static string Scalar(YamlMappingNode node, string key) =>
            (Child(node, key) as YamlScalarNode)?.Value is string value && value.Length > 0 && value != "null" && value != "~" ? value : null;

        private static bool Flag(YamlMappingNode node, string key) =>
            string.Equals(Scalar(node, key), "true", StringComparison.OrdinalIgnoreCase);

        /// <summary>Bottles in bottles/ plus those kept elsewhere (data.yml custom_bottles).</summary>
        public IReadOnlyList<Bottle> GetBottles()
        {
            var bottles = new List<Bottle>();
            var dataDir = Location?.dataDir;
            if (dataDir == null)
            {
                return bottles;
            }

            var folders = new List<string>();
            var standard = Path.Combine(dataDir, "bottles");
            if (Directory.Exists(standard))
            {
                folders.AddRange(Directory.GetDirectories(standard).OrderBy(a => a, StringComparer.Ordinal));
            }

            var dataYml = Path.Combine(dataDir, "data.yml");
            if (File.Exists(dataYml))
            {
                try
                {
                    if (Child(LoadYaml(dataYml), "custom_bottles") is YamlMappingNode custom)
                    {
                        folders.AddRange(custom.Children.Values.OfType<YamlScalarNode>().Select(a => a.Value).Where(a => !a.IsNullOrEmpty()));
                    }
                }
                catch (Exception e)
                {
                    logger.Warn(e, $"Failed to read {dataYml}.");
                    AddScanWarning($"Couldn't read Bottles' list of bottles kept elsewhere ({e.Message}).");
                }
            }

            foreach (var folder in folders.Distinct())
            {
                var file = Path.Combine(folder, "bottle.yml");
                if (!File.Exists(file))
                {
                    continue;
                }

                try
                {
                    var config = LoadYaml(file);
                    bottles.Add(new Bottle { Name = Scalar(config, "Name") ?? Path.GetFileName(folder), Folder = folder, Config = config });
                }
                catch (Exception e)
                {
                    logger.Warn(e, $"Failed to read {file}.");
                    AddScanWarning($"Couldn't read the bottle in {folder} ({e.Message}).");
                }
            }

            return bottles;
        }

        public static IEnumerable<BottleProgram> GetPrograms(Bottle bottle)
        {
            if (Child(bottle.Config, "External_Programs") is not YamlMappingNode programs)
            {
                yield break;
            }

            foreach (var (key, value) in programs.Children)
            {
                if (value is not YamlMappingNode program || Flag(program, "removed"))
                {
                    continue;
                }

                var executable = Scalar(program, "path");
                var name = Scalar(program, "name") ?? Path.GetFileNameWithoutExtension(Scalar(program, "executable") ?? executable ?? string.Empty);
                if (name.IsNullOrEmpty())
                {
                    continue;
                }

                yield return new BottleProgram
                {
                    Bottle = bottle,
                    Id = Scalar(program, "id") ?? (key as YamlScalarNode)?.Value ?? name,
                    Name = name.Trim(),
                    Executable = executable,
                    Folder = Scalar(program, "folder") ?? (executable.IsNullOrEmpty() ? null : Path.GetDirectoryName(executable))
                };
            }
        }

        /// <summary>Playnite's game id: the bottle and the program's id in it.</summary>
        public static string GameIdOf(BottleProgram program) => $"{program.Bottle.Name}/{program.Id}";

        /// <summary>Covers picked in Bottles' Library view (library.yml "grid:" thumbnails), by game id.</summary>
        private Dictionary<string, string> ReadCovers(IReadOnlyList<Bottle> bottles)
        {
            var covers = new Dictionary<string, string>();
            var file = Location?.dataDir is string dataDir ? Path.Combine(dataDir, "library.yml") : null;
            if (file == null || !File.Exists(file))
            {
                return covers;
            }

            try
            {
                var root = LoadYaml(file);
                foreach (var entry in root?.Children.Values.OfType<YamlMappingNode>() ?? Enumerable.Empty<YamlMappingNode>())
                {
                    var bottleName = Scalar(Child(entry, "bottle") as YamlMappingNode, "name");
                    var bottle = bottles.FirstOrDefault(a => a.Name == bottleName);
                    var thumbnail = Scalar(entry, "thumbnail");
                    var id = Scalar(entry, "id");
                    if (bottle == null || id == null || thumbnail == null || !thumbnail.StartsWith("grid:", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var path = Path.Combine(bottle.Folder, "grids", thumbnail.Substring("grid:".Length));
                    if (File.Exists(path))
                    {
                        covers[$"{bottle.Name}/{id}"] = path;
                    }
                }
            }
            catch (Exception e)
            {
                logger.Warn(e, $"Failed to read {file}.");
            }

            return covers;
        }

        protected override IEnumerable<GameMetadata> Scan(CancellationToken cancelToken)
        {
            var bottles = GetBottles();
            var covers = ReadCovers(bottles);
            var games = new List<GameMetadata>();
            foreach (var program in bottles.SelectMany(GetPrograms))
            {
                cancelToken.ThrowIfCancellationRequested();
                var id = GameIdOf(program);
                var installed = program.Executable.IsNullOrEmpty() || File.Exists(program.Executable);
                games.Add(new GameMetadata
                {
                    GameId = id,
                    Name = program.Name,
                    IsInstalled = installed,
                    InstallDirectory = program.Folder,
                    Source = new MetadataNameProperty("Bottles"),
                    Platforms = new HashSet<MetadataProperty> { new MetadataSpecProperty("pc_windows") },
                    CoverImage = covers.TryGetValue(id, out var cover) ? new MetadataFile(cover) : null
                });
            }

            return games;
        }

        private BottleProgram Find(Game game) =>
            GetBottles().SelectMany(GetPrograms).FirstOrDefault(a => GameIdOf(a) == game.GameId);

        public override bool? IsGameInstalled(Game game)
        {
            if (!IsAvailable)
            {
                return null;
            }

            var program = Find(game);
            return program != null && (program.Executable.IsNullOrEmpty() || File.Exists(program.Executable));
        }

        /// <summary>Quotes one argument for a .NET argument string.</summary>
        private static string Quote(string value)
        {
            var text = new StringBuilder("\"");
            var backslashes = 0;
            foreach (var c in value)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                text.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes);
                backslashes = 0;
                text.Append(c);
            }

            return text.Append('\\', backslashes * 2).Append('"').ToString();
        }

        /// <summary>The program and its arguments: bottles-cli, or bottles-cli inside the Flatpak.</summary>
        public (string path, string arguments) GetCommand(string bottle, string program)
        {
            var run = $"run -b {Quote(bottle)} -p {Quote(program)}";
            return Location?.flatpak == true
                ? ("flatpak", $"run --command=bottles-cli {FlatpakId} {run}")
                : ("bottles-cli", run);
        }

        public override bool CanOpenClient => IsAvailable;

        public override void OpenClient()
        {
            if (Location?.flatpak == true)
            {
                ProcessStarter.StartProcess("flatpak", $"run {FlatpakId}");
            }
            else
            {
                ProcessStarter.StartProcess("bottles");
            }
        }

        public override AutomaticPlayController GetPlayController(Game game)
        {
            var program = Find(game);
            var slash = game.GameId?.IndexOf('/') ?? -1;
            var bottle = program?.Bottle.Name ?? (slash > 0 ? game.GameId.Substring(0, slash) : null);
            if (bottle == null)
            {
                return null;
            }

            var (path, arguments) = GetCommand(bottle, program?.Name ?? game.Name);
            var folder = program?.Folder ?? game.InstallDirectory;
            var trackDir = !folder.IsNullOrEmpty() && Directory.Exists(folder);
            return new AutomaticPlayController(game)
            {
                Name = "Play",
                Type = AutomaticPlayActionType.File,
                Path = path,
                Arguments = arguments,
                TrackingMode = trackDir ? TrackingMode.Directory : TrackingMode.Process,
                TrackingPath = trackDir ? folder : null
            };
        }
    }
}

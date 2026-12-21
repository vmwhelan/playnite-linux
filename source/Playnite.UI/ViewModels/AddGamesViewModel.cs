using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Common;
using Playnite.Linux;
using Playnite.UI.Services;
using System;
using System.Collections.Generic;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.ViewModels
{
    /// <summary>One program in Select Games to Import.</summary>
    public partial class ProgramRow : ObservableObject
    {
        public ProgramRow(FoundProgram program, bool isImported)
        {
            Program = program;
            IsImported = isImported;
        }

        public FoundProgram Program { get; }
        public bool IsImported { get; }
        public string Name => Program.Name;
        public string DisplayPath => Program.DisplayPath;

        [ObservableProperty]
        private bool import;

        private Bitmap icon;
        private bool iconRequested;

        /// <summary>The application's icon, loaded when the row is first shown.</summary>
        public Bitmap Icon
        {
            get
            {
                if (!iconRequested)
                {
                    iconRequested = true;
                    LoadIcon();
                }

                return icon;
            }
        }

        private async void LoadIcon()
        {
            if (Program.IconPath.IsNullOrEmpty())
            {
                return;
            }

            icon = await ImageLoader.LoadAsync(Program.IconPath, 32);
            OnPropertyChanged(nameof(Icon));
        }
    }

    /// <summary>
    /// Upstream's "Select Games to Import" (Add Game › Scan Automatically…): pick a program, scan a
    /// folder, or list installed applications, then add the checked ones as games.
    /// </summary>
    public partial class AddGamesViewModel : ObservableObject
    {
        private readonly LibraryViewModel library;
        private readonly HashSet<string> imported;
        private readonly List<ProgramRow> all = new();
        private bool listsApplications;

        public AddGamesViewModel(LibraryViewModel library)
        {
            this.library = library;
            imported = library.ImportedProgramKeys();
        }

        /// <summary>Where installed applications come from (tests replace it).</summary>
        public Func<CancellationToken, List<FoundProgram>> ApplicationSource { get; set; } = token => ProgramScanner.ReadApplications(cancelToken: token);

        /// <summary>The rows shown: all found programs, less imported ones and non-games when those filters are on.</summary>
        public ObservableCollection<ProgramRow> Rows { get; } = new();

        [ObservableProperty]
        private bool hideImported = true;

        /// <summary>For installed applications: only those that call themselves games.</summary>
        [ObservableProperty]
        private bool gamesOnly = true;

        [ObservableProperty]
        private bool showGamesOnly;

        [ObservableProperty]
        private string statusText;

        [ObservableProperty]
        private bool isBusy;

        private CancellationTokenSource scan;

        partial void OnHideImportedChanged(bool value) => Refresh();
        partial void OnGamesOnlyChanged(bool value) => Refresh();

        /// <summary>The header check box: checks or clears every row shown.</summary>
        public bool? MarkAll
        {
            get
            {
                var marked = Rows.Count(a => a.Import);
                return marked == 0 ? false : marked == Rows.Count ? true : null;
            }
            set
            {
                foreach (var row in Rows)
                {
                    row.Import = value == true;
                }

                OnPropertyChanged();
            }
        }

        public int CheckedCount => Rows.Count(a => a.Import);
        public bool HasChecked => CheckedCount > 0;

        private void Refresh()
        {
            foreach (var row in Rows)
            {
                row.PropertyChanged -= OnRowChanged;
            }

            Rows.Clear();
            foreach (var row in all.Where(a => (!HideImported || !a.IsImported) && (!listsApplications || !GamesOnly || a.Program.IsGame)))
            {
                row.PropertyChanged += OnRowChanged;
                Rows.Add(row);
            }

            var hidden = all.Count - Rows.Count;
            StatusText = all.Count == 0 ? "Nothing found."
                : hidden > 0 ? $"{Rows.Count} shown, {hidden} hidden by the filters." : $"{Rows.Count} found.";
            OnPropertyChanged(nameof(MarkAll));
            OnPropertyChanged(nameof(CheckedCount));
            OnPropertyChanged(nameof(HasChecked));
        }

        private void OnRowChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            OnPropertyChanged(nameof(MarkAll));
            OnPropertyChanged(nameof(CheckedCount));
            OnPropertyChanged(nameof(HasChecked));
        }

        private ProgramRow Row(FoundProgram program) =>
            new ProgramRow(program, imported.Contains(LibraryViewModel.ProgramKey(program.Path, program.Arguments)));

        private void Show(IEnumerable<FoundProgram> programs, bool applications)
        {
            listsApplications = applications;
            ShowGamesOnly = applications;
            all.Clear();
            all.AddRange(programs.Select(Row));
            Refresh();
        }

        /// <summary>Browse…: one program, added to the list checked.</summary>
        public void AddFile(string path)
        {
            var program = new FoundProgram
            {
                Name = ProgramScanner.GuessName(path),
                Path = path,
                WorkDir = Path.GetDirectoryName(path),
                Kind = ProgramKind.File
            };
            var row = Row(program);
            row.Import = true;
            all.Insert(0, row);
            if (!row.IsImported || !HideImported)
            {
                Refresh();
            }
            else
            {
                StatusText = $"{program.Name} is already in the library (untick Hide imported to see it).";
            }
        }

        public Task ScanFolder(string folder) =>
            Run($"Scanning {folder}…", token => ProgramScanner.ScanFolder(folder, token), applications: false);

        /// <summary>Detect Installed: applications from desktop entries. <paramref name="flatpakOnly"/> is the Flatpak menu item (upstream: Microsoft Store apps).</summary>
        public Task DetectInstalled(bool flatpakOnly = false) =>
            Run("Looking for installed applications…",
                token => ApplicationSource(token).Where(a => !flatpakOnly || a.Kind == ProgramKind.Flatpak).ToList(),
                applications: true, gamesFilter: !flatpakOnly);

        private async Task Run(string status, Func<CancellationToken, List<FoundProgram>> find, bool applications, bool gamesFilter = true)
        {
            scan?.Cancel();
            scan = new CancellationTokenSource();
            var token = scan.Token;
            IsBusy = true;
            StatusText = status;
            try
            {
                var found = await Task.Run(() => find(token), token);
                Show(found, applications);
                if (!gamesFilter)
                {
                    ShowGamesOnly = false;
                    listsApplications = false;
                    Refresh();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                StatusText = $"Couldn't scan: {e.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        public void Cancel() => scan?.Cancel();

        /// <summary>Add Games: the checked programs become games.</summary>
        public List<Playnite.SDK.Models.Game> AddChecked()
        {
            var chosen = Rows.Where(a => a.Import).Select(a => a.Program).ToList();
            return chosen.Count == 0 ? new List<Playnite.SDK.Models.Game>() : library.AddPrograms(chosen);
        }
    }
}

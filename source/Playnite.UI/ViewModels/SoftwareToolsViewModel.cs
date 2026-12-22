using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Database;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>One tool being edited (a copy until Save).</summary>
    public partial class SoftwareToolRow : ObservableObject
    {
        public Guid Id { get; }
        public bool IsScript { get; }

        [ObservableProperty] private string name;
        [ObservableProperty] private string path;
        [ObservableProperty] private string arguments;
        [ObservableProperty] private string workingDir;

        public SoftwareToolRow(AppSoftware tool)
        {
            Id = tool.Id;
            IsScript = tool.AppType == AppSoftwareType.Script;
            name = tool.Name;
            path = tool.Path;
            arguments = tool.Arguments;
            workingDir = tool.WorkingDir;
        }
    }

    /// <summary>
    /// Upstream's Library › Software Tools: programs kept in the library and started from the Tools menu (an editor
    /// like Configure Emulators: list on the left, the selected tool on the right, Save/Cancel).
    /// </summary>
    public partial class SoftwareToolsViewModel : ObservableObject
    {
        private readonly GameDatabase database;

        public ObservableCollection<SoftwareToolRow> Tools { get; }

        [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasTool))] private SoftwareToolRow selectedTool;

        public bool HasTool => SelectedTool != null;

        public SoftwareToolsViewModel(GameDatabase database)
        {
            this.database = database;
            Tools = new ObservableCollection<SoftwareToolRow>(database.SoftwareApps
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Select(a => new SoftwareToolRow(a)));
            selectedTool = Tools.FirstOrDefault();
        }

        public void AddTool()
        {
            var row = new SoftwareToolRow(new AppSoftware("New tool"));
            Tools.Add(row);
            SelectedTool = row;
        }

        public void RemoveTool()
        {
            if (SelectedTool == null)
            {
                return;
            }

            var index = Tools.IndexOf(SelectedTool);
            Tools.Remove(SelectedTool);
            SelectedTool = Tools.Count == 0 ? null : Tools[Math.Min(index, Tools.Count - 1)];
        }

        public void Save()
        {
            static string Text(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            var keep = Tools.Select(a => a.Id).ToHashSet();
            using (database.BufferedUpdate())
            {
                foreach (var gone in database.SoftwareApps.Where(a => !keep.Contains(a.Id)).ToList())
                {
                    database.SoftwareApps.Remove(gone);
                }

                foreach (var row in Tools)
                {
                    var existing = database.SoftwareApps[row.Id];
                    var tool = existing ?? new AppSoftware { Id = row.Id };
                    tool.Name = Text(row.Name) ?? "Tool";
                    tool.Path = Text(row.Path);
                    tool.Arguments = Text(row.Arguments);
                    tool.WorkingDir = Text(row.WorkingDir);
                    if (existing == null)
                    {
                        database.SoftwareApps.Add(tool);
                    }
                    else
                    {
                        database.SoftwareApps.Update(tool);
                    }
                }
            }
        }
    }
}

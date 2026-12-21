using CommunityToolkit.Mvvm.ComponentModel;
using Playnite.Database;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    public record GroupingOption(GroupableField Field, string Name);

    /// <summary>A group's header row in the game lists; click to collapse or expand.</summary>
    public partial class GameGroupHeader : ObservableObject
    {
        public string Key { get; }
        public string Title { get; }
        public int Count { get; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Chevron))]
        private bool isCollapsed;

        public string Chevron => IsCollapsed ? "▸" : "▾";

        /// <summary>Pinned to the top of the list (right-click the header).</summary>
        [ObservableProperty]
        private bool isPinned;

        /// <summary>A header in the grid spans the row: the list's width less padding and scroll bar.</summary>
        public static readonly Avalonia.Data.Converters.FuncValueConverter<double, double> RowWidth = new(width => Math.Max(0, width - 52));

        public GameGroupHeader(string key, string title, int count, bool collapsed)
        {
            Key = key;
            Title = title;
            Count = count;
            isCollapsed = collapsed;
        }
    }

    /// <summary>
    /// Upstream's "group by": which groups a game belongs to for each groupable field.
    /// Games with several values (genres, platforms...) appear in each of their groups, and
    /// games with none in a "No …" group at the end, as upstream does.
    /// </summary>
    public class GameGrouping
    {
        /// <summary>A group a game falls in. Order sorts the groups; equal orders sort by title.</summary>
        public record struct Group(string Key, string Title, long Order);

        private const long Last = long.MaxValue;
        private readonly GameDatabase db;
        private readonly Func<Guid, string> libraryName;

        public static IReadOnlyList<GroupingOption> Options { get; } = new[]
        {
            new GroupingOption(GroupableField.None, "Don't group"),
            new GroupingOption(GroupableField.Library, "Library"),
            new GroupingOption(GroupableField.Source, "Source"),
            new GroupingOption(GroupableField.Platform, "Platform"),
            new GroupingOption(GroupableField.InstallationStatus, "Installation status"),
            new GroupingOption(GroupableField.Genre, "Genre"),
            new GroupingOption(GroupableField.Developer, "Developer"),
            new GroupingOption(GroupableField.Publisher, "Publisher"),
            new GroupingOption(GroupableField.ReleaseYear, "Release year"),
            new GroupingOption(GroupableField.Category, "Category"),
            new GroupingOption(GroupableField.Tag, "Tag"),
            new GroupingOption(GroupableField.Feature, "Feature"),
            new GroupingOption(GroupableField.Series, "Series"),
            new GroupingOption(GroupableField.AgeRating, "Age rating"),
            new GroupingOption(GroupableField.Region, "Region"),
            new GroupingOption(GroupableField.CompletionStatus, "Completion status"),
            new GroupingOption(GroupableField.LastActivity, "Last played"),
            new GroupingOption(GroupableField.RecentActivity, "Recent activity"),
            new GroupingOption(GroupableField.Added, "Date added"),
            new GroupingOption(GroupableField.Modified, "Date modified"),
            new GroupingOption(GroupableField.PlayTime, "Time played"),
            new GroupingOption(GroupableField.UserScore, "User score"),
            new GroupingOption(GroupableField.CriticScore, "Critic score"),
            new GroupingOption(GroupableField.CommunityScore, "Community score"),
            new GroupingOption(GroupableField.InstallSize, "Install size"),
            new GroupingOption(GroupableField.InstallDrive, "Install drive"),
            new GroupingOption(GroupableField.Name, "Name"),
        };

        public static string NameOf(GroupableField field) => Options.FirstOrDefault(a => a.Field == field)?.Name ?? field.ToString();

        /// <summary>Today, for date buckets; tests set it.</summary>
        public Func<DateTime> Now { get; set; } = () => DateTime.Now;

        public GameGrouping(GameDatabase db, Func<Guid, string> libraryName)
        {
            this.db = db;
            this.libraryName = libraryName;
        }

        public IEnumerable<Group> GroupsOf(Game game, GroupableField field)
        {
            switch (field)
            {
                case GroupableField.Library:
                    var library = game.PluginId == Guid.Empty ? null : libraryName(game.PluginId);
                    return new[] { library == null ? new Group("none", "Playnite (added by you)", Last) : new Group(game.PluginId.ToString(), library, 0) };
                case GroupableField.Source:
                    return Named(One(game.SourceId), id => db.Sources[id]?.Name, "No source");
                case GroupableField.Platform:
                    return Named(game.PlatformIds, id => db.Platforms[id]?.Name, "No platform");
                case GroupableField.Genre:
                    return Named(game.GenreIds, id => db.Genres[id]?.Name, "No genre");
                case GroupableField.Developer:
                    return Named(game.DeveloperIds, id => db.Companies[id]?.Name, "No developer");
                case GroupableField.Publisher:
                    return Named(game.PublisherIds, id => db.Companies[id]?.Name, "No publisher");
                case GroupableField.Category:
                    return Named(game.CategoryIds, id => db.Categories[id]?.Name, "No category");
                case GroupableField.Tag:
                    return Named(game.TagIds, id => db.Tags[id]?.Name, "No tag");
                case GroupableField.Feature:
                    return Named(game.FeatureIds, id => db.Features[id]?.Name, "No feature");
                case GroupableField.Series:
                    return Named(game.SeriesIds, id => db.Series[id]?.Name, "No series");
                case GroupableField.AgeRating:
                    return Named(game.AgeRatingIds, id => db.AgeRatings[id]?.Name, "No age rating");
                case GroupableField.Region:
                    return Named(game.RegionIds, id => db.Regions[id]?.Name, "No region");
                case GroupableField.CompletionStatus:
                    return Named(One(game.CompletionStatusId), id => db.CompletionStatuses[id]?.Name, "No completion status");
                case GroupableField.InstallationStatus:
                    return new[] { game.IsInstalled ? new Group("installed", "Installed", 0) : new Group("notinstalled", "Not installed", 1) };
                case GroupableField.ReleaseYear:
                    var year = game.ReleaseDate?.Year;
                    return new[] { year == null ? new Group("none", "No release date", Last) : new Group(year.ToString(), year.ToString(), -year.Value) };
                case GroupableField.LastActivity:
                case GroupableField.RecentActivity:
                    return new[] { DateGroup(game.LastActivity, "Never played") };
                case GroupableField.Added:
                    return new[] { DateGroup(game.Added, "No date") };
                case GroupableField.Modified:
                    return new[] { DateGroup(game.Modified, "No date") };
                case GroupableField.PlayTime:
                    return new[] { PlaytimeGroup(game.Playtime) };
                case GroupableField.UserScore:
                    return new[] { ScoreGroup(game.UserScore) };
                case GroupableField.CriticScore:
                    return new[] { ScoreGroup(game.CriticScore) };
                case GroupableField.CommunityScore:
                    return new[] { ScoreGroup(game.CommunityScore) };
                case GroupableField.InstallSize:
                    return new[] { SizeGroup(game.InstallSize) };
                case GroupableField.InstallDrive:
                    return new[] { DriveGroup(game.IsInstalled ? game.InstallDirectory : null) };
                case GroupableField.Name:
                    return new[] { LetterGroup(game.SortingName.IsNullOrWhiteSpace() ? game.Name : game.SortingName) };
                default:
                    return new[] { new Group("all", string.Empty, 0) };
            }
        }

        private static IEnumerable<Guid> One(Guid id) => id == Guid.Empty ? Enumerable.Empty<Guid>() : new[] { id };

        private static IEnumerable<Group> Named(IEnumerable<Guid> ids, Func<Guid, string> name, string none)
        {
            var groups = (ids ?? Enumerable.Empty<Guid>())
                .Where(id => id != Guid.Empty)
                .Distinct()
                .Select(id => (id, name: name(id)))
                .Where(a => !a.name.IsNullOrWhiteSpace())
                .Select(a => new Group(a.id.ToString(), a.name, 0))
                .ToList();
            return groups.Count > 0 ? groups : new[] { new Group("none", none, Last) };
        }

        private Group DateGroup(DateTime? date, string none)
        {
            if (date == null)
            {
                return new Group("none", none, Last);
            }

            var today = Now().Date;
            var day = date.Value.Date;
            var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            if (day >= today) return new Group("today", "Today", 0);
            if (day == today.AddDays(-1)) return new Group("yesterday", "Yesterday", 1);
            if (day >= weekStart) return new Group("week", "This week", 2);
            if (day >= weekStart.AddDays(-7)) return new Group("lastweek", "Last week", 3);
            if (day.Year == today.Year && day.Month == today.Month) return new Group("month", "This month", 4);
            var lastMonth = today.AddMonths(-1);
            if (day.Year == lastMonth.Year && day.Month == lastMonth.Month) return new Group("lastmonth", "Last month", 5);
            if (day.Year == today.Year) return new Group("year", "Earlier this year", 6);
            return new Group(day.Year.ToString(), day.Year.ToString(), 100 + (today.Year - day.Year));
        }

        private static Group PlaytimeGroup(ulong seconds)
        {
            var hours = seconds / 3600.0;
            return seconds == 0 ? new Group("0", "Not played", 0) :
                hours < 1 ? new Group("1", "Less than an hour", 1) :
                hours < 10 ? new Group("10", "1 to 10 hours", 2) :
                hours < 100 ? new Group("100", "10 to 100 hours", 3) :
                hours < 500 ? new Group("500", "100 to 500 hours", 4) :
                hours < 1000 ? new Group("1000", "500 to 1000 hours", 5) :
                new Group("more", "Over 1000 hours", 6);
        }

        private static Group ScoreGroup(int? score)
        {
            if (score == null)
            {
                return new Group("none", "No score", Last);
            }

            var tens = Math.Clamp(score.Value / 10, 0, 9);
            return new Group(tens.ToString(), $"{tens * 10}–{(tens == 9 ? 100 : tens * 10 + 9)}", -tens);
        }

        private static Group SizeGroup(ulong? bytes)
        {
            if (bytes == null || bytes == 0)
            {
                return new Group("none", "Unknown size", Last);
            }

            var gb = bytes.Value / 1024.0 / 1024 / 1024;
            return gb < 1 ? new Group("1", "Under 1 GB", 0) :
                gb < 10 ? new Group("10", "1 to 10 GB", 1) :
                gb < 50 ? new Group("50", "10 to 50 GB", 2) :
                gb < 100 ? new Group("100", "50 to 100 GB", 3) :
                new Group("more", "Over 100 GB", 4);
        }

        private static IReadOnlyList<string> mountPoints;

        /// <summary>The mount point (drive) a folder is on, e.g. "/" or "/mnt/games".</summary>
        public static string MountPointOf(string path, IEnumerable<string> mounts = null)
        {
            mounts ??= mountPoints ??= ReadMountPoints();
            var full = path.TrimEnd('/') + "/";
            return mounts.Where(m => full.StartsWith(m.TrimEnd('/') + "/", StringComparison.Ordinal))
                         .OrderByDescending(m => m.Length)
                         .FirstOrDefault() ?? "/";
        }

        private static IReadOnlyList<string> ReadMountPoints()
        {
            try
            {
                return DriveInfo.GetDrives().Select(a => a.Name).Where(a => a.StartsWith("/")).ToList();
            }
            catch (Exception)
            {
                return new[] { "/" };
            }
        }

        private static Group DriveGroup(string folder)
        {
            if (folder.IsNullOrWhiteSpace() || !folder.StartsWith("/"))
            {
                return new Group("none", "Not installed", Last);
            }

            var mount = MountPointOf(folder);
            return new Group(mount, mount, 0);
        }

        private static Group LetterGroup(string name)
        {
            var first = name?.TrimStart().FirstOrDefault() ?? ' ';
            if (char.IsLetter(first))
            {
                var letter = char.ToUpper(first, CultureInfo.CurrentCulture).ToString();
                return new Group(letter, letter, 1);
            }

            return new Group("#", "#", 0);
        }
    }
}

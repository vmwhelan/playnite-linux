using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Linq;

using ObservableObject = CommunityToolkit.Mvvm.ComponentModel.ObservableObject;

namespace Playnite.UI.ViewModels
{
    /// <summary>A row of fullscreen mode's filter sidebar (upstream's FiltersView).</summary>
    public abstract partial class FilterMenuItem : ObservableObject
    {
        public string Label { get; }

        /// <summary>A small heading above the row ("Sort By", "Filter presets").</summary>
        public string Caption { get; init; }
        public bool HasCaption => !Caption.IsNullOrEmpty();

        [ObservableProperty]
        private bool isSelected;

        protected FilterMenuItem(string label)
        {
            Label = label;
        }

        /// <summary>A pressed (A). Returns child rows to open, or null.</summary>
        public virtual IReadOnlyList<FilterMenuItem> Activate() => null;

        /// <summary>Left/right.</summary>
        public virtual void Step(int direction)
        {
        }
    }

    public class ActionMenuItem : FilterMenuItem
    {
        private readonly Action action;

        public ActionMenuItem(string label, Action action) : base(label) => this.action = action;

        public override IReadOnlyList<FilterMenuItem> Activate()
        {
            action();
            return null;
        }
    }

    /// <summary>A check box row.</summary>
    public partial class CheckMenuItem : FilterMenuItem
    {
        private readonly Func<bool> get;
        private readonly Action<bool> set;

        public CheckMenuItem(string label, Func<bool> get, Action<bool> set) : base(label)
        {
            this.get = get;
            this.set = set;
        }

        public bool IsChecked => get();

        public override IReadOnlyList<FilterMenuItem> Activate()
        {
            set(!get());
            OnPropertyChanged(nameof(IsChecked));
            return null;
        }
    }

    /// <summary>A row that opens a list (Library ›, Platform ›...).</summary>
    public class SubmenuItem : FilterMenuItem
    {
        private readonly Func<IReadOnlyList<FilterMenuItem>> children;

        public SubmenuItem(string label, Func<IReadOnlyList<FilterMenuItem>> children) : base(label) => this.children = children;

        public string Hint { get; init; }

        public override IReadOnlyList<FilterMenuItem> Activate() => children();
    }

    /// <summary>A drop-down row (sort field, direction, preset): A or left/right changes it.</summary>
    public partial class PickMenuItem : FilterMenuItem
    {
        private readonly IReadOnlyList<SettingOption> options;
        private readonly Func<object> get;
        private readonly Action<object> set;

        public PickMenuItem(string caption, IReadOnlyList<SettingOption> options, Func<object> get, Action<object> set) : base(caption)
        {
            Caption = caption;
            this.options = options;
            this.get = get;
            this.set = set;
        }

        public string ValueText => options.FirstOrDefault(a => Equals(a.Value, get()))?.Label ?? options.FirstOrDefault()?.Label;

        public override void Step(int direction)
        {
            var index = options.ToList().FindIndex(a => Equals(a.Value, get()));
            set(options[((index + direction) % options.Count + options.Count) % options.Count].Value);
            OnPropertyChanged(nameof(ValueText));
        }

        public override IReadOnlyList<FilterMenuItem> Activate()
        {
            Step(1);
            return null;
        }
    }
}

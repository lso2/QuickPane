// SectionFrame.cs
// Purpose: the frame of a pane section: a header that opens and closes, and the panel for the rows under it.
// Reason: the rows of a closed section are built when it opens or when the search box looks through them.
// Defines: SectionFrame.
// Doc: docs/notes/QuickPane/UI/SectionFrame.cs.md
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuickPane.Services;

namespace QuickPane.UI
{
    internal sealed class SectionFrame
    {
        private readonly string _type, _defaultTitle;
        private readonly Action _fill;
        private readonly RotateTransform _chevron;
        private bool _shown, _open, _filled, _searching;

        /// <summary>The panel the section puts its rows in.</summary>
        public StackPanel Items { get; private set; }

        /// <param name="fill">Puts the section's current rows into Items.</param>
        public SectionFrame(Panel root, string type, string defaultTitle, Action fill)
        {
            _type = type;
            _defaultTitle = defaultTitle;
            _fill = fill;
            Items = new StackPanel();
            TextBlock label;
            var header = UiHelpers.BuildHeader(Title(type, defaultTitle), Toggle, Rename, out _chevron, out label);
            UiHelpers.MenuOnOpen(header, FillMenu);
            root.Children.Clear();
            root.Children.Add(header);
            root.Children.Add(Items);
        }

        /// <summary>Bring the rows up to date after a change. A closed section does this when it opens.</summary>
        public void Refresh()
        {
            ShowOpen(UiState.GetExpanded("section:" + _type));
            _filled = false;
            if (_open || _searching) Fill();
        }

        // The section can have been opened or closed in another pane since the last build.
        private void ShowOpen(bool open)
        {
            if (_shown && open == _open) return;
            _shown = true;
            _open = open;
            Items.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Items.MaxHeight = open ? double.PositiveInfinity : 0;
            _chevron.BeginAnimation(RotateTransform.AngleProperty, null);
            _chevron.Angle = open ? 90 : 0;
        }

        /// <summary>While the pane is searching, a closed section has its rows too, and its header stays when
        /// one of them matches.</summary>
        public void SetSearching(bool searching)
        {
            _searching = searching;
            if (searching && !_filled) Fill();
        }

        private void Fill()
        {
            _filled = true;
            _fill();
        }

        private void Toggle()
        {
            _open = !_open;
            UiState.SetExpanded("section:" + _type, _open);
            if (_open && !_filled) Fill();
            UiHelpers.ToggleExpand(Items, _chevron, _open);
        }

        // ---- the section's name ----

        /// <summary>The name a person gave the section, or its default one.</summary>
        public static string Title(string type, string defaultTitle)
        {
            var section = Setting(type);
            return section != null && !string.IsNullOrWhiteSpace(section.Title) ? section.Title : defaultTitle;
        }

        private static Models.SectionSetting Setting(string type)
        {
            return App.Settings == null ? null : App.Settings.Current.Sections.FirstOrDefault(s => s.Type == type);
        }

        private void Rename() { Rename(_type, _defaultTitle); }

        internal static void Rename(string type, string defaultTitle)
        {
            var typed = TextPrompt.Ask("Rename section", Title(type, defaultTitle));
            if (typed != null) SetTitle(type, typed);
        }

        private static void SetTitle(string type, string title)
        {
            var section = Setting(type);
            if (section == null || section.Title == title) return;
            section.Title = title;
            App.Settings.Save();
        }

        private void FillMenu(ContextMenu menu)
        {
            var rename = new MenuItem { Header = "Rename section" };
            rename.Click += (s, e) => Rename();
            menu.Items.Add(rename);
            var reset = new MenuItem { Header = "Reset name" };
            reset.Click += (s, e) => SetTitle(_type, null);
            menu.Items.Add(reset);
        }
    }
}

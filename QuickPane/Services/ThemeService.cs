// ThemeService.cs
// Purpose: applies Windows' dark, light or contrast colors to the app and follows changes to them.
// Reason: the pane is part of Explorer's window and matches it without a restart.
// Defines: ThemeService.
// Doc: docs/notes/QuickPane/Services/ThemeService.cs.md
using System;
using System.Windows;
using Microsoft.Win32;

namespace QuickPane.Services
{
    /// <summary>
    /// Loads the theme file for dark, light or a contrast theme. Windows announces many kinds of setting
    /// changes, and ThemeChanged is raised only when the colors are different after one of them.
    /// </summary>
    public sealed class ThemeService : IDisposable
    {
        public event Action ThemeChanged;

        private const string PersonalizeKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private ResourceDictionary _current;
        private string _look;   // what _current was loaded for

        public void Start() { SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged; }

        /// <summary>Load the theme file for Windows' present colors, unless it is loaded already.</summary>
        public void Apply()
        {
            var app = Application.Current;
            if (app == null) return;

            bool contrast = ContrastColors.On;
            string file = contrast ? "Theme.Contrast.xaml" : ReadIsDark() ? "Theme.Dark.xaml" : "Theme.Light.xaml";
            string look = contrast ? file + " " + ContrastColors.All : file;
            if (look == _look) return;

            ResourceDictionary dict;
            try
            {
                dict = (ResourceDictionary)Application.LoadComponent(new Uri("/QuickPane;component/Themes/" + file, UriKind.Relative));
            }
            catch (Exception ex)
            {
                Log.Error("theme dictionary load failed", ex);
                return;
            }

            var merged = app.Resources.MergedDictionaries;
            if (_current != null) merged.Remove(_current);
            merged.Add(dict);
            _current = dict;
            _look = look;

            ThemeChanged?.Invoke();
        }

        /// <summary>Windows hosted as HwndSource roots fall back to Application resources, so this
        /// is a no-op kept for call-site clarity. It exists so callers do not have to know that.</summary>
        public void AttachWindow(Window window) { }

        private static bool ReadIsDark()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey))
                    return key != null && Equals(key.GetValue("AppsUseLightTheme"), 0);
            }
            catch (Exception ex) { Log.Error("theme registry read failed", ex); return false; }
        }

        // Raised on a thread of its own for every kind of setting.
        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) { WorkQueue.PostUI(Apply); }

        public void Dispose()
        {
            try { SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged; } catch { }
        }
    }
}

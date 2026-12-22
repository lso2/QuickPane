// ShellRootSection.cs
// Purpose: a section with one shell location in it, Network or Linux, as a row that opens it and expands to what is inside.
// Reason: both are the root of a tree that Windows lists, and differ only in their name, path and icon.
// Defines: ShellRootSection.
// Doc: docs/notes/QuickPane/UI/ShellRootSection.cs.md
using System;
using System.Windows.Controls;
using QuickPane.Services;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.UI
{
    internal sealed class ShellRootSection : UserControl
    {
        private readonly string _type;
        private readonly string _defaultTitle;
        private readonly string _rootPath;
        private readonly SectionFrame _frame;
        private Action<string> _navigate;

        public ShellRootSection(string type, string defaultTitle, string rootPath)
        {
            _type = type;
            _defaultTitle = defaultTitle;
            _rootPath = rootPath;
            var root = new StackPanel();
            Focusable = false;
            Content = root;
            _frame = new SectionFrame(root, type, defaultTitle, FillRows);
        }

        public void Build(Action<string> navigate)
        {
            _navigate = navigate;
            _frame.Refresh();
        }

        internal void SetSearching(bool searching) { _frame.SetSearching(searching); }

        private void FillRows()
        {
            if (_frame.Items.Children.Count > 0) return;
            Action<Image> icon = null;
            if (_type == "network") icon = i => IconHelper.ShowSpecialIcon(i, NM.CSIDL_NETWORK);
            _frame.Items.Children.Add(new FolderTreeNode(SectionFrame.Title(_type, _defaultTitle),
                _rootPath, true, _navigate, 0, showIcon: icon));
        }

        public static bool WslPresent()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Lxss"))
                {
                    return key != null && key.SubKeyCount > 0;
                }
            }
            catch { return false; }
        }
    }
}

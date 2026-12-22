// TabButton.cs
// Purpose: a tab in a row of tabs: its name, with a line under it while it is the active one.
// Reason: the tabs of a group and the tabs of the Recent section look the same.
// Defines: TabButton.
// Doc: docs/notes/QuickPane/UI/TabButton.cs.md
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace QuickPane.UI
{
    internal class TabButton : Border
    {
        private readonly TextBlock _name;
        private readonly Border _line = new Border { Height = 2, Margin = new Thickness(0, 2, 0, 0), CornerRadius = new CornerRadius(1) };

        public TabButton(string name)
        {
            _name = new TextBlock { Text = name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            var stack = new StackPanel { Margin = new Thickness(6, 0, 6, 0) };
            stack.Children.Add(_name);
            stack.Children.Add(_line);
            Child = stack;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            Mark(false);
        }

        public string Label { get { return _name.Text; } }

        /// <summary>Draw the button as the active tab, or as another one.</summary>
        public void Mark(bool active)
        {
            _name.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            _name.Foreground = UiHelpers.AppBrush(active ? "TextPrimary" : "TextSecondary");
            _line.Background = active ? UiHelpers.AppBrush("AccentBrush") : Brushes.Transparent;
        }
    }
}

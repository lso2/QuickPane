// TextPrompt.cs
// Purpose: a small window that asks for a single line of text, such as the name of a group.
// Reason: the pane is a child window in Explorer's window. A window of its own takes the keyboard like any other.
// Defines: TextPrompt.
// Doc: docs/notes/QuickPane/UI/TextPrompt.cs.md
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using QuickPane.Services;

namespace QuickPane.UI
{
    /// <summary>
    /// Small top-level prompt for a single line of text. The pane is a child window of another program and is
    /// not given the keyboard. This window is a top-level one, and typing in it works as in any other
    /// window.
    /// </summary>
    internal static class TextPrompt
    {
        /// <summary>Returns the entered text, or null if cancelled or left blank.</summary>
        public static string Ask(string title, string initial = "")
        {
            var win = new Window
            {
                Title = title,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                SizeToContent = SizeToContent.Height,
                Width = 320,
                ShowInTaskbar = false,
                Topmost = true,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };

            var shell = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                BorderBrush = UiHelpers.AppBrush("SeparatorColor"),
                Background = UiHelpers.AppBrush("PromptBackground"),
                Padding = new Thickness(14)
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = UiHelpers.AppBrush("TextPrimary"),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            });

            var box = UiHelpers.FieldBox(initial ?? string.Empty, title);
            box.FontSize = 13;
            box.Padding = new Thickness(4, 3, 4, 3);
            stack.Children.Add(box);

            string result = null;
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            var ok = MakeButton("OK");
            var cancel = MakeButton("Cancel");
            cancel.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            stack.Children.Add(buttons);
            shell.Child = stack;
            win.Content = shell;

            Action commit = () => { result = box.Text; win.DialogResult = true; };
            ok.Click += (s, e) => commit();
            cancel.Click += (s, e) => { win.DialogResult = false; };
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; commit(); }
                else if (e.Key == Key.Escape) { e.Handled = true; win.DialogResult = false; }
            };
            win.Loaded += (s, e) => { win.Activate(); box.Focus(); box.SelectAll(); };

            bool? ok2;
            try { ok2 = win.ShowDialog(); }
            catch (Exception ex) { Log.Error("TextPrompt failed", ex); return null; }

            if (ok2 == true && !string.IsNullOrWhiteSpace(result)) return result.Trim();
            return null;
        }

        private static Button MakeButton(string text)
        {
            return new Button
            {
                Content = text,
                MinWidth = 74,
                Padding = new Thickness(8, 4, 8, 4),
                Foreground = UiHelpers.AppBrush("TextPrimary"),
                Background = Brushes.Transparent,
                BorderBrush = UiHelpers.AppBrush("SeparatorColor"),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
        }
    }
}

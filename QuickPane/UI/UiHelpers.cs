// UiHelpers.cs
// Purpose: shared builders: theme colors, separators, hints, text boxes, headers, right-click menus made on opening, and the expand/collapse animation.
// Reason: SidebarControl.xaml.cs passed 30KB with this second class in it.
// Defines: UiHelpers.
// Doc: docs/notes/QuickPane/UI/UiHelpers.cs.md
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace QuickPane.UI
{
    /// <summary>Shared UI helpers: theme brushes, section separators, text boxes, headers, menus and the
    /// expand/collapse animation.</summary>
    internal static class UiHelpers
    {
        public const string SeparatorTag = "qp-separator";

        /// <summary>Marks a header and the rows under it as a single block. Filtering hides the whole
        /// block, header included, when no row in it matches.</summary>
        public const string FilterBlockTag = "qp-block";

        public static Border MakeSeparator()
        {
            return new Border
            {
                Height = 1,
                Margin = new Thickness(8, 6, 8, 6),
                Background = AppBrush("SeparatorColor"),
                Tag = SeparatorTag   // a rule between rows means nothing once the rows are filtered out
            };
        }

        /// <summary>A line of small text where rows would be, in line with the section's name.</summary>
        public static TextBlock MakeHint(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 11,
                Opacity = Faded(0.6),
                Margin = new Thickness(30, 2, 8, 4),
                TextWrapping = TextWrapping.Wrap,
                Foreground = AppBrush("TextSecondary")
            };
        }

        public static Brush AppBrush(string key)
        {
            var b = Application.Current != null ? Application.Current.TryFindResource(key) as Brush : null;
            return b ?? Brushes.Gray;
        }

        /// <summary>The solid color under a pane, for the parts of its window that Windows fills.</summary>
        public static Color PaneColor
        {
            get
            {
                var b = AppBrush("PaneBase") as SolidColorBrush;
                return b == null ? Colors.Gray : b.Color;
            }
        }

        /// <summary>How strongly secondary text is drawn. A contrast theme has no faint text.</summary>
        public static double Faded(double opacity)
        {
            var quiet = Application.Current != null ? Application.Current.TryFindResource("QuietOpacity") as double? : null;
            return quiet == 1 ? 1 : opacity;
        }

        /// <summary>A text box in the colors of the theme. A screen reader says its name.</summary>
        public static TextBox FieldBox(string text, string name)
        {
            var box = new TextBox
            {
                Text = text,
                FontSize = 12,
                Padding = new Thickness(2, 1, 2, 1),
                VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = AppBrush("TextPrimary"),
                CaretBrush = AppBrush("TextPrimary"),
                Background = AppBrush("FieldBackground"),
                BorderBrush = AppBrush("FieldBorder")
            };
            AutomationProperties.SetName(box, name);
            return box;
        }

        /// <summary>Name a button that shows only a symbol. The name is its tooltip, and what a screen reader says.</summary>
        public static void NameButton(Button button, string name)
        {
            button.ToolTip = name;
            AutomationProperties.SetName(button, name);
        }

        /// <summary>
        /// Build a section/group header: a left chevron plus an uppercase label. Clicking anywhere on the
        /// header toggles expand/collapse, and double-clicking calls onDoubleClick (used to rename).
        /// </summary>
        public static Grid BuildHeader(string text, Action toggleClicked, Action onDoubleClick, out RotateTransform chevron, out TextBlock label)
        {
            var grid = new Grid { Margin = new Thickness(0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            chevron = new RotateTransform(0);
            var glyph = new TextBlock
            {
                Text = "", // Segoe MDL2 ChevronRight, rotates to point down when expanded
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 10,
                Opacity = 1,   // always shown, including before hovering
                Foreground = AppBrush("ChevronColor"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = chevron
            };
            var chevronHit = new Border
            {
                Width = 22,
                Background = Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = glyph
            };
            Grid.SetColumn(chevronHit, 0);
            grid.Children.Add(chevronHit);

            label = new TextBlock
            {
                Text = (text ?? string.Empty).ToUpperInvariant(),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = AppBrush("TextSecondary"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);

            grid.Margin = new Thickness(6, 6, 8, 4);
            grid.MouseEnter += (s, e) => glyph.Opacity = 1;
            grid.Background = Brushes.Transparent;
            grid.Cursor = System.Windows.Input.Cursors.Hand;

            // Clicking once toggles after a 220 ms timer. Double-clicking stops that timer and renames, with
            // no toggle from the first click.
            var dcTimer = new DispatcherTimer(DispatcherPriority.Normal)
            { Interval = TimeSpan.FromMilliseconds(220) };
            dcTimer.Tick += (s, e) => { dcTimer.Stop(); if (toggleClicked != null) toggleClicked(); };

            grid.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2 && onDoubleClick != null)
                {
                    dcTimer.Stop();
                    e.Handled = true;
                    onDoubleClick();
                }
            };
            OnClick(grid, () =>
            {
                if (onDoubleClick == null) { if (toggleClicked != null) toggleClicked(); return; }
                if (!dcTimer.IsEnabled) dcTimer.Start();
            });
            return grid;
        }

        /// <summary>Run an action when an element is clicked. The press has to start on it. Clicking an element
        /// to close an open menu, and the end of a double click, release the button there with no press
        /// before it.</summary>
        public static void OnClick(FrameworkElement element, Action action)
        {
            bool pressed = false;
            element.MouseLeftButtonDown += (s, e) => pressed = true;
            element.MouseLeave += (s, e) => pressed = false;
            element.MouseLeftButtonUp += (s, e) =>
            {
                if (!pressed) return;
                pressed = false;
                action();
            };
        }

        /// <summary>Give an element a right-click menu that is filled when it opens. A pane has about 100
        /// rows, and filling every row's menu took most of the time a pane needed to appear.</summary>
        public static void MenuOnOpen(FrameworkElement owner, Action<ContextMenu> fill)
        {
            var menu = new ContextMenu();
            owner.ContextMenu = menu;
            owner.ContextMenuOpening += (s, e) =>
            {
                if (!ReferenceEquals(owner.ContextMenu, menu)) return; // a later call gave the element another menu
                menu.Items.Clear();
                fill(menu);
            };
        }

        /// <summary>Make a panel hold exactly these elements in this order. An element that stays is not taken
        /// out and put back, and it keeps its scroll position, hover and open subtree.</summary>
        public static void SetChildren(Panel panel, IList<UIElement> wanted)
        {
            var children = panel.Children;
            var stay = new HashSet<UIElement>(wanted);
            for (int i = children.Count - 1; i >= 0; i--)
                if (!stay.Contains(children[i])) children.RemoveAt(i);

            for (int i = 0; i < wanted.Count; i++)
            {
                if (i < children.Count && ReferenceEquals(children[i], wanted[i])) continue;
                int at = children.IndexOf(wanted[i]);
                if (at >= 0) children.RemoveAt(at);
                children.Insert(i, wanted[i]);
            }
        }

        /// <summary>Animate a panel open/closed via MaxHeight, and rotate the matching chevron.</summary>
        public static void ToggleExpand(FrameworkElement panel, RotateTransform chevron, bool expand)
        {
            var dur = TimeSpan.FromMilliseconds(150);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            if (chevron != null)
            {
                var rot = new DoubleAnimation(chevron.Angle, expand ? 90 : 0, dur) { EasingFunction = ease };
                chevron.BeginAnimation(RotateTransform.AngleProperty, rot);
            }

            // With FillBehavior.Stop, MaxHeight is the base value set below once the animation ends.
            // A replaced animation can end without raising Completed, and MaxHeight is not cleared in
            // a Completed handler.
            if (expand)
            {
                panel.Visibility = Visibility.Visible;
                panel.MaxHeight = double.PositiveInfinity; // base value: fully open after the animation
                panel.Measure(new Size(panel.ActualWidth > 0 ? panel.ActualWidth : double.PositiveInfinity, double.PositiveInfinity));
                double target = panel.DesiredSize.Height;
                if (target <= 0) { panel.BeginAnimation(FrameworkElement.MaxHeightProperty, null); return; }
                var anim = new DoubleAnimation(0, target, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
                panel.BeginAnimation(FrameworkElement.MaxHeightProperty, anim);
            }
            else
            {
                double from = panel.ActualHeight;
                panel.MaxHeight = 0; // base value: closed after the animation
                var anim = new DoubleAnimation(from, 0, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
                anim.Completed += (s, e) => { if (panel.MaxHeight == 0) panel.Visibility = Visibility.Collapsed; };
                panel.BeginAnimation(FrameworkElement.MaxHeightProperty, anim);
            }
        }
    }
}

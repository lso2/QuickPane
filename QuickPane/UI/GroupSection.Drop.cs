// GroupSection.Drop.cs
// Purpose: routes every drag and drop in the Groups section: pins, tabs, groups and files from Explorer.
// Reason: drop routing is one responsibility, separate from building rows (GroupSection.xaml.cs) and menus.
// Defines: GroupSection (partial): drag formats, drag state, drop handlers, drag ghost and drop line.
// Doc: docs/notes/QuickPane/UI/GroupSection.Drop.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using QuickPane.Models;
using QuickPane.Services;

namespace QuickPane.UI
{
    public partial class GroupSection
    {
        // A drag inside the pane carries the pin, tab or group itself.
        private const string PinFormat = "QuickPanePin";
        private const string GroupFormat = "QuickPaneGroup";
        private const string TabFormat = "QuickPaneTab";
        private sealed class PinRef { public PinnedFolder Pin; }
        private sealed class GroupRef { public PinnedGroup Group; }
        private sealed class TabRef { public PinnedTab Tab; }

        private static PinnedFolder PinIn(DragEventArgs e)
        {
            var r = e.Data.GetData(PinFormat) as PinRef;
            return r == null ? null : r.Pin;
        }

        private static PinnedGroup GroupIn(DragEventArgs e)
        {
            var r = e.Data.GetData(GroupFormat) as GroupRef;
            return r == null ? null : r.Group;
        }

        private static PinnedTab TabIn(DragEventArgs e)
        {
            var r = e.Data.GetData(TabFormat) as TabRef;
            return r == null ? null : r.Tab;
        }

        // Files are pinned as shortcuts, and the app they came from is told that nothing was moved.
        private static string[] FilesIn(DragEventArgs e)
        {
            e.Effects = DragDropEffects.Link;
            return e.Data.GetData(DataFormats.FileDrop) as string[] ?? new string[0];
        }

        // ---- empty space below the groups ----

        private void OnRootDragOver(object sender, DragEventArgs e)
        {
            UpdateGhost(e);
            if (e.Data.GetDataPresent(TabFormat)) e.Effects = DragDropEffects.Move;
            // The Link cursor tells the truth here: dropping on empty space creates a shortcut pin.
            else if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effects = DragDropEffects.Link;
            else e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private void OnRootDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            if (e.Data.GetDataPresent(TabFormat))
            {
                var tab = TabIn(e);
                if (tab != null) App.Groups.MoveTabToNewGroup(tab);
            }
            else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                FolderTreeNode.ClearDropHighlight();
                PinToLastGroup(FilesIn(e));
            }
        }

        // Pin dropped paths to the tab on screen in the last group. With no groups yet, make one.
        private void PinToLastGroup(string[] paths)
        {
            var last = App.Groups.Groups.LastOrDefault();
            if (last == null) App.Groups.CreateGroup("Pinned", paths);
            else App.Groups.AddPins(last.Active, paths, null);
        }

        // ---- the tab strip ----

        private FrameworkElement _tabPlaceholder;
        private Panel _tabPlaceholderBar;
        private int _tabPlaceholderIndex = -1;

        private void OnTabBarDragOver(StackPanel bar, GroupBlock block, DragEventArgs e)
        {
            e.Handled = true;
            if (e.Data.GetDataPresent(TabFormat))
            {
                int index = ComputeTabIndex(bar, e);
                // Only move the placeholder when the target index actually changes, so it does not jitter.
                if (index != _tabPlaceholderIndex || !ReferenceEquals(_tabPlaceholderBar, bar))
                {
                    var tab = TabIn(e);
                    ShowTabPlaceholder(bar, index, tab != null ? tab.Name : "Tab");
                }
                e.Effects = DragDropEffects.Move;
                return;
            }
            UpdateGhost(e);
            RemoveTabPlaceholder();
            bool pin = e.Data.GetDataPresent(PinFormat), files = e.Data.GetDataPresent(DataFormats.FileDrop);
            if (pin || files)
            {
                // The lit tab receives the drop. Over the strip's empty end nothing is lit and the active tab receives it.
                var over = TabAt(bar, e);
                if (over != null) FolderTreeNode.HighlightDropRow(over);
                else FolderTreeNode.ClearDropHighlight();
                e.Effects = pin ? DragDropEffects.Move : DragDropEffects.Link; // a file dropped here is pinned as a shortcut
                return;
            }
            FolderTreeNode.ClearDropHighlight();
            e.Effects = e.Data.GetDataPresent(GroupFormat) ? DragDropEffects.Move : DragDropEffects.None;
        }

        private void OnTabBarDragLeave(TabStrip strip, DragEventArgs e)
        {
            RemoveTabPlaceholder();
            // WPF also raises DragLeave when the pointer crosses from one tab button to the next inside the strip.
            var p = e.GetPosition(strip);
            if (p.X < 0 || p.Y < 0 || p.X >= strip.ActualWidth || p.Y >= strip.ActualHeight) FolderTreeNode.ClearDropHighlight();
        }

        private void OnTabBarDrop(StackPanel bar, GroupBlock block, DragEventArgs e)
        {
            e.Handled = true;
            RemoveTabPlaceholder();
            FolderTreeNode.ClearDropHighlight();
            if (e.Data.GetDataPresent(TabFormat))
            {
                var tab = TabIn(e);
                int index = ComputeTabIndex(bar, e);
                var tabs = block.Group.Tabs;
                if (tab != null) App.Groups.PlaceTab(tab, block.Group, index < tabs.Count ? tabs[index] : null);
                return;
            }
            var over = TabAt(bar, e);
            var pin = PinIn(e);
            if (over != null && pin != null && Path.GetDirectoryName(pin.LinkPath) == over.Tab.FolderPath)
                return; // dropped on the tab it is already in
            DropOn(block, over == null ? block.Tab : over.Tab, e);
        }

        /// <summary>The tab button under the pointer, or null over the strip's empty end.</summary>
        private static GroupTab TabAt(Panel bar, DragEventArgs e)
        {
            double x = e.GetPosition(bar).X;
            foreach (var button in bar.Children.OfType<GroupTab>())
            {
                double left = button.TranslatePoint(new Point(0, 0), bar).X;
                if (x >= left && x < left + button.ActualWidth) return button;
            }
            return null;
        }

        // The number of tab buttons whose middle is left of the pointer. The placeholder is not one of them.
        private static int ComputeTabIndex(Panel bar, DragEventArgs e)
        {
            double x = e.GetPosition(bar).X;
            return bar.Children.OfType<GroupTab>()
                .TakeWhile(b => x > b.TranslatePoint(new Point(0, 0), bar).X + b.ActualWidth / 2).Count();
        }

        private void ShowTabPlaceholder(StackPanel bar, int index, string name)
        {
            RemoveTabPlaceholder();
            var ph = new Border
            {
                Background = UiHelpers.AppBrush("ItemHoverBackground"),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(2, 0, 2, 0),
                Child = new TextBlock
                {
                    Text = name,
                    FontSize = 12,
                    Opacity = 0.6,
                    Foreground = UiHelpers.AppBrush("TextPrimary"),
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            bar.Children.Insert(Math.Min(index, bar.Children.Count), ph);
            _tabPlaceholder = ph;
            _tabPlaceholderBar = bar;
            _tabPlaceholderIndex = index;
        }

        private void RemoveTabPlaceholder()
        {
            if (_tabPlaceholderBar != null) _tabPlaceholderBar.Children.Remove(_tabPlaceholder);
            _tabPlaceholder = null;
            _tabPlaceholderBar = null;
            _tabPlaceholderIndex = -1;
        }

        // ---- a group's header, or its tab row ----

        private void EnableGroupDrop(FrameworkElement target, GroupBlock block)
        {
            target.AllowDrop = true;
            target.DragOver += (s, e) =>
            {
                e.Handled = true;
                UpdateGhost(e);
                if (e.Data.GetDataPresent(GroupFormat))
                {
                    // Top third inserts before, bottom third inserts after (with a line), the middle
                    // merges the dragged group in as tabs.
                    int third = ThirdUnder(target, e);
                    if (third == 0) Adorner(target).Update(1);
                    else if (third == 2) Adorner(target).Update(target.ActualHeight - 1);
                    else HideAdorner(target);
                    e.Effects = DragDropEffects.Move;
                    return;
                }
                HideAdorner(target);
                if (e.Data.GetDataPresent(TabFormat) || e.Data.GetDataPresent(PinFormat)) e.Effects = DragDropEffects.Move;
                else if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effects = DragDropEffects.Link; // dropping here pins (creates a shortcut)
                else e.Effects = DragDropEffects.None;
            };
            target.DragLeave += (s, e) => HideAdorner(target);
            target.Drop += (s, e) =>
            {
                e.Handled = true;
                HideAdorner(target);
                int third = ThirdUnder(target, e);
                var group = GroupIn(e);
                if (group != null && third != 1) PlaceGroup(group, block, third == 2);
                else DropOn(block, block.Tab, e);
            };
        }

        private static int ThirdUnder(FrameworkElement target, DragEventArgs e)
        {
            double y = e.GetPosition(target).Y / Math.Max(1, target.ActualHeight);
            return y < 0.33 ? 0 : y > 0.66 ? 2 : 1;
        }

        private static void PlaceGroup(PinnedGroup group, GroupBlock block, bool after)
        {
            if (group.FolderPath != block.Group.FolderPath) App.Groups.PlaceGroup(group, block.Group, after);
        }

        /// <summary>A drop on a group as a whole, or on one of its tabs. A group is merged in, a tab joins the
        /// group, and pins and files go to the end of the tab.</summary>
        private static void DropOn(GroupBlock block, PinnedTab tab, DragEventArgs e)
        {
            var group = GroupIn(e);
            if (group != null)
            {
                if (group.FolderPath != block.Group.FolderPath) App.Groups.MergeGroups(group, block.Group);
                return;
            }
            var moved = TabIn(e);
            if (moved != null)
            {
                if (block.Group.Tabs.All(t => t.FolderPath != moved.FolderPath)) App.Groups.PlaceTab(moved, block.Group, null);
                return;
            }
            var pin = PinIn(e);
            if (pin != null) App.Groups.PlacePin(pin, tab, null);
            else if (e.Data.GetDataPresent(DataFormats.FileDrop)) App.Groups.AddPins(tab, FilesIn(e), null);
        }

        // ---- between the pins of a group ----

        private void EnableItemsDrop(GroupBlock block)
        {
            var items = block.Items;
            items.AllowDrop = true;
            items.DragOver += (s, e) =>
            {
                e.Handled = true;
                UpdateGhost(e);
                if (e.Data.GetDataPresent(GroupFormat))
                {
                    // Dropping a group over the body of another group reorders it just after.
                    Adorner(items).Update(Math.Max(0, items.ActualHeight - 1));
                    e.Effects = DragDropEffects.Move;
                    return;
                }
                if (e.Data.GetDataPresent(TabFormat)) { e.Effects = DragDropEffects.None; return; }
                double lineY;
                PinUnder(block, e, out lineY);
                Adorner(items).Update(lineY);
                // Reordering a pin is a move; a FileDrop between rows pins there (creates a shortcut).
                e.Effects = e.Data.GetDataPresent(PinFormat) ? DragDropEffects.Move : DragDropEffects.Link;
            };
            items.DragLeave += (s, e) => HideAdorner(items);
            items.Drop += (s, e) =>
            {
                e.Handled = true;
                HideAdorner(items);
                FolderTreeNode.ClearDropHighlight();
                var group = GroupIn(e);
                if (group != null) { PlaceGroup(group, block, true); return; }
                double lineY;
                var before = PinUnder(block, e, out lineY);
                var pin = PinIn(e);
                if (pin != null) App.Groups.PlacePin(pin, block.Tab, before);
                else if (e.Data.GetDataPresent(DataFormats.FileDrop)) App.Groups.AddPins(block.Tab, FilesIn(e), before);
            };
        }

        /// <summary>The pin that a drop at the pointer goes in front of, or null for the end of the list, and
        /// where the line between the rows belongs.</summary>
        private static PinnedFolder PinUnder(GroupBlock block, DragEventArgs e, out double lineY)
        {
            var items = block.Items;
            double y = e.GetPosition(items).Y;
            foreach (var row in items.Children.OfType<FolderTreeNode>())
            {
                if (!row.IsVisible) continue; // hidden by the search box
                double top = row.TranslatePoint(new Point(0, 0), items).Y;
                if (y >= top + row.Row.ActualHeight / 2) continue;
                lineY = top;
                return block.Pins[row];
            }
            lineY = Math.Max(0, items.ActualHeight - 1);
            return null;
        }

        // ---- starting a drag ----

        // Every pin, group header and tab shares these fields, so the press has to be tied to the element
        // it landed on; otherwise the drag is claimed by whichever one the pointer has reached by the time
        // it passes the threshold, and the row that moves is not the row that was grabbed.
        private object _pressedSource;
        private Point _dragStart;
        private bool _maybeDrag;

        /// <summary>Remember the element a press landed on and start watching for a drag.</summary>
        private void BeginMaybeDrag(object source, MouseButtonEventArgs e)
        {
            _pressedSource = source;
            _dragStart = e.GetPosition(null);
            _maybeDrag = true;
        }

        /// <summary>True once the pointer has travelled far enough for the press on this element to be a drag.</summary>
        private bool DragStarted(object source, MouseEventArgs e)
        {
            if (!_maybeDrag || !ReferenceEquals(_pressedSource, source)) return false;
            if (e.LeftButton != MouseButtonState.Pressed) { _maybeDrag = false; return false; }
            var p = e.GetPosition(null);
            if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return false;
            _maybeDrag = false;
            return true;
        }

        private void EndMaybeDrag() { _maybeDrag = false; _pressedSource = null; }

        private void WirePinDragSource(GroupBlock block, FolderTreeNode node)
        {
            var source = node.Row;
            source.PreviewMouseLeftButtonDown += (s, e) => BeginMaybeDrag(source, e);
            source.PreviewMouseLeftButtonUp += (s, e) => EndMaybeDrag();
            source.MouseMove += (s, e) =>
            {
                if (DragStarted(source, e)) Drag(source, PinFormat, new PinRef { Pin = block.Pins[node] }, e);
            };
        }

        private void WireGroupDrag(FrameworkElement source, GroupBlock block)
        {
            source.PreviewMouseLeftButtonDown += (s, e) => { if (e.ClickCount != 2) BeginMaybeDrag(source, e); };
            source.PreviewMouseLeftButtonUp += (s, e) => EndMaybeDrag();
            source.MouseMove += (s, e) =>
            {
                if (DragStarted(source, e)) Drag(source, GroupFormat, new GroupRef { Group = block.Group }, e);
            };
        }

        private void WireTabDrag(GroupTab source)
        {
            source.MouseMove += (s, e) =>
            {
                if (DragStarted(source, e)) Drag(source, TabFormat, new TabRef { Tab = source.Tab }, e);
            };
        }

        private void Drag(FrameworkElement source, string format, object what, MouseEventArgs e)
        {
            SidebarControl.SuppressAutoHide = true;
            try
            {
                var data = new DataObject();
                data.SetData(format, what);
                // A dragged tab has the placeholder in the strip as its preview.
                if (format != TabFormat) StartGhost(source, e);
                DragDrop.DoDragDrop(source, data, DragDropEffects.Move);
            }
            catch (Exception ex) { Log.Error("drag " + format, ex); }
            finally
            {
                SidebarControl.SuppressAutoHide = false;
                RemoveTabPlaceholder();
                EndGhost();
            }
        }

        // ---- drag ghost / drop line ----

        private readonly Dictionary<FrameworkElement, DropLineAdorner> _adorners = new Dictionary<FrameworkElement, DropLineAdorner>();
        private DragGhostAdorner _ghost;
        private AdornerLayer _ghostLayer;
        private Vector _grab;

        private void StartGhost(FrameworkElement source, MouseEventArgs e)
        {
            var layer = AdornerLayer.GetAdornerLayer(Root);
            if (layer == null) return;
            _grab = (Vector)e.GetPosition(source);
            _ghost = new DragGhostAdorner(Root, source, source.RenderSize);
            layer.Add(_ghost);
            _ghostLayer = layer;
        }

        private void UpdateGhost(DragEventArgs e)
        {
            if (_ghost == null) return;
            var p = e.GetPosition(Root);
            _ghost.SetPosition(new Point(p.X - _grab.X, p.Y - _grab.Y));
        }

        private void EndGhost()
        {
            if (_ghost != null) _ghostLayer.Remove(_ghost);
            _ghost = null; _ghostLayer = null;
            FolderTreeNode.ClearDropHighlight(); // no row keeps a drag highlight after any drag ends
        }

        private DropLineAdorner Adorner(FrameworkElement host)
        {
            DropLineAdorner a;
            if (_adorners.TryGetValue(host, out a)) return a;
            var layer = AdornerLayer.GetAdornerLayer(host);
            a = new DropLineAdorner(host);
            if (layer != null) layer.Add(a);
            _adorners[host] = a;
            return a;
        }

        private void HideAdorner(FrameworkElement host)
        {
            DropLineAdorner a;
            if (_adorners.TryGetValue(host, out a)) a.Hide();
        }

        // Called after a rebuild. Drop lines of headers and rows that are no longer on screen are let go.
        private void ForgetOldAdorners()
        {
            foreach (var host in _adorners.Keys.Where(h => !Root.IsAncestorOf(h)).ToList()) _adorners.Remove(host);
        }
    }
}

// ExplorerTabs.cs
// Purpose: opens a folder in a new tab of an Explorer window.
// Reason: Windows has no call that adds a tab. The button at the end of Explorer's tab row is pressed through UI Automation.
// Defines: ExplorerTabs.
// Doc: docs/notes/QuickPane/Interop/ExplorerTabs.cs.md
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Automation;
using QuickPane.Services;
using NM = QuickPane.Interop.NativeMethods;

namespace QuickPane.Interop
{
    internal static class ExplorerTabs
    {
        private const string TabClass = "ShellTabWindowClass";
        private const string AddButtonId = "AddButton";   // the same in every language, which its name is not
        private const int FirstBuildWithTabs = 22621;   // Windows 11 22H2
        private const int WaitMs = 3000, StepMs = 20;

        private static readonly uint OwnPid = (uint)Process.GetCurrentProcess().Id;

        /// <summary>True for an Explorer window of a Windows version whose Explorer has tabs.</summary>
        public static bool Has(IntPtr window)
        {
            return window != IntPtr.Zero && Environment.OSVersion.Version.Build >= FirstBuildWithTabs;
        }

        /// <summary>Open a folder in a new tab of an Explorer window, or in a new window where Explorer has no
        /// tabs. Returns at once.</summary>
        public static void Open(IntPtr window, string path)
        {
            if (!Has(window)) { ExplorerNavigator.OpenNewWindow(path); return; }
            WorkQueue.PostNavigation(() =>
            {
                var problem = AddTab(window, path);
                if (problem == null) return;
                Log.Event("navigate", "no new tab in Explorer window " + window.ToString("X") + ": " + problem + ". '" + path + "' opens in a new window.");
                ExplorerNavigator.OpenNewWindow(path);
            });
        }

        // Returns null when the folder is open in a new tab, or what went wrong.
        private static string AddTab(IntPtr window, string path)
        {
            Log.Activity("explorer new tab for " + path);
            try
            {
                var before = TabsOf(window);
                var button = AddButtonOf(window);
                if (button == null) return "its tab row has no button for a new tab";

                // This call waits for Explorer. The new tab is looked for meanwhile.
                WorkQueue.RunWindowMove(button.Invoke);
                var waited = Stopwatch.StartNew();
                IntPtr tab;
                while ((tab = TabsOf(window).Find(t => !before.Contains(t))) == IntPtr.Zero)
                {
                    if (waited.ElapsedMilliseconds > WaitMs) return "the button added none within " + WaitMs + " ms";
                    Thread.Sleep(StepMs);
                }
                return ExplorerNavigator.NavigateNewTab(window, tab, path, WaitMs) ? null : "the new tab did not take the folder";
            }
            catch (Exception ex) { return (ex.InnerException ?? ex).Message; }
        }

        private static List<IntPtr> TabsOf(IntPtr window)
        {
            var tabs = new List<IntPtr>();
            for (var t = NM.FindWindowEx(window, IntPtr.Zero, TabClass, null); t != IntPtr.Zero; t = NM.FindWindowEx(window, t, TabClass, null))
                tabs.Add(t);
            return tabs;
        }

        // The tab row is in a child window of its own. The children that hold the folder of each tab are left out
        // of the search: a folder can have thousands of items in it.
        internal static InvokePattern AddButtonOf(IntPtr window)
        {
            var isAddButton = new PropertyCondition(AutomationElement.AutomationIdProperty, AddButtonId);
            for (var child = NM.FindWindowEx(window, IntPtr.Zero, null, null); child != IntPtr.Zero; child = NM.FindWindowEx(window, child, null, null))
            {
                uint process;
                NM.GetWindowThreadProcessId(child, out process);
                if (process == OwnPid || NM.ClassOf(child) == TabClass) continue;
                var button = AutomationElement.FromHandle(child).FindFirst(TreeScope.Subtree, isAddButton);
                if (button != null) return (InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern);
            }
            return null;
        }
    }
}

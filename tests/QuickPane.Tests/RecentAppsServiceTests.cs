// RecentAppsServiceTests.cs
// Purpose: unit tests for which programs the Recent Apps list has.
// Reason: the list has 20 places, and copies of installers and removed programs took most of them.
// Defines: RecentAppsServiceTests.
// Doc: docs/notes/tests/QuickPane.Tests/RecentAppsServiceTests.cs.md
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using QuickPane.Services;

namespace QuickPane.Tests
{
    [TestFixture]
    public class RecentAppsServiceTests
    {
        private static readonly string System32 = Environment.SystemDirectory;

        private TempDir _temp;
        private string _file;

        [SetUp]
        public void SetUp()
        {
            _temp = new TempDir();
            _file = Path.Combine(_temp.Path, "recentapps.txt");
        }

        [TearDown]
        public void TearDown() { _temp.Dispose(); }

        private static void Done() { WorkQueue.Finish(10000); }

        private static string Line(string name, string path) { return name + "|" + path + "||2026-12-21T12:00:00|open"; }

        private static string Names(RecentAppsService apps) { return string.Join(" ", apps.Items.Select(i => i.Name)); }

        [Test]
        public void Load_WithAProgramThatIsGone_DropsItFromTheListAndTheFile()
        {
            File.WriteAllLines(_file, new[]
            {
                Line("Gone", Path.Combine(System32, "quickpane-gone.exe")),
                Line("Copy", @"C:\Users\X\AppData\Local\Temp\is-1.tmp\Setup-1.0.tmp"),
                Line("Here", Path.Combine(System32, "notepad.exe")),
                Line("Share", @"\\10.255.255.1\tools\share.exe")
            });
            var apps = new RecentAppsService(_file);
            Done();
            Assert.That(Names(apps), Is.EqualTo("Here Share"));
            Assert.That(File.ReadAllLines(_file).Length, Is.EqualTo(2));
        }

        [Test]
        public void RecordRunning_AnInstallersCopy_LeavesTheListAlone()
        {
            var copy = Path.Combine(_temp.Path, "Setup-1.0.tmp");
            File.Copy(Path.Combine(System32, "notepad.exe"), copy);
            var apps = new RecentAppsService(_file);
            apps.RecordRunning(copy);
            apps.RecordRunning(Path.Combine(System32, "cmd.exe"));
            Done();
            Assert.That(apps.Items.Select(i => i.ExePath), Is.EqualTo(new[] { Path.Combine(System32, "cmd.exe") }));
        }
    }
}

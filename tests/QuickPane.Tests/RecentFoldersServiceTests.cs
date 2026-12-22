// RecentFoldersServiceTests.cs
// Purpose: unit tests for the 3 lists of the Recent section: what is in them, their order, and removing an item.
// Reason: the lists are put together from 2 sources that know nothing of each other.
// Defines: RecentFoldersServiceTests.
// Doc: docs/notes/tests/QuickPane.Tests/RecentFoldersServiceTests.cs.md
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using NUnit.Framework.Constraints;
using QuickPane.Services;

namespace QuickPane.Tests
{
    /// <summary>
    /// Each test has a temp folder in the place of Windows' own Recent folder, with shortcuts of a given age,
    /// and a file of opened folders. The lists are built on the recents thread, and the asserts wait for them.
    /// </summary>
    [TestFixture]
    public class RecentFoldersServiceTests
    {
        private TempDir _temp;
        private SettingsStore _settings;
        private RecentFoldersService _recents;
        private DateTime _now;

        [SetUp]
        public void SetUp()
        {
            _temp = new TempDir();
            _now = DateTime.UtcNow;
            Directory.CreateDirectory(In("Recent"));
            _settings = new SettingsStore(_temp.Path);
            _settings.Load();
            _settings.Current.RecentsMaxCount = 5;
            _recents = new RecentFoldersService(_settings, In("Recent"), In("recent.txt"));
        }

        [TearDown]
        public void TearDown()
        {
            _recents.Dispose();
            _temp.Dispose();
        }

        private string In(string name) { return Path.Combine(_temp.Path, name); }

        private void FileUsed(string name, int minutesAgo)
        {
            File.WriteAllText(In(name), "");
            var link = Path.Combine(In("Recent"), name + ".lnk");
            ShellLink.Create(link, In(name));
            File.SetLastWriteTimeUtc(link, _now.AddMinutes(-minutesAgo));
        }

        private string FolderOpened(string name, int minutesAgo)
        {
            Directory.CreateDirectory(In(name));
            return In(name) + "|" + _now.AddMinutes(-minutesAgo).ToString("o");
        }

        private string Names(RecentKind kind) { return string.Join(" ", _recents.Items(kind).Select(i => i.DisplayName)); }

        private static IResolveConstraint Soon(string names) { return Is.EqualTo(names).After(5000, 20); }

        [Test]
        public void Items_FoldersAndFiles_AreInTheOrderOfTime()
        {
            FileUsed("a.txt", 10);
            FileUsed("b.txt", 30);
            File.WriteAllLines(In("recent.txt"), new[] { FolderOpened("one", 5), FolderOpened("two", 20) });
            _recents.Start();

            Assert.That(() => Names(RecentKind.All), Soon("one a.txt two b.txt"));
            Assert.That(Names(RecentKind.Folders), Is.EqualTo("one two"));
            Assert.That(Names(RecentKind.Files), Is.EqualTo("a.txt b.txt"));
        }

        [Test]
        public void Items_MoreFoldersThanRows_LeaveTheFilesTheirOwnRows()
        {
            FileUsed("a.txt", 60);
            FileUsed("b.txt", 70);
            File.WriteAllLines(In("recent.txt"), Enumerable.Range(1, 9).Select(i => FolderOpened("f" + i, i)));
            _recents.Start();

            Assert.That(() => Names(RecentKind.All), Soon("f1 f2 f3 f4 f5"));
            Assert.That(Names(RecentKind.Files), Is.EqualTo("a.txt b.txt"));
        }

        [Test]
        public void Start_LinesWithoutATime_GetTheTimeOfTheFile()
        {
            FileUsed("newer.txt", 10);
            FileUsed("older.txt", 30);
            Directory.CreateDirectory(In("one"));
            File.WriteAllLines(In("recent.txt"), new[] { In("one") });
            File.SetLastWriteTimeUtc(In("recent.txt"), _now.AddMinutes(-20));
            _recents.Start();

            Assert.That(() => Names(RecentKind.All), Soon("newer.txt one older.txt"));
        }

        [Test]
        public void RemoveFromRecents_TakesTheShortcutAndKeepsTheFile()
        {
            FileUsed("a.txt", 10);
            FileUsed("b.txt", 20);
            _recents.Start();
            Assert.That(() => Names(RecentKind.All), Soon("a.txt b.txt"));

            _recents.RemoveFromRecents(_recents.Items(RecentKind.All)[0]);
            Assert.That(() => Names(RecentKind.All), Soon("b.txt"));
            Assert.That(File.Exists(In("a.txt")), Is.True);
            Assert.That(File.Exists(Path.Combine(In("Recent"), "a.txt.lnk")), Is.False);
        }
    }
}

// GroupStoreTests.cs
// Purpose: unit tests for the order, the names and the moves of groups, tabs and pins on disk.
// Reason: the names on disk are the only record of a person's groups, and quick edits overlap with scans.
// Defines: GroupStoreTests.
// Doc: docs/notes/tests/QuickPane.Tests/GroupStoreTests.cs.md
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using QuickPane.Models;
using QuickPane.Services;

namespace QuickPane.Tests
{
    /// <summary>
    /// Each test works on a groups folder inside a temp folder: 3 groups, the first with the tabs One, Two and
    /// Three, and 4 pins in tab One. Edits run on the groups thread, and Done waits for them.
    /// </summary>
    [TestFixture]
    public class GroupStoreTests
    {
        private TempDir _temp;
        private SettingsStore _settings;
        private GroupStore _store;

        [SetUp]
        public void SetUp()
        {
            _temp = new TempDir();
            var root = Path.Combine(_temp.Path, "Groups");
            foreach (var folder in new[] { @"01_Alpha\01_One", @"01_Alpha\02_Two", @"01_Alpha\03_Three", @"02_Beta\01_Beta", @"03_Gamma\01_Gamma" })
                Directory.CreateDirectory(Path.Combine(root, folder));
            foreach (var pin in new[] { "a", "b", "c", "d" })
                ShellLink.Create(Path.Combine(root, @"01_Alpha\01_One", "00" + (pin[0] - 'a' + 1) + "_" + pin + ".lnk"), Path.GetPathRoot(_temp.Path), pin);

            _settings = new SettingsStore(_temp.Path);
            _settings.Load();
            _settings.Current.GroupsPath = root;
            _settings.Current.Profiles.Single().GroupsPath = root;
            _store = new GroupStore(_settings);
            _store.Start();
            Done();
        }

        [TearDown]
        public void TearDown()
        {
            Done();
            _store.Dispose();
            _temp.Dispose();
        }

        private static void Done() { WorkQueue.Finish(10000); }

        private PinnedTab One { get { return _store.Groups.SelectMany(g => g.Tabs).First(t => t.Name == "One"); } }
        private string GroupNames { get { return string.Join(" ", _store.Groups.Select(g => g.Name)); } }
        private string TabNames { get { return string.Join(" ", _store.Groups.First(g => g.Name == "Alpha").Tabs.Select(t => t.Name)); } }
        private string PinNames { get { return string.Join(" ", One.Items.Select(p => p.DisplayName)); } }

        [Test]
        public void MoveGroup_ManyTimesWithoutWaiting_KeepsEveryName()
        {
            var alpha = _store.Groups[0];
            var gamma = _store.Groups[2];
            for (int i = 0; i < 25; i++) { _store.MoveGroup(alpha, 1); _store.MoveGroup(gamma, -1); }
            Done();

            Assert.That(_store.Groups.Select(g => g.Name).OrderBy(n => n), Is.EqualTo(new[] { "Alpha", "Beta", "Gamma" }));
            Assert.That(TabNames, Is.EqualTo("One Two Three"));
            Assert.That(PinNames, Is.EqualTo("a b c d"));
        }

        [Test]
        public void PlacePin_FurtherDown_LandsInFrontOfThePinUnderIt()
        {
            _store.PlacePin(One.Items[0], One, One.Items[3]);
            Done();
            Assert.That(PinNames, Is.EqualTo("b c a d"));
        }

        [Test]
        public void PlacePin_FurtherUp_LandsInFrontOfThePinUnderIt()
        {
            _store.PlacePin(One.Items[3], One, One.Items[1]);
            Done();
            Assert.That(PinNames, Is.EqualTo("a d b c"));
        }

        [Test]
        public void PlaceTab_InAnotherGroup_TakesItsPinsAlong()
        {
            var beta = _store.Groups[1];
            _store.PlaceTab(One, beta, beta.Tabs[0]);
            Done();

            Assert.That(_store.Groups.First(g => g.Name == "Beta").Tabs.Select(t => t.Name), Is.EqualTo(new[] { "One", "Beta" }));
            Assert.That(TabNames, Is.EqualTo("Two Three"));
            Assert.That(PinNames, Is.EqualTo("a b c d"));
        }

        [Test]
        public void RenameTab_CapitalsOnly_ChangesTheName()
        {
            _store.RenameTab(One, "ONE");
            Done();
            Assert.That(TabNames, Is.EqualTo("ONE Two Three"));
        }

        [Test]
        public void Edits_WithATabFromBeforeTheOthers_StillReachIt()
        {
            var two = _store.Groups[0].Tabs[1];
            _store.MoveGroup(_store.Groups[0], 1);
            _store.RenameTab(two, "Second");
            _store.MoveTab(two, -1);
            _store.RenameTab(two, "First");
            Done();

            Assert.That(GroupNames, Is.EqualTo("Beta Alpha Gamma"));
            Assert.That(TabNames, Is.EqualTo("First One Three"));
        }

        [Test]
        public void SetActiveTab_FollowsTheTab()
        {
            _store.SetActiveTab(_store.Groups[0], 0);
            _store.MoveTab(_store.Groups[0].Tabs[0], 2 - 1);
            _store.MoveGroup(_store.Groups[0], 2);
            Done();
            Assert.That(_store.Groups.First(g => g.Name == "Alpha").Active.Name, Is.EqualTo("One"));
        }

        [Test]
        public void AddTab_IsTheEditedTab()
        {
            _store.AddTab(_store.Groups[0], "Four");
            Done();
            Assert.That(TabNames, Is.EqualTo("One Two Three Four"));
            Assert.That(Path.GetFileName(_store.EditedTab), Is.EqualTo("04_Four"));
        }

        [Test]
        public void CopyGroupTo_AnotherProfile_KeepsTheGroupHere()
        {
            var other = Path.Combine(_temp.Path, "Other");
            Directory.CreateDirectory(Path.Combine(other, @"01_Omega\01_Omega"));
            _store.CopyGroupTo(_store.Groups[0], other);
            Done();

            Assert.That(GroupNames, Is.EqualTo("Alpha Beta Gamma"));
            Assert.That(Directory.GetDirectories(other).Select(Path.GetFileName), Is.EqualTo(new[] { "01_Omega", "02_Alpha" }));
            Assert.That(Directory.GetFiles(Path.Combine(other, @"02_Alpha\01_One")).Length, Is.EqualTo(4));
        }

        [Test]
        public void MoveGroupTo_AnotherProfile_TakesTheGroupAway()
        {
            var other = Path.Combine(_temp.Path, "Other");
            _store.MoveGroup(_store.Groups[0], 1);
            _store.MoveGroupTo(_store.Groups[0], other);
            Done();

            Assert.That(GroupNames, Is.EqualTo("Beta Gamma"));
            Assert.That(Directory.GetFiles(Path.Combine(other, @"01_Alpha\01_One")).Length, Is.EqualTo(4));
        }

        [Test]
        public void Scan_WhenTheGroupsFolderCannotBeRead_KeepsTheGroups()
        {
            var root = _store.Root;
            Directory.Move(root, root + " away");
            File.WriteAllText(root, "a file in its place");
            _store.ReadOnce();
            Done();
            Assert.That(GroupNames, Is.EqualTo("Alpha Beta Gamma"));
            Assert.That(_store.Notice, Is.Null);

            File.Delete(root);
            Directory.Move(root + " away", root);
        }

        [Test]
        public void Watcher_AfterTheGroupsFolderWasOutOfReach_FollowsItAgain()
        {
            var root = _store.Root;
            Directory.Delete(root, true);
            File.WriteAllText(root, "a file in its place");
            _store.Reload();
            Done();
            Assert.That(GroupNames, Is.EqualTo("Alpha Beta Gamma"));

            File.Delete(root);
            Directory.CreateDirectory(Path.Combine(root, @"01_New\01_New"));
            Assert.That(() => GroupNames, Is.EqualTo("New").After(5000, 50));

            Directory.CreateDirectory(Path.Combine(root, @"02_Later\01_Later"));
            Assert.That(() => GroupNames, Is.EqualTo("New Later").After(5000, 50));
        }

        [Test]
        public void Reload_WithATextThatIsNotAPath_SaysThatItCannotBeRead()
        {
            var root = _store.Root;
            _settings.Current.GroupsPath = "C:\\a|b";
            _store.Reload();
            Assert.That(() => _store.Notice, Is.EqualTo("C:\\a|b cannot be read.").After(5000, 50));
            Assert.That(_store.Groups, Is.Empty);

            _settings.Current.GroupsPath = root;
            _store.Reload();
            Done();
            Assert.That(_store.Notice, Is.Null);
            Assert.That(GroupNames, Is.EqualTo("Alpha Beta Gamma"));
        }

        [Test]
        public void CreateGroup_BeforeAProfileSwitch_AddsItToTheProfileOnScreen()
        {
            var root = _store.Root;
            _store.CreateGroup("Delta", Path.GetPathRoot(_temp.Path));
            _settings.Current.GroupsPath = Path.Combine(_temp.Path, "Other");
            _store.Reload();
            Assert.That(() => Directory.Exists(Path.Combine(root, "04_Delta")), Is.True.After(5000, 50));
            Done();
            Assert.That(Directory.GetDirectories(Path.Combine(_temp.Path, "Other")), Is.Empty);
        }

        [Test]
        public void Start_WithNoGroupsFolder_MakesItWithDefaultGroups()
        {
            var settings = new SettingsStore(Path.Combine(_temp.Path, "Fresh"));
            settings.Load();
            settings.Current.GroupsPath = Path.Combine(_temp.Path, "Fresh", "Groups");
            using (var store = new GroupStore(settings))
            {
                store.Start();
                Done();
                Assert.That(store.Groups.Select(g => g.Name), Is.EqualTo(new[] { "Library" }));
            }
        }
    }
}

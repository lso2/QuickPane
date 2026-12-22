// SettingsStoreTests.cs
// Purpose: unit tests for SettingsStore save, load and migration.
// Reason: pure-logic checks that run with no window and no Explorer.
// Defines: SettingsStoreTests.
// Origin: from jprisant's fork, commit 7821277 (MIT, see NOTICE.md).
// Doc: docs/notes/tests/QuickPane.Tests/SettingsStoreTests.cs.md
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using NUnit.Framework;
using QuickPane.Models;
using QuickPane.Services;

namespace QuickPane.Tests
{
    /// <summary>
    /// Tests SettingsStore inside a temp folder, through the internal (string dir) constructor. The
    /// public constructor uses the real %APPDATA%\QuickPane and is not called here. Load() creates the
    /// groups folder, and LoadActiveToTop() copies the active profile's path over the top-level one.
    /// The test settings point GroupsPath and the single profile's GroupsPath inside the temp folder.
    /// </summary>
    [TestFixture]
    public class SettingsStoreTests
    {
        private static void WriteSettingsFile(string dir, string groupsPath)
        {
            var settings = AppSettings.CreateDefault();
            settings.GroupsPath = groupsPath;
            settings.Profiles = new List<Profile>
            {
                new Profile { Name = "Profile 1", GroupsPath = groupsPath, RecentsMaxCount = 15, SidebarWidthPx = 220 }
            };

            var file = Path.Combine(dir, "settings.json");
            using (var fs = File.Create(file))
            {
                var ser = new DataContractJsonSerializer(typeof(AppSettings));
                ser.WriteObject(fs, settings);
            }
        }

        [Test]
        public void Load_ReadsGroupsPathFromTheActiveProfile()
        {
            using (var temp = new TempDir())
            {
                var groupsPath = Path.Combine(temp.Path, "Groups");
                WriteSettingsFile(temp.Path, groupsPath);

                var store = new SettingsStore(temp.Path);
                store.Load();

                Assert.That(store.Current.GroupsPath, Is.EqualTo(groupsPath));
            }
        }

        [Test]
        public void SaveThenLoad_RoundTripsAChangedValue()
        {
            using (var temp = new TempDir())
            {
                var groupsPath = Path.Combine(temp.Path, "Groups");
                WriteSettingsFile(temp.Path, groupsPath);

                var store = new SettingsStore(temp.Path);
                store.Load();
                store.Current.RecentsMaxCount = 33;
                store.Save();
                store.Flush(); // the file is written on a background thread

                var reloaded = new SettingsStore(temp.Path);
                reloaded.Load();

                Assert.That(reloaded.Current.RecentsMaxCount, Is.EqualTo(33));
            }
        }

        [Test]
        public void Load_TakesAFileWithAByteOrderMark()
        {
            using (var temp = new TempDir())
            {
                var groupsPath = Path.Combine(temp.Path, "Groups");
                WriteSettingsFile(temp.Path, groupsPath);
                var file = Path.Combine(temp.Path, "settings.json");
                File.WriteAllText(file, File.ReadAllText(file), new UTF8Encoding(true)); // as Notepad saves it

                var store = new SettingsStore(temp.Path);
                store.Load();

                Assert.That(store.Current.GroupsPath, Is.EqualTo(groupsPath));
                Assert.That(store.UnreadableCopy, Is.Null);
            }
        }

        [Test]
        public void Load_KeepsACopyOfAFileItCannotRead()
        {
            using (var temp = new TempDir())
            {
                File.WriteAllText(Path.Combine(temp.Path, "settings.json"), "{ \"groupsPath\": \"C:\\\\Pins\", ");

                var store = new SettingsStore(temp.Path);
                store.Load();

                Assert.That(store.UnreadableCopy, Is.Not.Null);
                Assert.That(File.ReadAllText(store.UnreadableCopy), Does.Contain("Pins"));
            }
        }

        [Test]
        public void RemoveProfile_BeforeTheActiveOne_KeepsTheActiveOne()
        {
            using (var temp = new TempDir())
            {
                var store = StoreWithProfiles(temp.Path, "Main", "Work", "School");
                store.SwitchProfile(1);

                store.RemoveProfile(0);

                Assert.That(store.Current.ActiveProfile.Name, Is.EqualTo("Work"));
                Assert.That(store.Current.GroupsPath, Is.EqualTo(Path.Combine(temp.Path, "Work")));
            }
        }

        [Test]
        public void AddProfile_WithANameInUse_GetsItsOwnGroupsFolder()
        {
            using (var temp = new TempDir())
            {
                var store = StoreWithProfiles(temp.Path, "Main");

                var first = store.AddProfile("Side work");
                var second = store.AddProfile("Side work");

                Assert.That(second.GroupsPath, Is.Not.EqualTo(first.GroupsPath));
            }
        }

        private static SettingsStore StoreWithProfiles(string dir, params string[] names)
        {
            WriteSettingsFile(dir, Path.Combine(dir, names[0]));
            var store = new SettingsStore(dir);
            store.Load();
            store.Current.Profiles = new List<Profile>();
            foreach (var name in names)
                store.Current.Profiles.Add(new Profile { Name = name, GroupsPath = Path.Combine(dir, name), RecentsMaxCount = 15, SidebarWidthPx = 220 });
            store.Current.ActiveProfileIndex = 0;
            store.Current.LoadActiveToTop();
            return store;
        }
    }
}

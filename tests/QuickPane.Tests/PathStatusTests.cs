// PathStatusTests.cs
// Purpose: unit tests for what is known about a path after Windows reports a change to a folder.
// Reason: a pin is drawn as missing from this answer, and only the paths a change can touch are checked again.
// Defines: PathStatusTests.
// Doc: docs/notes/tests/QuickPane.Tests/PathStatusTests.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using QuickPane.Services;

namespace QuickPane.Tests
{
    [TestFixture]
    public class PathStatusTests
    {
        private TempDir _temp;
        private string _work, _deep;

        [SetUp]
        public void SetUp()
        {
            _temp = new TempDir();
            _work = Path.Combine(_temp.Path, "Work");
            _deep = Path.Combine(_work, @"2026\December");
            Directory.CreateDirectory(_deep);
            PathStatus.Touch(_work);
            PathStatus.Touch(_deep);
            Assert.That(() => PathStatus.ConfirmedAlive(_work) && PathStatus.ConfirmedAlive(_deep), Is.True.After(5000, 20));
        }

        [TearDown]
        public void TearDown() { _temp.Dispose(); }

        private static void Report(string folder)
        {
            PathStatus.FoldersChanged(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { folder });
        }

        [Test]
        public void FoldersChanged_ForADeletedFolder_ChecksItAndThePathsInIt()
        {
            Directory.Delete(_work, true);
            Report(_work.ToUpperInvariant());
            Assert.That(() => PathStatus.IsAlive(_work) || PathStatus.IsAlive(_deep), Is.False.After(5000, 20));

            Directory.CreateDirectory(_deep);
            Report(_temp.Path);
            Assert.That(() => PathStatus.IsAlive(_work) && PathStatus.IsAlive(_deep), Is.True.After(5000, 20));
        }

        [Test]
        public void FoldersChanged_ForAnotherFolder_KeepsTheAnswer()
        {
            Directory.Delete(_work, true);
            Report(_work + "shop");
            Report(Path.Combine(_deep, "Week 1"));
            Assert.That(() => PathStatus.IsAlive(_work) && PathStatus.IsAlive(_deep), Is.True.After(300));
        }
    }
}

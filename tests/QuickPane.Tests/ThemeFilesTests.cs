// ThemeFilesTests.cs
// Purpose: unit tests for the theme files: all of them load, and all of them have the same keys.
// Reason: a key that is missing in 1 theme shows only on a PC with that theme.
// Defines: ThemeFilesTests.
// Doc: docs/notes/tests/QuickPane.Tests/ThemeFilesTests.cs.md
using System;
using System.Linq;
using System.Threading;
using System.Windows;
using NUnit.Framework;

namespace QuickPane.Tests
{
    [TestFixture, Apartment(ApartmentState.STA)]
    public class ThemeFilesTests
    {
        private static string[] KeysOf(string file)
        {
            var theme = (ResourceDictionary)Application.LoadComponent(new Uri("/QuickPane;component/Themes/" + file, UriKind.Relative));
            return theme.Keys.OfType<string>().OrderBy(k => k, StringComparer.Ordinal).ToArray();
        }

        [TestCase("Theme.Light.xaml")]
        [TestCase("Theme.Contrast.xaml")]
        public void ThemeFile_HasTheKeysOfTheDarkTheme(string file)
        {
            Assert.That(KeysOf(file), Is.EqualTo(KeysOf("Theme.Dark.xaml")));
        }
    }
}

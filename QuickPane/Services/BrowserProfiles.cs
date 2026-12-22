// BrowserProfiles.cs
// Purpose: reads the profiles a browser is set up with, for the Recent Apps rows that open each profile.
// Reason: launching a browser without a profile argument opens the profile used last.
// Defines: BrowserProfiles, BrowserProfiles.Profile.
// Doc: docs/notes/QuickPane/Services/BrowserProfiles.cs.md
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace QuickPane.Services
{
    /// <summary>
    /// The profiles a browser is set up with, so a row in the pane can open the window you actually
    /// meant. Browsers keep several signed-in identities behind one executable, and opening the program
    /// plainly lands in whichever was used last, which is rarely the one being reached for.
    /// </summary>
    internal static class BrowserProfiles
    {
        public sealed class Profile
        {
            public string Name;        // what the browser calls it, e.g. "Global Payments"
            public string Arguments;   // what opens it
        }

        /// <summary>
        /// Where each browser keeps its profile list. Chromium decides this from its brand rather than
        /// from where it was installed, so the folder is matched from the path the program runs at.
        /// </summary>
        private static readonly Tuple<string, Func<string>>[] ChromiumDataDirs =
        {
            Tuple.Create<string, Func<string>>(@"BraveSoftware\Brave-Browser-Nightly", () => Local(@"BraveSoftware\Brave-Browser-Nightly\User Data")),
            Tuple.Create<string, Func<string>>(@"BraveSoftware\Brave-Browser-Beta", () => Local(@"BraveSoftware\Brave-Browser-Beta\User Data")),
            Tuple.Create<string, Func<string>>(@"BraveSoftware\Brave-Browser", () => Local(@"BraveSoftware\Brave-Browser\User Data")),
            Tuple.Create<string, Func<string>>(@"Chrome SxS", () => Local(@"Google\Chrome SxS\User Data")),
            Tuple.Create<string, Func<string>>(@"Chrome Beta", () => Local(@"Google\Chrome Beta\User Data")),
            Tuple.Create<string, Func<string>>(@"Chrome Dev", () => Local(@"Google\Chrome Dev\User Data")),
            Tuple.Create<string, Func<string>>(@"Google\Chrome", () => Local(@"Google\Chrome\User Data")),
            Tuple.Create<string, Func<string>>(@"Microsoft\Edge", () => Local(@"Microsoft\Edge\User Data")),
            Tuple.Create<string, Func<string>>(@"Vivaldi", () => Local(@"Vivaldi\User Data")),
            Tuple.Create<string, Func<string>>(@"Opera", () => Roaming(@"Opera Software\Opera Stable"))
        };

        private static string Local(string rel)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), rel);
        }

        private static string Roaming(string rel)
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), rel);
        }

        // The profiles read last, by program path. The rows are built from this copy, with no disk access.
        private sealed class Known
        {
            public List<Profile> Profiles;
            public DateTime Written;     // write time of the file they came from
        }

        private static readonly Dictionary<string, Known> Read =
            new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The profiles of the program at <paramref name="exePath"/> as read last, or an empty list
        /// for anything that is not a browser this can read.</summary>
        public static List<Profile> For(string exePath)
        {
            Known known;
            lock (Read)
                return exePath != null && Read.TryGetValue(exePath, out known) ? known.Profiles : new List<Profile>();
        }

        /// <summary>Read a browser's profile list again if its file has changed. True when the list is
        /// different from the one read before. Background threads only.</summary>
        public static bool Refresh(string exePath)
        {
            try
            {
                bool firefox;
                var file = ProfileFile(exePath, out firefox);
                if (file == null || !File.Exists(file)) return false;

                Known known;
                lock (Read) Read.TryGetValue(exePath, out known);
                var written = File.GetLastWriteTimeUtc(file);
                if (known != null && known.Written == written) return false;

                var list = firefox ? Firefox(file) : Chromium(file);
                lock (Read) Read[exePath] = new Known { Profiles = list, Written = written };
                return known == null ? list.Count > 1 : Describe(list) != Describe(known.Profiles);
            }
            catch (Exception ex)
            {
                // A browser locks the file for the moment it rewrites it. The list read before stays in use.
                Log.Info("reading the profiles of '" + exePath + "' failed: " + ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        private static string Describe(List<Profile> list)
        {
            return string.Join("|", list.Select(p => p.Name + ">" + p.Arguments));
        }

        private static string ProfileFile(string exePath, out bool firefox)
        {
            firefox = false;
            if (string.IsNullOrWhiteSpace(exePath)) return null;
            if (string.Equals(Path.GetFileName(exePath), "firefox.exe", StringComparison.OrdinalIgnoreCase))
            {
                firefox = true;
                return Path.Combine(Roaming(@"Mozilla\Firefox"), "profiles.ini");
            }
            var dir = ChromiumDataDir(exePath);
            return dir == null ? null : Path.Combine(dir, "Local State");
        }

        private static string ChromiumDataDir(string exePath)
        {
            foreach (var entry in ChromiumDataDirs)
            {
                if (exePath.IndexOf(entry.Item1, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var dir = entry.Item2();
                if (Directory.Exists(dir)) return dir;
            }
            return null;
        }

        // ---- Chromium ---------------------------------------------------

        /// <summary>
        /// Chromium lists its profiles in Local State under profile/info_cache, keyed by the folder of each
        /// one and carrying the name the person gave it.
        /// </summary>
        private static List<Profile> Chromium(string file)
        {
            var list = new List<Profile>();
            XElement root;
            // Chromium replaces Local State by renaming a new copy over it, and the open shares delete access for that rename.
            using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = JsonReaderWriterFactory.CreateJsonReader(stream, XmlDictionaryReaderQuotas.Max))
            {
                root = XElement.Load(reader);
            }

            var cache = root.Elements("profile").Elements("info_cache").FirstOrDefault();
            if (cache == null) return list;

            foreach (var entry in cache.Elements())
            {
                // Folder names such as "Profile 1" cannot be XML element names, so they arrive escaped.
                var folder = XmlConvert.DecodeName(entry.Name.LocalName);
                if (string.IsNullOrWhiteSpace(folder)) continue;

                var named = entry.Elements("name").FirstOrDefault();
                var name = named == null ? null : named.Value;
                if (string.IsNullOrWhiteSpace(name)) name = folder;

                list.Add(new Profile
                {
                    Name = name,
                    Arguments = "--profile-directory=\"" + folder + "\""
                });
            }

            // "Default" first, then the numbered folders in the order the browser made them.
            return list.OrderBy(p => p.Arguments.Contains("\"Default\"") ? 0 : 1)
                       .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                       .ToList();
        }

        // ---- Firefox ----------------------------------------------------

        /// <summary>Firefox keeps a plain ini beside its profiles, one [ProfileN] block each.</summary>
        private static List<Profile> Firefox(string file)
        {
            var list = new List<Profile>();
            string current = null;
            foreach (var raw in File.ReadAllLines(file))
            {
                var line = raw.Trim();
                if (line.StartsWith("[", StringComparison.Ordinal))
                {
                    current = line.Trim('[', ']');
                    continue;
                }
                if (current == null || !current.StartsWith("Profile", StringComparison.OrdinalIgnoreCase)) continue;

                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (!line.Substring(0, eq).Trim().Equals("Name", StringComparison.OrdinalIgnoreCase)) continue;

                var name = line.Substring(eq + 1).Trim();
                if (name.Length == 0) continue;
                list.Add(new Profile { Name = name, Arguments = "-P \"" + name + "\"" });
            }
            return list;
        }
    }
}

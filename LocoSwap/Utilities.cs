using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Xml.Linq;
using LocoSwap.Properties;
using Serilog;

namespace LocoSwap;
    public static class Utilities
    {
        private static readonly XNamespace Namespace = "http://www.kuju.com/TnT/2003/Delta";
        private static readonly string[] sourceArray = ["LocoSwap_manual.pdf", "LocoSwap_manual.docx"];

        public static IEnumerable<string> EnumerateFilesRecursive(string root, string pattern)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return result;

            var stack = new Stack<string>();
            stack.Push(root);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                string full;
                try { full = Path.GetFullPath(dir); }
                catch { continue; }
                if (!visited.Add(full)) continue;

                try
                {
                    var di = new DirectoryInfo(dir);
                    if (di.Exists && (di.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint && !string.Equals(dir, root, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                catch { continue; }

                try
                {
                    foreach (var file in Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly))
                    {
                        result.Add(file);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to enumerate files in {0}", dir);
                }

                try
                {
                    foreach (var sub in Directory.EnumerateDirectories(dir, "*", SearchOption.TopDirectoryOnly))
                    {
                        try
                        {
                            var sdi = new DirectoryInfo(sub);
                            if ((sdi.Attributes & FileAttributes.ReparsePoint) == FileAttributes.ReparsePoint)
                                continue;
                        }
                        catch { continue; }
                        stack.Push(sub);
                    }
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to enumerate directories in {0}", dir);
                }
            }

            return result;
        }
        public static string GetTempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "LocoSwap");
            Directory.CreateDirectory(dir);
            return dir;
        }
        public static string GetSerzPath()
        {
            return Path.Combine(Settings.Default.TsPath, "serz.exe");
        }
        public static void RemoveFile(string path)
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }
        public static bool ChangeTsPath()
        {
            var valid = false;
            while (!valid)
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog
                {
                    Title = Language.Resources.select_ts_path
                };

                var result = dialog.ShowDialog();
                if (result != true)
                {
                    return false;
                }
                var path = dialog.FolderName;
                var tsExe = Path.Combine(path, "RailWorks.exe");
                if (!File.Exists(tsExe))
                {
                    MessageBox.Show(Language.Resources.msg_ts_path_invalid, Language.Resources.msg_error, MessageBoxButton.OK, MessageBoxImage.Warning);
                    continue;
                }
                Settings.Default.TsPath = path;
                Settings.Default.Save();
                valid = true;
            }
            return true;
        }

        private static readonly string[] LocalisedNames = ["English", "French", "Italian", "German", "Spanish", "Dutch", "Polish", "Russian", "Key"];

        public static void CopyUserLocalisedString(XElement dest, XElement orig)
        {
            if (dest is null || orig is null) return;
            foreach (var name in LocalisedNames)
            {
                XElement destName = dest.Element(name);
                XElement origName = orig.Element(name);
                if (destName is not null && origName is not null)
                {
                    destName.Value = origName.Value;
                }
            }
            dest.Element("Other").Elements().Remove();
        }

        private static readonly FrozenDictionary<string, string> LangConversionTable =
            new Dictionary<string, string>
            {
                { "en", "English" },
                { "fr", "French" },
                { "it", "Italian" },
                { "de", "German" },
                { "es", "Spanish" },
                { "nl", "Dutch" },
                { "pl", "Polish" },
                { "ru", "Russian" }
            }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

        public static string DetermineDisplayName(XElement localisedString)
        {
            if (localisedString is null) return "";

            var lang = Settings.Default.Language;
            if (lang == "") lang = Thread.CurrentThread.CurrentCulture.TwoLetterISOLanguageName;
            var convertedLang = "en";
            if (LangConversionTable.ContainsKey(lang))
            {
                convertedLang = LangConversionTable[lang];
            }
            XElement preferredElement = localisedString.Element(convertedLang);
            if (preferredElement is not null)
            {
                if (preferredElement.Value != "") return preferredElement.Value;
            }

            var result = "";
            foreach (XElement localisedName in localisedString.Elements())
            {
                if (localisedName.Name == "Other" || localisedName.Name == "Key") continue;
                if (localisedName.Value != "")
                {
                    result = localisedName.Value;
                    break;
                }
            }
            return result;
        }

        public static (ulong First, ulong Second) GetUUIDLongs(Guid guid)
        {
            return (
                BitConverter.ToUInt64(guid.ToByteArray(), 0),
                BitConverter.ToUInt64(guid.ToByteArray(), 8));
        }

        public static XElement GenerateCGUID()
        {
            var guid = Guid.NewGuid();
            var ulongs = GetUUIDLongs(guid);
            var cGUID = new XElement("cGUID");
            var UUID = new XElement("UUID");

            var e1 = new XElement("e");
            e1.SetAttributeValue(Namespace + "type", "sUInt64");
            e1.SetValue(ulongs.Item1);

            var e2 = new XElement("e");
            e2.SetAttributeValue(Namespace + "type", "sUInt64");
            e2.SetValue(ulongs.Item2);

            UUID.Add(e1, e2);

            var devString = new XElement("DevString");
            devString.SetAttributeValue(Namespace + "type", "cDeltaString");
            devString.SetValue(guid.ToString());

            cGUID.Add(UUID, devString);
            return cGUID;
        }

        public static XElement GenerateEntityContainerItem()
        {
            XElement newNode = new XElement("e");
            newNode.SetAttributeValue(Namespace + "numElements", "16");
            newNode.SetAttributeValue(Namespace + "elementType", "sFloat32");
            newNode.SetAttributeValue(Namespace + "precision", "string");
            newNode.SetValue("1.0000000 0.0000000 0.0000000 0.0000000 0.0000000 1.0000000 0.0000000 0.0000000 0.0000000 0.0000000 1.0000000 0.0000000 0.0000000 0.0000000 0.0000000 1.0000000");
            return newNode;
        }

        public static XElement GenerateCargoComponentItem(string val, string altEncoding)
        {
            XElement newNode = new XElement("e");
            newNode.SetAttributeValue(Namespace + "type", "sFloat32");
            newNode.SetAttributeValue(Namespace + "alt_encoding", altEncoding);
            newNode.SetAttributeValue(Namespace + "precision", "string");
            newNode.SetValue(val);
            return newNode;
        }

        public static class StaticRandom
        {
            private static int seed;

            private static readonly ThreadLocal<Random> threadLocal = new(() => new Random(Interlocked.Increment(ref seed)));

            static StaticRandom()
            {
                seed = Environment.TickCount;
            }

            public static Random Instance { get { return threadLocal.Value; } }
        }

        public static void OpenManual()
        {
            var baseDir = AppContext.BaseDirectory;
            string manualFileName = sourceArray.Select(f => Path.Combine(baseDir, f))
                .FirstOrDefault(File.Exists);

            if (manualFileName is null)
            {
                MessageBox.Show(Language.Resources.msg_manual_not_found, Language.Resources.msg_message,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = manualFileName, UseShellExecute = true });
        }
    }

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace WindowsFreshStart
{
    sealed class Release
    {
        internal string Version;
        internal string Page;     // its page on GitHub
        internal string Url;      // the archive
        internal string Sha256;   // as GitHub reports it
    }

    // Updates from the releases on GitHub: look, download, check, put the new files in place. No window code here.
    static class Updater
    {
        const string Repository = "https://github.com/Den-Ka/windows-fresh-start/";
        const string Feed = "https://api.github.com/repos/Den-Ka/windows-fresh-start/releases?per_page=20";
        const string Archive = "Windows-Fresh-Start.zip";
        internal const string ExeName = "Windows Fresh Start.exe";
        internal const string ReleasesPage = Repository + "releases";
        // The user may have edited these: their own programs are carried over into the new files.
        internal static readonly string[] Editable = { "windows.steps.json", "windows.steps.en.json", "actions.json" };
        // Never touched by an update.
        static readonly string[] Personal = { "Profile", Catalog.BackgroundsFolder };

        internal static string Current
        {
            get
            {
                var entry = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(typeof(Updater).Assembly, typeof(AssemblyInformationalVersionAttribute));
                return entry == null ? "0.0.0" : entry.InformationalVersion;
            }
        }

        // ── Versions: 1.3.0-beta.2 < 1.3.0-beta.10 < 1.3.0 ──

        static bool Parse(string text, out Version number, out string[] stage)
        {
            var match = Regex.Match(text ?? "", @"\Av?(\d{1,6}\.\d{1,6}\.\d{1,6})(?:-([0-9A-Za-z.-]+))?\z");
            number = match.Success ? new Version(match.Groups[1].Value) : null;
            stage = match.Success && match.Groups[2].Success ? match.Groups[2].Value.Split('.') : new string[0];
            return match.Success;
        }

        internal static int Compare(string left, string right)
        {
            Version a, b;
            string[] x, y;
            if (!Parse(left, out a, out x) || !Parse(right, out b, out y)) throw new FormatException(left + " / " + right);
            int order = a.CompareTo(b);
            if (order != 0) return order;
            if (x.Length == 0 || y.Length == 0) return y.Length.CompareTo(x.Length);   // a full release is newer than its betas
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
            {
                int m, n;
                bool first = Int32.TryParse(x[i], out m), second = Int32.TryParse(y[i], out n);
                order = first && second ? m.CompareTo(n) : first ? -1 : second ? 1 : String.CompareOrdinal(x[i], y[i]);
                if (order != 0) return order;
            }
            return x.Length.CompareTo(y.Length);
        }

        // The newest release above the current version, or null. Betas are offered only to those who already run a beta.
        internal static Release Pick(string answer, string current)
        {
            Version number;
            string[] stage;
            if (!Parse(current, out number, out stage)) return null;
            bool beta = stage.Length != 0;
            Release best = null;
            foreach (var item in new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(answer))
            {
                string tag = Text(item, "tag_name");
                if (!Parse(tag, out number, out stage) || Equals(item["draft"], true)) continue;
                if (!beta && (Equals(item["prerelease"], true) || stage.Length != 0)) continue;
                if (Compare(tag, current) <= 0 || (best != null && Compare(tag, best.Version) <= 0)) continue;
                foreach (var asset in ((IEnumerable)item["assets"]).OfType<Dictionary<string, object>>())
                {
                    string url = Text(asset, "browser_download_url"), digest = Text(asset, "digest");
                    if (Text(asset, "name") != Archive || !url.StartsWith(Repository + "releases/download/", StringComparison.Ordinal)) continue;
                    if (!Regex.IsMatch(digest, @"\Asha256:[0-9a-f]{64}\z")) continue;   // nothing to check the download against
                    best = new Release { Version = tag.TrimStart('v'), Page = Repository + "releases/tag/" + tag, Url = url, Sha256 = digest.Substring(7) };
                }
            }
            return best;
        }

        static string Text(Dictionary<string, object> item, string key)
        {
            object value;
            return item.TryGetValue(key, out value) ? value as string ?? "" : "";
        }

        // ── Network ──

        static HttpWebResponse Get(string url)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2: not on by default in .NET 4
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "Windows-Fresh-Start";
            request.Timeout = request.ReadWriteTimeout = 15000;
            return (HttpWebResponse)request.GetResponse();
        }

        internal static Release Latest()
        {
            using (var response = Get(Feed))
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) return Pick(reader.ReadToEnd(), Current);
        }

        // Downloads the archive, checks its hash and unpacks it. Returns the folder with the new app.
        internal static string Fetch(Release release, string folder, Action<double> progress, Func<bool> cancelled)
        {
            Clean(folder);
            Directory.CreateDirectory(folder);
            string archive = Path.Combine(folder, Archive);
            using (var response = Get(release.Url))
            using (var input = response.GetResponseStream())
            using (var output = File.Create(archive))
            {
                var buffer = new byte[81920];
                long done = 0;
                for (int read; (read = input.Read(buffer, 0, buffer.Length)) > 0; )
                {
                    if (cancelled()) throw new OperationCanceledException();
                    output.Write(buffer, 0, read);
                    done += read;
                    if (response.ContentLength > 0) progress(done / (double)response.ContentLength);
                }
            }
            return Unpack(archive, release.Sha256, Path.Combine(folder, "new"));
        }

        internal static string Unpack(string archive, string sha256, string folder)
        {
            using (var hash = SHA256.Create())
            using (var file = File.OpenRead(archive))
                if (!String.Equals(BitConverter.ToString(hash.ComputeHash(file)).Replace("-", ""), sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(L.T("Скачанный архив повреждён: его контрольная сумма не совпала с GitHub.", "The downloaded archive is damaged: its checksum differs from the one on GitHub."));
            ZipFile.ExtractToDirectory(archive, folder);
            string exe = Directory.GetFiles(folder, ExeName, SearchOption.AllDirectories).FirstOrDefault();
            if (exe == null) throw new InvalidDataException(L.T("В архиве нет программы.", "The archive has no app in it."));
            return Path.GetDirectoryName(exe);
        }

        // The new app checks its own catalog before anything is replaced.
        internal static void Validate(string package)
        {
            using (var process = Process.Start(new ProcessStartInfo(Path.Combine(package, ExeName), "--validate") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = package }))
            {
                if (!process.WaitForExit(60000)) { try { process.Kill(); } catch (Exception) { } }
                else if (process.ExitCode == 0) return;
            }
            throw new InvalidDataException(L.T("Новая версия не прошла собственную проверку.", "The new version did not pass its own check."));
        }

        internal static void Clean(string folder)
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        // ── Replacing the files ──

        // Moves the files that get replaced into "backup" and puts the new ones in place; on any error everything goes back.
        // Windows lets a running EXE be moved, so the app can replace itself. Files the new version does not have stay.
        internal static void Install(string package, string root, string exe, string backup)
        {
            try { Clean(backup); }
            catch (Exception) { backup += "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"); }
            var moved = new List<KeyValuePair<string, string>>();
            var added = new List<string>();
            try
            {
                foreach (string source in Directory.GetFiles(package, "*", SearchOption.AllDirectories))
                {
                    string name = source.Substring(package.Length).TrimStart('\\');
                    if (Personal.Any(p => name.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                    string target = name.Equals(ExeName, StringComparison.OrdinalIgnoreCase) ? exe : Path.Combine(root, name);
                    if (File.Exists(target))
                    {
                        string old = Path.Combine(backup, name);
                        Directory.CreateDirectory(Path.GetDirectoryName(old));
                        Patiently(() => File.Move(target, old));
                        moved.Add(new KeyValuePair<string, string>(old, target));
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    added.Add(target);
                    File.Copy(source, target);
                }
            }
            catch (Exception)
            {
                foreach (string file in added) { try { File.Delete(file); } catch (Exception) { } }
                foreach (var pair in moved) { try { File.Move(pair.Key, pair.Value); } catch (Exception) { } }
                throw;
            }
        }

        // An antivirus or a check that is just ending may hold a file for a moment.
        static void Patiently(Action action)
        {
            for (int left = 10; ; left--)
            {
                try { action(); return; }
                catch (IOException) { if (left == 0) throw; }
                Thread.Sleep(200);
            }
        }

        // ── The user's own programs in the catalog ──

        // Compares the user's files with the ones this version came with (kept inside the EXE) and carries the differences
        // over into the new package. Returns the names of the files that were merged.
        internal static List<string> KeepEdits(string root, string package, Func<string, string> original)
        {
            var merged = new List<string>();
            foreach (string name in Editable)
            {
                string mine = Path.Combine(root, "Steps", name), next = Path.Combine(package, "Steps", name);
                if (!File.Exists(mine) || !File.Exists(next)) continue;
                object own = Read(File.ReadAllText(mine)), shipped = Read(original(name));
                if (Same(own, shipped)) continue;
                var text = new StringBuilder();
                Write(text, Merge(own, shipped, Read(File.ReadAllText(next))), "");
                Read(text.ToString());   // must still be valid
                File.WriteAllText(next, text.Append("\r\n").ToString(), new UTF8Encoding(false));
                merged.Add(name);
            }
            return merged;
        }

        internal static string Shipped(string name)
        {
            using (var stream = typeof(Updater).Assembly.GetManifestResourceStream(name))
            using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd();
        }

        static object Read(string json) { return new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.DeserializeObject(json); }

        static bool Same(object a, object b)
        {
            var left = new StringBuilder();
            var right = new StringBuilder();
            Write(left, a, "");
            Write(right, b, "");
            return left.ToString() == right.ToString();
        }

        static Dictionary<string, object> ById(object value)
        {
            var list = value as object[];
            if (list == null || list.Length == 0) return null;
            var result = new Dictionary<string, object>();
            foreach (var item in list)
            {
                var entry = item as Dictionary<string, object>;
                object id;
                if (entry == null || !entry.TryGetValue("Id", out id) || !(id is string) || result.ContainsKey((string)id)) return null;
                result.Add((string)id, entry);
            }
            return result;
        }

        static object Merge(object mine, object shipped, object next)
        {
            if (Same(mine, shipped)) return next;
            if (Same(next, shipped)) return mine;
            var m = mine as Dictionary<string, object>;
            var s = shipped as Dictionary<string, object>;
            var n = next as Dictionary<string, object>;
            if (m != null && s != null && n != null)
            {
                var result = new Dictionary<string, object>();
                foreach (var pair in n)
                    if (!m.ContainsKey(pair.Key)) { if (!s.ContainsKey(pair.Key)) result[pair.Key] = pair.Value; }   // else: the user removed it
                    else result[pair.Key] = s.ContainsKey(pair.Key) ? Merge(m[pair.Key], s[pair.Key], pair.Value) : m[pair.Key];
                foreach (var pair in m) if (!n.ContainsKey(pair.Key) && !s.ContainsKey(pair.Key)) result[pair.Key] = pair.Value;
                return result;
            }
            Dictionary<string, object> mineById = ById(mine), shippedById = ById(shipped), nextById = ById(next);
            if (mineById != null && shippedById != null && nextById != null)
                return ((Dictionary<string, object>)Merge(mineById, shippedById, nextById)).Values.ToArray();
            object[] own = mine as object[], old = shipped as object[], fresh = next as object[];
            if (own != null && old != null && fresh != null && own.Concat(old).Concat(fresh).All(x => x is string))
                return fresh.Where(x => own.Contains(x) || !old.Contains(x)).Concat(own.Where(x => !old.Contains(x) && !fresh.Contains(x))).ToArray();
            // Both changed the same thing: a plain value stays the user's, anything with a structure follows the new handler.
            return mine is IEnumerable && !(mine is string) || next is IEnumerable && !(next is string) ? next : mine;
        }

        static void Write(StringBuilder text, object value, string indent)
        {
            var entries = value as Dictionary<string, object>;
            var list = value as object[];
            if (entries == null && list == null) { text.Append(Scalar(value)); return; }
            string flat = Flat(value);
            // Lists of steps and of registry values stay readable: short things on one line, the rest one entry per line.
            if (flat.Length <= 150 && indent.Length > 0) { text.Append(flat); return; }
            string deeper = indent + "  ";
            var parts = entries != null ? entries.Select(x => new KeyValuePair<string, object>(Scalar(x.Key) + ": ", x.Value)) : list.Select(x => new KeyValuePair<string, object>("", x));
            text.Append(entries != null ? "{" : "[");
            string separator = "\r\n";
            foreach (var part in parts)
            {
                text.Append(separator).Append(deeper).Append(part.Key);
                Write(text, part.Value, deeper);
                separator = ",\r\n";
            }
            text.Append("\r\n").Append(indent).Append(entries != null ? "}" : "]");
        }

        static string Flat(object value)
        {
            var entries = value as Dictionary<string, object>;
            if (entries != null) return entries.Count == 0 ? "{}" : "{ " + String.Join(", ", entries.Select(x => Scalar(x.Key) + ": " + Flat(x.Value))) + " }";
            var list = value as object[];
            return list != null ? "[" + String.Join(", ", list.Select(Flat)) + "]" : Scalar(value);
        }

        static string Scalar(object value)
        {
            if (value == null) return "null";
            if (value is bool) return (bool)value ? "true" : "false";
            var text = value as string;
            if (text == null) return Convert.ToString(value, CultureInfo.InvariantCulture);
            var result = new StringBuilder("\"");
            foreach (char c in text)
                if (c == '"' || c == '\\') result.Append('\\').Append(c);
                else if (c == '\n') result.Append("\\n");
                else if (c == '\t') result.Append("\\t");
                else if (c < ' ') result.Append("\\u").Append(((int)c).ToString("x4"));
                else result.Append(c);
            return result.Append('"').ToString();
        }

        // ── Self-test (--validate): returns what is wrong, or null ──

        internal static string SelfTest()
        {
            var order = new[] { "1.2.0", "1.3.0-beta.2", "v1.3.0-beta.10", "1.3.0-rc.1", "1.3.0", "1.10.0" };
            for (int i = 0; i < order.Length; i++)
                for (int j = 0; j < order.Length; j++)
                    if (Math.Sign(Compare(order[i], order[j])) != Math.Sign(i.CompareTo(j))) return "Versions: " + order[i] + " / " + order[j];
            Func<string, bool, string> release = (tag, beta) => "{\"tag_name\":\"" + tag + "\",\"draft\":false,\"prerelease\":" + (beta ? "true" : "false") +
                ",\"assets\":[{\"name\":\"" + Archive + "\",\"digest\":\"sha256:" + new string('a', 64) + "\",\"browser_download_url\":\"" + Repository + "releases/download/" + tag + "/" + Archive + "\"}]}";
            string feed = "[" + release("v1.4.0-beta.1", true) + "," + release("v1.2.0", false) + "," + release("v1.3.0", false) + "]";
            Func<string, string> pick = current => { var found = Pick(feed, current); return found == null ? null : found.Version; };
            if (pick("1.2.0") != "1.3.0" || pick("1.3.0") != null || pick("1.3.0-beta.2") != "1.4.0-beta.1" || pick("1.4.0-beta.1") != null) return "Choice of a release";
            if (Pick(feed.Replace("sha256:", "md5:"), "1.2.0") != null || Pick(feed.Replace("github.com", "example.com"), "1.2.0") != null) return "Release without a trusted file";

            string shipped = "[{\"Id\":\"A\",\"Title\":\"a\",\"Choices\":[\"1\",\"2\"]},{\"Id\":\"B\",\"Title\":\"b\"},{\"Id\":\"C\",\"Title\":\"c\"}]";
            string mine = "[{\"Id\":\"A\",\"Title\":\"a\",\"Choices\":[\"1\",\"2\",\"мой\"]},{\"Id\":\"B\",\"Title\":\"b\"},{\"Id\":\"C\",\"Title\":\"my\"},{\"Id\":\"I40\",\"Title\":\"\\\"x\\\" \\\\ y\"}]";
            string next = "[{\"Id\":\"N\",\"Title\":\"n\"},{\"Id\":\"A\",\"Title\":\"a2\",\"Choices\":[\"1\",\"3\"]},{\"Id\":\"C\",\"Title\":\"c2\"}]";
            string expected = "[{\"Id\":\"N\",\"Title\":\"n\"},{\"Id\":\"A\",\"Title\":\"a2\",\"Choices\":[\"1\",\"3\",\"мой\"]},{\"Id\":\"C\",\"Title\":\"my\"},{\"Id\":\"I40\",\"Title\":\"\\\"x\\\" \\\\ y\"}]";
            if (!Same(Merge(Read(mine), Read(shipped), Read(next)), Read(expected))) return "Merging the user's programs";
            foreach (string name in Editable)
            {
                var text = new StringBuilder();
                Write(text, Read(Shipped(name)), "");
                if (!Same(Read(text.ToString()), Read(Shipped(name)))) return "Rewriting " + name;
            }
            return null;
        }
    }
}

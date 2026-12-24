using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace WindowsFreshStart
{
    // Steps the user marked as done by hand: Windows offers no way to check them ("ManualDone" in the catalog).
    // Kept in Profile\done-by-hand.json apart from the saved choices, and only for this Windows and this account:
    // the folder travels to the next install, where the same steps have to be done again.
    sealed class DoneMarks
    {
        readonly string path;    // null: keep the marks in memory only (preview)
        readonly string owner;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        Dictionary<string, List<string>> all = new Dictionary<string, List<string>>();

        internal DoneMarks(string path, string owner)
        {
            this.path = path;
            this.owner = owner;
            try { if (path != null && File.Exists(path)) all = json.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(path)) ?? all; }
            catch (Exception) { }   // an unreadable file only means the steps are offered again
        }

        internal bool Has(string id)
        {
            List<string> marks;
            return all.TryGetValue(owner, out marks) && marks != null && marks.Contains(id);
        }

        internal void Set(string id, bool done)
        {
            List<string> marks;
            if (!all.TryGetValue(owner, out marks) || marks == null) all[owner] = marks = new List<string>();
            marks.Remove(id);
            if (done) marks.Add(id);
            if (path == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, json.Serialize(all), new UTF8Encoding(false));
        }

        // A clean install changes both parts. Only a hash is stored: the folder may be shared.
        internal static string ThisWindows()
        {
            string machine = "";
            using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                if (key != null) machine = key.GetValue("MachineGuid") as string ?? "";
            using (var identity = WindowsIdentity.GetCurrent())
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(machine + "|" + identity.User.Value)), 0, 8).Replace("-", "");
        }
    }
}

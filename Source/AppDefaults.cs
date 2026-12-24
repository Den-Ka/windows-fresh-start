using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace WindowsFreshStart
{
    sealed class AppDefaults
    {
        internal string Name;
        internal string Uri;
        internal Dictionary<string, string> Associations;

        internal bool IsCurrent()
        {
            foreach (var association in Associations)
            {
                if (!String.Equals(CurrentProgId(association.Key), association.Value, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        static string CurrentProgId(string type)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(type.StartsWith(".") ?
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + type :
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\" + type)) return ReadProgId(key);
        }

        // What opens a link or file type now. Current Windows 11 records a new choice in UserChoiceLatest\ProgId and may leave
        // the old one in UserChoice, so the newer record goes first. windows.ps1 (Default-ProgId) reads them in the same order.
        internal static string ReadProgId(RegistryKey association)
        {
            if (association == null) return null;
            foreach (string name in new[] { @"UserChoiceLatest\ProgId", "UserChoice" })
                using (var choice = association.OpenSubKey(name))
                {
                    var current = choice == null ? null : choice.GetValue("ProgId") as string;
                    if (!String.IsNullOrEmpty(current)) return current;
                }
            return null;
        }

        internal static AppDefaults Find(string id, string value)
        {
            string name;
            string[] types;
            switch (id)
            {
                case "I01":
                    name = (value ?? "").Replace("Mozilla ", "");
                    types = new[] { "http", "https" };
                    break;
                case "I04":
                    name = value;
                    types = new[] { ".7z", ".zip" };
                    break;
                case "I05":
                    name = "VLC";
                    types = new[] { ".mp4", ".mkv", ".mp3" };
                    break;
                case "I06":
                    name = "Notepad++";
                    types = new[] { ".txt" };
                    break;
                default: return null;
            }
            if (String.IsNullOrWhiteSpace(name)) return null;
            return FindRegistered(Registry.CurrentUser, name, "registeredAppUser", types)
                ?? FindRegistered(Registry.LocalMachine, name, "registeredAppMachine", types);
        }

        // True while links still open in Edge (or nothing was chosen yet).
        internal static bool EdgeIsDefault()
        {
            foreach (string type in new[] { "http", "https" })
            {
                string current = CurrentProgId(type);
                if (String.IsNullOrEmpty(current) || current.StartsWith("MSEdge", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // Edge as "Installed apps" lists it. removable: Settings has a working "Uninstall" button for it.
        internal static bool EdgeInstalled(out bool removable)
        {
            removable = true;
            foreach (string path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                    using (var list = hive.OpenSubKey(path))
                    {
                        if (list == null) continue;
                        foreach (string name in list.GetSubKeyNames())
                            using (var entry = list.OpenSubKey(name))
                            {
                                if (entry == null || entry.GetValue("DisplayName") as string != "Microsoft Edge") continue;
                                removable = !Equals(entry.GetValue("NoRemove"), 1);
                                return true;
                            }
                    }
            return false;
        }

        // Any installed browser other than Edge and Internet Explorer that can take over web links.
        internal static AppDefaults AnyBrowser()
        {
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                string query = hive == Registry.CurrentUser ? "registeredAppUser" : "registeredAppMachine";
                try
                {
                    using (var registered = hive.OpenSubKey(@"Software\RegisteredApplications"))
                    {
                        if (registered == null) continue;
                        foreach (string name in registered.GetValueNames())
                        {
                            if (name.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Internet Explorer", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            var found = ReadRegistration(hive, name, query, new[] { "http", "https" });
                            if (found == null || found.Associations.Count != 2) continue;
                            found.Name = name.Split('-')[0].Trim();
                            return found;
                        }
                    }
                }
                catch (System.Security.SecurityException) { }
                catch (UnauthorizedAccessException) { }
            }
            return null;
        }

        static AppDefaults FindRegistered(RegistryKey hive, string name, string query, string[] types)
        {
            try { return ReadRegistration(hive, name, query, types); }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        static AppDefaults ReadRegistration(RegistryKey hive, string name, string query, string[] types)
        {
            using (var registered = hive.OpenSubKey(@"Software\RegisteredApplications"))
            {
                if (registered == null) return null;
                foreach (string key in registered.GetValueNames().Where(k =>
                    k.Equals(name, StringComparison.OrdinalIgnoreCase) || k.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase) ||
                    k.StartsWith(name + "-", StringComparison.OrdinalIgnoreCase) || k.Equals(name + "Stable", StringComparison.OrdinalIgnoreCase)))
                {
                    string path = registered.GetValue(key) as string;
                    if (String.IsNullOrWhiteSpace(path)) continue;
                    var associations = new Dictionary<string, string>();
                    using (var urls = hive.OpenSubKey(path + @"\URLAssociations"))
                    using (var files = hive.OpenSubKey(path + @"\FileAssociations"))
                    {
                        foreach (string type in types)
                        {
                            var source = type.StartsWith(".") ? files : urls;
                            string handler = source == null ? null : source.GetValue(type) as string;
                            if (!String.IsNullOrWhiteSpace(handler)) associations.Add(type, handler);
                        }
                    }
                    if (associations.Count != 0) return new AppDefaults { Name = name, Associations = associations,
                        Uri = "ms-settings:defaultapps?" + query + "=" + System.Uri.EscapeDataString(key) };
                }
            }
            return null;
        }
    }
}

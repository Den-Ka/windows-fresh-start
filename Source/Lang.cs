using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowsFreshStart
{
    // Interface language: Russian when Windows is shown in Russian, English otherwise, unless the user picked one.
    static class L
    {
        internal static bool En { get; private set; }

        // Text in the current language: every Russian string in the code sits next to its English version.
        internal static string T(string ru, string en) { return En ? en : ru; }

        internal static string Code { get { return En ? "en" : "ru"; } }

        [DllImport("kernel32.dll")]
        static extern ushort GetUserDefaultUILanguage();

        static string ChoiceFile { get { return Path.Combine(AppFolders.Profile, "language.txt"); } }

        internal static void Load(string forced)
        {
            string code = forced;
            if (code == null)
            {
                try { if (File.Exists(ChoiceFile)) code = File.ReadAllText(ChoiceFile).Trim(); }
                catch (Exception) { }
            }
            if (code != "ru" && code != "en") code = (GetUserDefaultUILanguage() & 0x3FF) == 0x19 ? "ru" : "en"; // 0x19: Russian
            En = code == "en";
            Environment.SetEnvironmentVariable("FRESHSTART_LANG", Code);   // handlers answer in the same language
        }

        // The language picked in the sidebar is kept for the next runs.
        internal static void Pick(bool english, bool remember)
        {
            En = english;
            Environment.SetEnvironmentVariable("FRESHSTART_LANG", Code);
            if (!remember) return;
            try { Directory.CreateDirectory(AppFolders.Profile); File.WriteAllText(ChoiceFile, Code, new UTF8Encoding(false)); }
            catch (Exception) { }
        }
    }
}

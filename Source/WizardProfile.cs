using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace WindowsFreshStart
{
    public sealed class StepPreference
    {
        public bool Always { get; set; }
        public bool? Selected { get; set; }
        public string Value { get; set; }
        public Dictionary<string, string> Fields { get; set; }
        public bool? DisableRdp { get; set; }
    }

    sealed class WizardProfile
    {
        internal static readonly string[] PowerFields = { "screenOnAC", "sleepOnAC", "screenOnBattery", "sleepOnBattery" };
        static readonly int[] PowerDefaults = { 10, 30, 5, 15 };
        readonly Dictionary<string, StepPreference> preferences =
            new Dictionary<string, StepPreference>(StringComparer.OrdinalIgnoreCase);
        readonly JavaScriptSerializer json = new JavaScriptSerializer();

        internal StepPreference For(string id)
        {
            StepPreference entry;
            if (!preferences.TryGetValue(id, out entry))
            {
                entry = new StepPreference();
                preferences.Add(id, entry);
            }
            return entry;
        }

        internal static int[] PowerMinutes(string value)
        {
            var parts = (value ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var result = new int[4];
            for (int i = 0; i < result.Length; i++)
            {
                int number;
                result[i] = i < parts.Length && Int32.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out number) &&
                    number >= 0 && number <= 9999 ? number : PowerDefaults[i];
            }
            return result;
        }

        internal void Load(string path)
        {
            if (!File.Exists(path)) return;
            var data = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            if (data == null) throw new InvalidDataException("В профиле должны быть настройки пунктов.");
            var parsed = new WizardProfile();
            object version;
            if (data.TryGetValue("Version", out version))
            {
                if (!(version is int) || (int)version != 2) throw new InvalidDataException("Неизвестная версия профиля.");
                var defaults = Section(data, "Defaults");
                foreach (var item in defaults)
                {
                    var entry = parsed.For(item.Key);
                    if (item.Value is bool) entry.Selected = (bool)item.Value;
                    else if (item.Value is string) { entry.Selected = true; entry.Value = (string)item.Value; }
                    else
                    {
                        var fields = item.Value as Dictionary<string, object>;
                        if (fields == null) throw new InvalidDataException("Неверные настройки пункта " + item.Key);
                        if (item.Key == "S20")
                        {
                            var numbers = PowerFields.Select(key => fields.ContainsKey(key) ? fields[key] : null)
                                .Select(number => number is int ? (int)number : -1).ToArray();
                            if (numbers.Any(number => number < 0 || number > 9999))
                                throw new InvalidDataException("Неверное значение таймера питания.");
                            entry.Value = String.Join(" ", numbers);
                        }
                        else
                        {
                            entry.Value = fields.ContainsKey("Value") ? fields["Value"] as string : null;
                            entry.Fields = fields.ContainsKey("Fields") && fields["Fields"] != null ?
                                json.ConvertToType<Dictionary<string, string>>(fields["Fields"]) : null;
                            entry.DisableRdp = fields.ContainsKey("DisableRdp") ? fields["DisableRdp"] as bool? : null;
                        }
                        entry.Selected = true;
                    }
                }
                foreach (var item in Section(data, "Always"))
                {
                    if (!(item.Value is bool)) throw new InvalidDataException("Неверная отметка «Всегда» для " + item.Key);
                    parsed.For(item.Key).Always = (bool)item.Value;
                }
            }
            else throw new InvalidDataException("Профиль старого формата больше не поддерживается: удалите его, и мастер создаст новый.");
            preferences.Clear();
            foreach (var item in parsed.preferences) preferences.Add(item.Key, item.Value);
        }

        static Dictionary<string, object> Section(Dictionary<string, object> data, string name)
        {
            object value;
            var section = data.TryGetValue(name, out value) ? value as Dictionary<string, object> : null;
            if (section == null) throw new InvalidDataException("В профиле отсутствует раздел " + name);
            return section;
        }

        internal void Save(string path, IEnumerable<Step> steps)
        {
            var defaults = new SortedDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var always = new SortedDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var step in steps)
            {
                var entry = For(step.Id);
                bool forced = entry.Always && step.Id != "D12";
                if (forced) always.Add(step.Id, true);
                if (!forced && !(entry.Selected ?? step.Default) && step.Id != "D12") defaults.Add(step.Id, false);
                else if (step.Id == "S20")
                {
                    var minutes = PowerMinutes(entry.Value);
                    defaults.Add(step.Id, PowerFields.Select((key, index) => new { key, index }).ToDictionary(x => x.key, x => minutes[x.index]));
                }
                else if ((entry.Fields != null && entry.Fields.Count > 0) || entry.DisableRdp == true)
                {
                    var fields = new Dictionary<string, object>();
                    if (step.Id != "D12" && entry.Value != null) fields.Add("Value", entry.Value);
                    if (entry.Fields != null && entry.Fields.Count > 0) fields.Add("Fields", entry.Fields);
                    if (entry.DisableRdp == true) fields.Add("DisableRdp", true);
                    defaults.Add(step.Id, fields);
                }
                else defaults.Add(step.Id, (object)entry.Value ?? true);
            }

            string buffer = "{\r\n  \"Version\": 2,\r\n" + WriteSection("Defaults", defaults) + ",\r\n" +
                WriteSection("Always", always) + "\r\n}\r\n";
            Directory.CreateDirectory(Path.GetDirectoryName(path)); // the shared archive carries no profile
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, buffer, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        internal static bool SelfTest()
        {
            string path = Path.Combine(AppFolders.Of("Temp"), "profile-selftest-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path, "{\"Version\":2,\"Defaults\":{\"I01\":true,\"U03\":\"Скрыть полностью\"},\"Always\":{\"I01\":true}}");
                var profile = new WizardProfile();
                profile.Load(path);
                if (!profile.For("I01").Always || profile.For("U03").Value != "Скрыть полностью") return false;
                var browser = profile.For("I01");
                browser.Selected = false;
                browser.Value = "Brave";
                var unity = profile.For("I25");
                unity.Selected = false;
                unity.Always = true;
                unity.Value = @"D:\Разработка\Hub";
                unity.Fields = new Dictionary<string, string> { { "EditorPath", @"D:\Редактор" }, { "ProjectsPath", @"D:\Проекты" } };
                profile.For("S20").Value = "10 45 0 90";
                profile.For("S20").Selected = false;
                profile.For("S20").Always = true;
                profile.For("E14").Always = true;
                profile.For("E02").Selected = false;
                profile.Save(path, new[] { new Step { Id = "I01", Choices = new[] { "Brave" } },
                    new Step { Id = "I25" }, new Step { Id = "S20" }, new Step { Id = "E14" }, new Step { Id = "E02" } });
                var restored = new WizardProfile();
                restored.Load(path);
                var snapshot = restored.For("I25");
                return restored.For("I01").Always && restored.For("I01").Selected == true && restored.For("I01").Value == "Brave" &&
                    restored.For("E14").Always && restored.For("E14").Selected == true && restored.For("E02").Selected == false &&
                    restored.For("S20").Always && restored.For("S20").Value == "10 45 0 90" &&
                    snapshot.Always && snapshot.Selected == true && snapshot.Value == unity.Value &&
                    unity.Fields.All(x => snapshot.Fields[x.Key] == x.Value);
            }
            catch (Exception) { return false; }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        string WriteSection<T>(string name, IEnumerable<KeyValuePair<string, T>> values)
        {
            var lines = values.Select(entry => "    " + json.Serialize(entry.Key) + ": " + json.Serialize(entry.Value));
            return "  " + json.Serialize(name) + ": {\r\n" + String.Join(",\r\n", lines) + "\r\n  }";
        }
    }
}

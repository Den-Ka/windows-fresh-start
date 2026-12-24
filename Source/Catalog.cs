using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace WindowsFreshStart
{
    sealed class StepField
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public string Default { get; set; }
        public bool Browse { get; set; }   // folder picker button
    }

    sealed class Step
    {
        public Step() {}
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public int Stage { get; set; }
        public int Order { get; set; }
        public string Group { get; set; }
        public string Handler { get; set; }
        public bool Default { get; set; }
        public string Input { get; set; }
        public string Value { get; set; }
        public bool Browse { get; set; }
        public string[] Choices { get; set; }
        public bool Toggle { get; set; }                              // two Choices shown as an on/off switch: the first one is "on"
        public bool ManualDone { get; set; }                          // done by hand and not readable: the user can mark it as done
        public bool? Pin { get; set; }                                // programs: "Pin to Start" ticked from the start; false = no such tick (nothing in Start)
        public string Icon { get; set; }                              // logo in Assets\Apps, without extension
        public Dictionary<string, string> ChoiceIcons { get; set; }   // logo per dropdown option
        public List<StepField> Fields { get; set; }                   // extra text fields under the row; the value goes to the handler as a JSON object
        internal string File;
        internal string RuTitle, RuDescription, RuGroup, RuInput;           // the catalog's own (Russian) texts
        internal Dictionary<string, string> RuFieldLabels;
        internal bool Batched { get { return String.Equals(Handler, "windows.ps1", StringComparison.OrdinalIgnoreCase); } }
    }

    // Everything the wizard writes stays next to the EXE, in Profile: nothing goes to AppData, ProgramData or Temp.
    static class AppFolders
    {
        internal static readonly string Root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        internal static string Profile { get { return Path.Combine(Root, "Profile"); } }

        // A subfolder of Profile, created on demand: Logs, Temp.
        internal static string Of(string name)
        {
            string folder = Path.Combine(Profile, name);
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    sealed class Catalog
    {
        internal readonly List<Step> Steps = new List<Step>();
        internal readonly List<string> Errors = new List<string>();
        internal readonly WizardProfile Profile = new WizardProfile();
        internal readonly string Root = AppFolders.Root;
        internal const string BackgroundsFolder = "Lock Backgrounds";
        internal const int StartStage = 3, InstallStage = 4, RemoveStage = 5;   // page numbers with their own behaviour
        internal readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        internal string ProfileFile { get { return Path.Combine(AppFolders.Profile, "force-profile.json"); } }
        internal bool ProfileValid = true;

        internal Catalog()
        {
            var directory = Path.Combine(AppFolders.Root, "Steps");
            if (!Directory.Exists(directory))
                Errors.Add(L.T("Папка Steps рядом с EXE отсутствует.", "The Steps folder next to the EXE is missing."));
            else
            {
                try { Scan(directory); }
                catch (Exception error) { Errors.Add(error.Message); }
            }
            foreach (var step in Steps)
            {
                step.RuTitle = step.Title; step.RuDescription = step.Description; step.RuGroup = step.Group; step.RuInput = step.Input;
                if (step.Fields != null) step.RuFieldLabels = step.Fields.ToDictionary(f => f.Key ?? "", f => f.Label);
            }
            Localize();
            var duplicates = Steps.GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1).Select(g => g.Key).ToArray();
            foreach (string id in duplicates)
            {
                Errors.Add(L.T("Повторяющийся ID: ", "Duplicate ID: ") + id);
                Steps.RemoveAll(s => String.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
            }
            Steps.Sort((a, b) => {
                int order = a.Stage.CompareTo(b.Stage);
                if (order == 0) order = a.Order.CompareTo(b.Order);
                return order == 0 ? StringComparer.OrdinalIgnoreCase.Compare(a.Id, b.Id) : order;
            });

            try { Profile.Load(ProfileFile); }
            catch (Exception error)
            {
                ProfileValid = false;
                Errors.Add("force-profile.json: " + error.Message);
            }
        }

        void Scan(string directory)
        {
            foreach (var filename in Directory.GetFiles(directory, "*.steps.en.json"))
            {
                try { ReadTranslation(Json.Deserialize<Translation>(File.ReadAllText(filename))); }
                catch (Exception error) { Errors.Add(Path.GetFileName(filename) + ": " + error.Message); }
            }
            foreach (var filename in Directory.GetFiles(directory, "*.steps.json").OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if ((File.GetAttributes(filename) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException(L.T("Символьная ссылка на описание.", "Symbolic link instead of a description."));
                    var entries = Json.Deserialize<Step[]>(File.ReadAllText(filename));
                    if (entries == null) throw new InvalidDataException(L.T("Ожидается массив пунктов.", "A list of steps is expected."));
                    foreach (var step in entries)
                    {
                        try { Validate(step, directory); Steps.Add(step); }
                        catch (Exception error) { Errors.Add(Path.GetFileName(filename) + ": " + (step == null ? "" : step.Id + " · ") + error.Message); }
                    }
                }
                catch (Exception error) { Errors.Add(Path.GetFileName(filename) + ": " + error.Message); }
            }
            foreach (var child in Directory.GetDirectories(directory))
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) Scan(child);
        }

        static void Validate(Step step, string directory)
        {
            if (step == null || !Regex.IsMatch(step.Id ?? "", @"\A[A-Za-z0-9_-]{1,48}\z") ||
                step.Stage < 1 || step.Stage > Wizard.Stages.Length || String.IsNullOrWhiteSpace(step.Title))
                throw new InvalidDataException(L.T("Проверьте ID, этап и заголовок.", "Check the ID, page and title."));
            if (!Regex.IsMatch(step.Handler ?? "", @"\A[A-Za-z0-9_.-]+\.(ps1|bat|cmd)\z", RegexOptions.IgnoreCase))
                throw new InvalidDataException(L.T("Укажите имя локального .ps1, .bat или .cmd.", "Give the name of a local .ps1, .bat or .cmd file."));
            step.File = Path.Combine(directory, step.Handler);
            if (!File.Exists(step.File) || (File.GetAttributes(step.File) & FileAttributes.ReparsePoint) != 0 ||
                step.File.IndexOfAny(new[] { '%', '"', '\r', '\n' }) >= 0)
                throw new InvalidDataException(L.T("Файл обработчика отсутствует или путь не поддерживается.", "The handler file is missing or its path is not supported."));
        }

        // English texts of the catalog: Steps\<name>.steps.en.json next to <name>.steps.json.
        public sealed class StepTranslation
        {
            public string Title { get; set; }
            public string Description { get; set; }
            public string Input { get; set; }
            public Dictionary<string, string> Fields { get; set; }   // field key → label
        }

        public sealed class Translation
        {
            public Dictionary<string, StepTranslation> Steps { get; set; }
            public Dictionary<string, string> Groups { get; set; }    // Russian group → English
            public Dictionary<string, string> Choices { get; set; }   // Russian option → English label
        }

        readonly Dictionary<string, StepTranslation> stepTexts = new Dictionary<string, StepTranslation>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> groupTexts = new Dictionary<string, string>();
        readonly Dictionary<string, string> choiceTexts = new Dictionary<string, string>();

        void ReadTranslation(Translation data)
        {
            if (data == null) return;
            if (data.Steps != null) foreach (var entry in data.Steps) stepTexts[entry.Key] = entry.Value;
            if (data.Groups != null) foreach (var entry in data.Groups) groupTexts[entry.Key] = entry.Value;
            if (data.Choices != null) foreach (var entry in data.Choices) choiceTexts[entry.Key] = entry.Value;
        }

        // Puts every step's texts into the interface language; the options themselves stay as the handlers know them.
        internal void Localize()
        {
            foreach (var step in Steps)
            {
                StepTranslation text = null;
                if (L.En) stepTexts.TryGetValue(step.Id, out text);
                step.Title = text != null && !String.IsNullOrEmpty(text.Title) ? text.Title : step.RuTitle;
                step.Description = text != null && text.Description != null ? text.Description : step.RuDescription;
                step.Input = text != null && text.Input != null && step.RuInput != null ? text.Input : step.RuInput;
                string group;
                step.Group = L.En && step.RuGroup != null && groupTexts.TryGetValue(step.RuGroup, out group) ? group : step.RuGroup;
                if (step.Fields != null && step.RuFieldLabels != null)
                    foreach (var field in step.Fields)
                    {
                        string label;
                        field.Label = text != null && text.Fields != null && text.Fields.TryGetValue(field.Key ?? "", out label) ? label : step.RuFieldLabels[field.Key ?? ""];
                    }
            }
        }

        internal string ChoiceLabel(string choice)
        {
            string label;
            return L.En && choice != null && choiceTexts.TryGetValue(choice, out label) ? label : choice;
        }

        // Steps without English texts: reported by --validate so a new step is not left half-translated.
        internal IEnumerable<string> Untranslated()
        {
            foreach (var step in Steps)
            {
                StepTranslation text;
                if (!stepTexts.TryGetValue(step.Id, out text) || String.IsNullOrEmpty(text.Title) || text.Description == null) yield return step.Id + ": English title or description";
                if (step.RuGroup != null && !groupTexts.ContainsKey(step.RuGroup)) yield return step.Id + ": English group «" + step.RuGroup + "»";
                if (step.Choices != null && step.Stage != InstallStage) foreach (var choice in step.Choices) if (!choiceTexts.ContainsKey(choice)) yield return step.Id + ": English option «" + choice + "»";
            }
        }

        internal void Save()
        {
            Profile.Save(ProfileFile, Steps);
            ProfileValid = true;
        }
    }

}

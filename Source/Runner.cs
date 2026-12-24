using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace WindowsFreshStart
{
    sealed class Outcome
    {
        internal int Code;
        internal string Output;
        internal string Error;

        // Text the handler returned for the user: manual directions without the target line, or the reason it is blocked.
        internal string Message
        {
            get
            {
                if (Code == Runner.Manual)
                {
                    string[] lines = (Output ?? "").Split(new[] { '\n' }, 2);
                    return lines.Length > 1 ? lines[1].Trim() : "";
                }
                return !String.IsNullOrWhiteSpace(Error) ? Error.Trim() : (Output ?? "").Trim();
            }
        }

        internal string Target
        {
            get { return Code == Runner.Manual ? (Output ?? "").Split(new[] { '\n' }, 2)[0].Trim() : ""; }
        }
    }

    static class Runner
    {
        internal const int Ready = 0, Already = 10, NoTarget = 11, Manual = 12, Verified = 13, Blocked = 14, TooOld = 15, Restart = 20;

        internal static string Clean(string data)
        {
            if (String.IsNullOrWhiteSpace(data)) return "";
            var line = Regex.Replace(data.Trim(), @"(?im)^[^\r\n]*(token|password|secret|product.?key|пароль|токен)[^\r\n]*$", "[строка скрыта]");
            line = Regex.Replace(line, @"(?i)\b[A-Z0-9]{5}(?:-[A-Z0-9]{5}){4}\b", L.T("[ключ скрыт]", "[key hidden]"));
            return line.Length > 4000 ? line.Substring(0, 4000) + "…" : line;
        }

        static ProcessStartInfo Start(string file, string action, string root)
        {
            bool ps = Path.GetExtension(file).Equals(".ps1", StringComparison.OrdinalIgnoreCase);
            var info = new ProcessStartInfo();
            info.FileName = ps ? Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe") :
                Path.Combine(Environment.SystemDirectory, "cmd.exe");
            info.Arguments = ps ? "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + file + "\"" :
                "/D /V:OFF /S /C \"\"" + file + "\"\"";
            info.WorkingDirectory = Path.GetDirectoryName(file);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            if (ps) { info.StandardOutputEncoding = Encoding.UTF8; info.StandardErrorEncoding = Encoding.UTF8; }
            info.EnvironmentVariables["FRESHSTART_ACTION"] = action;
            info.EnvironmentVariables["FRESHSTART_ROOT"] = root;
            info.EnvironmentVariables.Remove("FRESHSTART_BATCH");
            return info;
        }

        static Outcome Execute(ProcessStartInfo info, int minutes)
        {
            using (var process = Process.Start(info))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(minutes * 60000))
                {
                    try
                    {
                        using (var cancel = Process.Start(new ProcessStartInfo(
                            Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/PID " + process.Id + " /T /F")
                            { UseShellExecute = false, CreateNoWindow = true }))
                            cancel.WaitForExit(5000);
                    }
                    catch (Exception) { }
                    return new Outcome { Code = -2, Error = L.T("Действие не завершилось за ", "The action did not finish within ") + minutes + L.T(" мин и было остановлено.", " min and was stopped.") };
                }
                if (!Task.WaitAll(new Task[] { output, error }, 5000))
                    return new Outcome { Code = -3, Error = L.T("Дочерний процесс не закрыл вывод. Проверьте, не осталось ли запущенное действие.", "A child process did not close its output. Check that no action is still running.") };
                return new Outcome { Code = process.ExitCode, Output = output.Result.Trim(), Error = Clean(error.Result) };
            }
        }

        internal static Task<Outcome> Run(Step step, string action, string value, string root)
        {
            return Task.Factory.StartNew(() => {
                try
                {
                    var info = Start(step.File, action, root);
                    info.EnvironmentVariables["FRESHSTART_STEP"] = step.Id;
                    info.EnvironmentVariables["FRESHSTART_VALUE"] = value ?? "";
                    bool slow = action == "apply" && (step.Stage == Catalog.InstallStage || step.Id == "D16" || step.Id.StartsWith("F", StringComparison.Ordinal));
                    return Execute(info, slow ? 30 : 6);
                }
                catch (Exception error) { return new Outcome { Code = -1, Error = Clean(error.Message) }; }
            }, TaskCreationOptions.LongRunning);
        }

        // Checks many steps of one handler in a single PowerShell process: far faster than one process per step.
        internal static Task<Dictionary<string, Outcome>> Check(string file, IDictionary<string, string> requests, string root, string action = "check")
        {
            return Task.Factory.StartNew(() => {
                var results = new Dictionary<string, Outcome>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    var json = new JavaScriptSerializer();
                    var info = Start(file, action, root);
                    info.EnvironmentVariables["FRESHSTART_BATCH"] = json.Serialize(requests);
                    var outcome = Execute(info, 6);
                    string line = (outcome.Output ?? "").Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.StartsWith("["));
                    if (line == null)
                    {
                        foreach (var id in requests.Keys)
                            results[id] = new Outcome { Code = -1, Error = String.IsNullOrEmpty(outcome.Error) ? L.T("Проверка не вернула результат.", "The check returned no result.") : outcome.Error };
                        return results;
                    }
                    foreach (var entry in json.Deserialize<List<Dictionary<string, object>>>(line))
                    {
                        string id = entry["Id"] as string;
                        if (id == null) continue;
                        results[id] = new Outcome {
                            Code = Convert.ToInt32(entry["Code"]),
                            Output = entry.ContainsKey("Output") ? entry["Output"] as string : null,
                            Error = entry.ContainsKey("Error") ? Clean(entry["Error"] as string) : null
                        };
                    }
                }
                catch (Exception error)
                {
                    foreach (var id in requests.Keys)
                        if (!results.ContainsKey(id)) results[id] = new Outcome { Code = -1, Error = Clean(error.Message) };
                }
                return results;
            }, TaskCreationOptions.LongRunning);
        }
    }
}

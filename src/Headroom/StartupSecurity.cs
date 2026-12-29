using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Headroom
{
    internal sealed class SecurityProduct
    {
        public string Name = "";
        public bool RealTimeOn = false;
        public bool DefinitionsUpToDate = true;
        public bool IsWindows = false;
        public int ProductState = 0;
        public long TimestampMs = 0;
    }

    internal sealed class DefenderStatus
    {
        public bool Available = false;
        public bool AntivirusEnabled = false;
        public bool RealTimeProtectionEnabled = false;
        public bool TamperProtected = false;
        public bool TamperKnown = false;
        public int SignatureAgeDays = -1;
        public long SignatureLastUpdatedMs = 0;
        public string SignatureVersion = "";
        public string RunningMode = "";
        public string Error = "";
    }

    internal sealed class TaskActionInfo
    {
        public string ExePath = "";
        public string Arguments = "";
        public string Command = "";
    }

    internal sealed class StartupEntry
    {
        public string Id = "";
        public string Name = "";
        public string Kind = "startup";
        public string SourceLabel = "Startup";
        public string SourceDetail = "";
        public string Location = "";
        public string Command = "";
        public List<TaskActionInfo> Actions = new List<TaskActionInfo>();
        public string ExePath = "";
        public string ExeName = "";
        public string Trigger = "";
        public string StateLabel = "Enabled";
        public string TrustLabel = "Not checked";
        public string SignatureState = "unknown";
        public string Signer = "";
        public string Publisher = "";
        public bool Enabled = true;
        public bool IsMicrosoft = false;
        public bool Hidden = false;
        public bool HighestPrivileges = false;
        public bool FileMissing = false;
        public bool IsSuspicious = false;
        public int RiskScore = 0;
        public string Reason = "";
        public List<string> Reasons = new List<string>();
        public List<string> Signals = new List<string>();
        public string Description = "";
        public string Author = "";
    }

    internal sealed class SecurityAudit
    {
        public DateTime GeneratedUtc = DateTime.UtcNow;
        public DefenderStatus Defender = new DefenderStatus();
        public List<SecurityProduct> Products = new List<SecurityProduct>();
        public List<StartupEntry> Entries = new List<StartupEntry>();
        public bool TasksAvailable = false;
        public string TasksError = "";
        public int StartupCount = 0;
        public int TaskCount = 0;
        public int FlaggedCount = 0;
        public int DisabledCount = 0;
    }

    /// <summary>
    /// Read-only audit of Windows persistence points and antivirus health.
    /// Results are cached so the two-second snapshot poll stays light.
    /// </summary>
    internal sealed class StartupSecurityEngine
    {
        private readonly ConfigStore _store;
        private readonly object _gate = new object();
        private readonly Dictionary<string, SignatureInfo> _signatures = new Dictionary<string, SignatureInfo>(StringComparer.OrdinalIgnoreCase);
        private SecurityAudit _cached;
        private DateTime _entriesUtc = DateTime.MinValue;
        private DateTime _healthUtc = DateTime.MinValue;
        private DateTime _lastErrorLog = DateTime.MinValue;

        private static readonly Regex ScriptPathRegex = new Regex(
            @"(?i)(?:[A-Za-z]:[\\/]|\\\\)[^\s""';|&,]+?\.(?:ps1|psm1|psd1|vbs|vbe|js|jse|wsf|wsh|cmd|bat|hta|py)(?=$|[\s""';|&,)])",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        private static readonly Regex QuotedScriptPathRegex = new Regex(
            @"(?i)[""']((?:[A-Za-z]:[\\/]|\\\\)[^""'\r\n]+?\.(?:ps1|psm1|psd1|vbs|vbe|js|jse|wsf|wsh|cmd|bat|hta|py))[""']",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public StartupSecurityEngine(ConfigStore store)
        {
            _store = store;
        }

        public SecurityAudit Get(bool force)
        {
            lock (_gate)
            {
                DateTime now = DateTime.UtcNow;
                bool changed = false;
                if (_cached == null)
                {
                    _cached = new SecurityAudit();
                    force = true;
                }
                // Scheduled tasks are slow to enumerate, so they refresh less often than Defender health.
                if (force || (now - _entriesUtc).TotalSeconds >= 60)
                {
                    RefreshEntries(_cached);
                    _entriesUtc = now;
                    changed = true;
                }
                if (force || (now - _healthUtc).TotalSeconds >= 15)
                {
                    RefreshHealth(_cached);
                    _healthUtc = now;
                    changed = true;
                }
                if (changed) _cached.GeneratedUtc = now;
                return _cached;
            }
        }

        private void LogError(string message)
        {
            if ((DateTime.UtcNow - _lastErrorLog).TotalSeconds < 120) return;
            _lastErrorLog = DateTime.UtcNow;
            try { _store.Log(message); } catch { }
        }

        // ------------------------------------------------------------------ Build

        private void RefreshEntries(SecurityAudit audit)
        {
            audit.Entries = new List<StartupEntry>();
            try { CollectRunKeys(audit.Entries); } catch (Exception ex) { LogError("Startup registry audit failed: " + ex.Message); }
            try { CollectStartupFolders(audit.Entries); } catch (Exception ex) { LogError("Startup folder audit failed: " + ex.Message); }

            bool tasksOk; string tasksError;
            List<StartupEntry> tasks = CollectTasks(out tasksOk, out tasksError);
            audit.TasksAvailable = tasksOk;
            audit.TasksError = tasksError ?? "";
            audit.Entries.AddRange(tasks);

            foreach (StartupEntry e in audit.Entries) Assess(e);

            audit.Entries.Sort(delegate(StartupEntry a, StartupEntry b)
            {
                int c = b.IsSuspicious.CompareTo(a.IsSuspicious);
                if (c != 0) return c;
                c = b.Enabled.CompareTo(a.Enabled);
                if (c != 0) return c;
                c = a.IsMicrosoft.CompareTo(b.IsMicrosoft);
                if (c != 0) return c;
                c = KindRank(a.Kind).CompareTo(KindRank(b.Kind));
                if (c != 0) return c;
                c = b.RiskScore.CompareTo(a.RiskScore);
                if (c != 0) return c;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            audit.StartupCount = 0; audit.TaskCount = 0; audit.FlaggedCount = 0; audit.DisabledCount = 0;
            foreach (StartupEntry e in audit.Entries)
            {
                if (e.Kind == "task") audit.TaskCount++; else audit.StartupCount++;
                if (e.IsSuspicious) audit.FlaggedCount++;
                if (!e.Enabled) audit.DisabledCount++;
            }
        }

        private void RefreshHealth(SecurityAudit audit)
        {
            audit.Products = new List<SecurityProduct>();
            audit.Defender = new DefenderStatus();
            try { ReadSecurityCenter(audit.Products); } catch (Exception ex) { LogError("Security Center audit failed: " + ex.Message); }
            try { ReadDefender(audit.Defender); } catch (Exception ex) { LogError("Windows Defender audit failed: " + ex.Message); }

            // Defender's own status is newer than Security Center's cached product state.
            if (audit.Defender.Available)
            {
                foreach (SecurityProduct p in audit.Products)
                {
                    if (!p.IsWindows) continue;
                    p.RealTimeOn = audit.Defender.RealTimeProtectionEnabled;
                    if (audit.Defender.SignatureAgeDays >= 0) p.DefinitionsUpToDate = audit.Defender.SignatureAgeDays <= 3;
                }
            }

            if (audit.Defender.Available && audit.Defender.AntivirusEnabled)
            {
                bool hasWindowsProduct = false;
                foreach (SecurityProduct p in audit.Products) { if (p.IsWindows) { hasWindowsProduct = true; break; } }
                if (!hasWindowsProduct)
                {
                    // Security Center can keep a stale third-party entry; Defender is still the real scanner.
                    SecurityProduct added = new SecurityProduct();
                    added.Name = "Windows Defender";
                    added.RealTimeOn = audit.Defender.RealTimeProtectionEnabled;
                    added.DefinitionsUpToDate = audit.Defender.SignatureAgeDays < 0 || audit.Defender.SignatureAgeDays <= 3;
                    added.IsWindows = true;
                    audit.Products.Add(added);
                }
            }
        }

        private static int KindRank(string kind)
        {
            return kind == "startup" ? 0 : 1;
        }

        // ------------------------------------------------------------------ Run keys and Startup folders

        private void CollectRunKeys(List<StartupEntry> entries)
        {
            CollectRunKey(entries, Registry.CurrentUser, "HKCU", "Current user", @"Software\Microsoft\Windows\CurrentVersion\Run", "", false, false);
            CollectRunKey(entries, Registry.CurrentUser, "HKCU", "Current user", @"Software\Microsoft\Windows\CurrentVersion\RunOnce", "", false, true);
            CollectRunKey(entries, Registry.LocalMachine, "HKLM", "All users", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", false, false);
            CollectRunKey(entries, Registry.LocalMachine, "HKLM", "All users", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", false, true);
            CollectRunKey(entries, Registry.LocalMachine, "HKLM", "All users (32-bit)", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32", true, false);
            CollectRunKey(entries, Registry.LocalMachine, "HKLM", "All users (32-bit)", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32", true, true);
        }

        private void CollectRunKey(List<StartupEntry> entries, RegistryKey root, string hive, string detail, string subKey, string approvedKey, bool wow32, bool runOnce)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(subKey, false))
                {
                    if (k == null) return;
                    string[] names;
                    try { names = k.GetValueNames(); } catch { return; }
                    foreach (string valueName in names)
                    {
                        if (string.IsNullOrWhiteSpace(valueName)) continue;
                        string cmd = "";
                        try { cmd = Convert.ToString(k.GetValue(valueName, "", RegistryValueOptions.DoNotExpandEnvironmentNames) ?? "").Trim(); } catch { }
                        if (string.IsNullOrWhiteSpace(cmd)) continue;
                        bool disabled = false;
                        if (root == Registry.CurrentUser)
                        {
                            disabled = IsApprovedDisabled(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", valueName) ||
                                       IsApprovedDisabled(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32", valueName);
                        }
                        else if (!string.IsNullOrEmpty(approvedKey))
                        {
                            disabled = IsApprovedDisabled(root, approvedKey, valueName);
                        }

                        StartupEntry e = new StartupEntry();
                        e.Id = "run:" + hive.ToLowerInvariant() + ":" + (wow32 ? "32:" : "") + valueName.ToLowerInvariant();
                        e.Name = valueName;
                        e.Kind = "startup";
                        e.SourceLabel = "Registry";
                        e.SourceDetail = detail;
                        e.Location = hive + "\\" + subKey;
                        e.Command = cmd;
                        string exe, args;
                        SplitCommand(cmd, out exe, out args);
                        e.ExePath = exe;
                        e.Trigger = runOnce ? "Once at next sign-in" : "At sign-in";
                        e.Enabled = !disabled;
                        e.StateLabel = disabled ? "Disabled" : (runOnce ? "Pending" : "Enabled");
                        entries.Add(e);
                    }
                }
            }
            catch (Exception ex) { LogError("Could not read startup key " + subKey + ": " + ex.Message); }
        }

        private static bool IsApprovedDisabled(RegistryKey root, string approvedSubKey, string valueName)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(approvedSubKey, false))
                {
                    if (k == null) return false;
                    byte[] b = k.GetValue(valueName) as byte[];
                    if (b == null || b.Length == 0) return false;
                    return (b[0] & 1) == 1; // 02/06 = enabled, 03/07 = disabled
                }
            }
            catch { return false; }
        }

        private void CollectStartupFolders(List<StartupEntry> entries)
        {
            string user = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
            CollectStartupFolder(entries, user, true, "Current user folder");
            CollectStartupFolder(entries, common, false, "All users folder");
        }

        private void CollectStartupFolder(List<StartupEntry> entries, string folder, bool userFolder, string detail)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            string[] files;
            try { files = Directory.GetFiles(folder); } catch { return; }
            foreach (string file in files)
            {
                string ext = (Path.GetExtension(file) ?? "").ToLowerInvariant();
                if (ext != ".lnk" && ext != ".url" && ext != ".exe" && ext != ".bat" && ext != ".cmd" && ext != ".vbs" && ext != ".js" && ext != ".wsf" && ext != ".ps1") continue;
                string fileName = Path.GetFileName(file);
                string name = Path.GetFileNameWithoutExtension(file);
                bool disabled = false;
                if (userFolder)
                    disabled = IsApprovedDisabled(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", fileName);
                else
                    disabled = IsApprovedDisabled(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", fileName) ||
                               IsApprovedDisabled(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", fileName);

                StartupEntry e = new StartupEntry();
                e.Id = "folder:" + (userFolder ? "user:" : "common:") + fileName.ToLowerInvariant();
                e.Name = name;
                e.Kind = "startup";
                e.SourceLabel = "Startup folder";
                e.SourceDetail = detail;
                e.Location = file;
                e.Trigger = "At sign-in";
                e.Enabled = !disabled;
                e.StateLabel = disabled ? "Disabled" : "Enabled";
                if (ext == ".lnk")
                {
                    string target, args, desc;
                    ResolveShortcut(file, out target, out args, out desc);
                    e.Command = string.IsNullOrEmpty(target) ? file : QuoteIfNeeded(target) + (string.IsNullOrEmpty(args) ? "" : " " + args);
                    e.ExePath = ResolveSystemExe(target ?? "");
                    e.Description = desc ?? "";
                    if (string.IsNullOrEmpty(target)) e.FileMissing = true;
                }
                else if (ext == ".url")
                {
                    string url = ReadUrlShortcut(file);
                    e.Command = string.IsNullOrEmpty(url) ? file : url;
                    e.ExePath = "";
                }
                else
                {
                    e.Command = QuoteIfNeeded(file);
                    e.ExePath = file;
                }
                entries.Add(e);
            }
        }

        private static string QuoteIfNeeded(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            return path.IndexOf(' ') >= 0 ? "\"" + path + "\"" : path;
        }

        private static string ReadUrlShortcut(string file)
        {
            try
            {
                foreach (string line in File.ReadAllLines(file))
                {
                    string s = line.Trim();
                    if (s.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) return s.Substring(4).Trim();
                }
            }
            catch { }
            return "";
        }

        private static void ResolveShortcut(string lnkPath, out string target, out string args, out string description)
        {
            target = ""; args = ""; description = "";
            object shell = null; object link = null;
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return;
                shell = Activator.CreateInstance(t);
                link = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                if (link == null) return;
                target = ExpandEnv(Convert.ToString(t.InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null) ?? ""));
                args = Convert.ToString(t.InvokeMember("Arguments", BindingFlags.GetProperty, null, link, null) ?? "");
                description = Convert.ToString(t.InvokeMember("Description", BindingFlags.GetProperty, null, link, null) ?? "");
            }
            catch { }
            finally
            {
                ReleaseCom(link);
                ReleaseCom(shell);
            }
        }

        // ------------------------------------------------------------------ Command parsing

        private static string ExpandEnv(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return Environment.ExpandEnvironmentVariables(s.Trim()); } catch { return s.Trim(); }
        }

        private static void SplitCommand(string command, out string exe, out string args)
        {
            exe = ""; args = "";
            if (string.IsNullOrWhiteSpace(command)) return;
            string s = ExpandEnv(command);
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1)
                {
                    exe = s.Substring(1, end - 1);
                    args = s.Substring(end + 1).Trim();
                    exe = ResolveSystemExe(NormalizePath(exe));
                    return;
                }
            }
            Match m = Regex.Match(s, @"^(.+?\.(?:exe|com|bat|cmd|vbs|js|wsf|ps1|hta))(?=\s|$|"")", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                exe = ResolveSystemExe(NormalizePath(m.Groups[1].Value.Trim().Trim('"')));
                args = s.Substring(m.Groups[1].Index + m.Groups[1].Length).Trim();
                return;
            }
            int sp = s.IndexOf(' ');
            exe = ResolveSystemExe(NormalizePath((sp > 0 ? s.Substring(0, sp) : s).Trim().Trim('"')));
            args = sp > 0 ? s.Substring(sp + 1).Trim() : "";
        }

        private static string ResolveSystemExe(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return exe;
            try
            {
                if (Path.IsPathRooted(exe) || exe.IndexOf('\\') >= 0 || exe.IndexOf('/') >= 0) return exe;
                string ext = (Path.GetExtension(exe) ?? "").ToLowerInvariant();
                if (ext != ".exe" && ext != ".com" && ext != ".cmd" && ext != ".bat") return exe;
                // Commands such as "powershell.exe -File ..." rely on the Windows search path.
                string win = Rules.WindowsDir();
                string[] dirs = new string[]
                {
                    Path.Combine(win, "System32"),
                    Path.Combine(win, @"System32\WindowsPowerShell\v1.0"),
                    Path.Combine(win, "SysWOW64"),
                    Path.Combine(win, @"SysWOW64\WindowsPowerShell\v1.0"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"PowerShell\7")
                };
                foreach (string dir in dirs)
                {
                    string candidate = Path.Combine(dir, exe);
                    if (File.Exists(candidate)) return Path.GetFullPath(candidate);
                }
            }
            catch { }
            return exe;
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string p = path.Trim().Trim('"');
            try
            {
                if (Path.IsPathRooted(p)) return Path.GetFullPath(p);
            }
            catch { }
            return p;
        }

        // ------------------------------------------------------------------ Scheduled tasks (Task Scheduler COM)

        private List<StartupEntry> CollectTasks(out bool available, out string error)
        {
            available = false; error = "";
            List<StartupEntry> entries = new List<StartupEntry>();
            object service = null; object root = null;
            try
            {
                Type t = Type.GetTypeFromProgID("Schedule.Service");
                if (t == null) { error = "Task Scheduler is not available."; return entries; }
                service = Activator.CreateInstance(t);
                CallMethod(service, "Connect");
                root = CallMethod(service, "GetFolder", "\\");
                if (root == null) { error = "Task Scheduler did not return the root folder."; return entries; }
                CollectTaskFolder(root, "\\", entries, 0);
                available = true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                LogError("Scheduled task audit failed: " + ex.Message);
            }
            finally
            {
                ReleaseCom(root);
                ReleaseCom(service);
            }
            return entries;
        }

        private void CollectTaskFolder(object folder, string folderPath, List<StartupEntry> entries, int depth)
        {
            if (folder == null || depth > 12 || entries.Count > 5000) return;
            object tasks = null;
            try
            {
                tasks = CallMethod(folder, "GetTasks", 1); // TASK_ENUM_HIDDEN
                if (tasks != null)
                {
                    int count = ToInt(GetProperty(tasks, "Count"), 0);
                    for (int i = 1; i <= count; i++)
                    {
                        object task = null;
                        try
                        {
                            task = GetItem(tasks, i);
                            StartupEntry e = ReadTask(task, folderPath);
                            if (e != null) entries.Add(e);
                        }
                        catch (Exception ex) { LogError("Could not read a scheduled task: " + ex.Message); }
                        finally { ReleaseCom(task); }
                    }
                }
            }
            catch (Exception ex) { LogError("Could not list scheduled tasks in " + folderPath + ": " + ex.Message); }
            finally { ReleaseCom(tasks); }

            object subfolders = null;
            try
            {
                subfolders = CallMethod(folder, "GetFolders", 0);
                if (subfolders != null)
                {
                    int count = ToInt(GetProperty(subfolders, "Count"), 0);
                    for (int i = 1; i <= count; i++)
                    {
                        object sub = null;
                        try
                        {
                            sub = GetItem(subfolders, i);
                            string subPath = Convert.ToString(GetProperty(sub, "Path") ?? (folderPath + "\\"));
                            CollectTaskFolder(sub, subPath, entries, depth + 1);
                        }
                        finally { ReleaseCom(sub); }
                    }
                }
            }
            catch (Exception ex) { LogError("Could not list scheduled task folders under " + folderPath + ": " + ex.Message); }
            finally { ReleaseCom(subfolders); }
        }

        private StartupEntry ReadTask(object task, string folderPath)
        {
            if (task == null) return null;
            string fullPath = Convert.ToString(GetProperty(task, "Path") ?? "");
            string name = Convert.ToString(GetProperty(task, "Name") ?? "");
            if (string.IsNullOrEmpty(fullPath) && !string.IsNullOrEmpty(name)) fullPath = folderPath.TrimEnd('\\') + "\\" + name;
            if (string.IsNullOrEmpty(name)) name = fullPath.TrimStart('\\');
            if (string.IsNullOrEmpty(fullPath)) fullPath = name;
            if (string.IsNullOrEmpty(name)) return null;

            int state = ToInt(GetProperty(task, "State"), 3);
            bool enabled = state != 1;
            StartupEntry e = new StartupEntry();
            e.Id = "task:" + fullPath.ToLowerInvariant();
            e.Name = name;
            e.Kind = "task";
            e.SourceLabel = "Scheduled task";
            e.Location = fullPath;
            e.Enabled = enabled;
            e.StateLabel = state == 1 ? "Disabled" : state == 4 ? "Running" : state == 2 ? "Queued" : "Ready";
            e.IsMicrosoft = fullPath.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase) || fullPath.Equals("\\Microsoft", StringComparison.OrdinalIgnoreCase);
            int cut = fullPath.LastIndexOf('\\');
            e.SourceDetail = cut > 0 ? fullPath.Substring(0, cut + 1) : "\\";
            e.Trigger = "";

            object def = null;
            try
            {
                def = GetProperty(task, "Definition");
                if (def == null) return e;

                object reg = null;
                try
                {
                    reg = GetProperty(def, "RegistrationInfo");
                    if (reg != null)
                    {
                        e.Author = Convert.ToString(GetProperty(reg, "Author") ?? "");
                        e.Description = Convert.ToString(GetProperty(reg, "Description") ?? "");
                    }
                }
                catch { }
                finally { ReleaseCom(reg); }

                object settings = null;
                try
                {
                    settings = GetProperty(def, "Settings");
                    if (settings != null) e.Hidden = ToBool(GetProperty(settings, "Hidden"), false);
                }
                catch { }
                finally { ReleaseCom(settings); }

                object principal = null;
                try
                {
                    principal = GetProperty(def, "Principal");
                    if (principal != null) e.HighestPrivileges = ToInt(GetProperty(principal, "RunLevel"), 0) == 1;
                }
                catch { }
                finally { ReleaseCom(principal); }

                e.Trigger = ReadTriggers(def);
                if (enabled && state != 4 && state != 2 && (e.Trigger == "No active trigger" || e.Trigger == "No trigger"))
                    e.StateLabel = "Triggers off";
                string command;
                List<TaskActionInfo> actions = ReadActions(def, out command);
                e.Actions = actions;
                if (actions.Count > 0) e.ExePath = actions[0].ExePath;
                e.Command = command;
                e.SignatureState = string.IsNullOrEmpty(e.ExePath) ? "none" : "unknown";
            }
            catch (Exception ex)
            {
                LogError("Task details unavailable for " + fullPath + ": " + ex.Message);
            }
            finally { ReleaseCom(def); }
            return e;
        }

        private static string ReadTriggers(object def)
        {
            List<string> labels = new List<string>();
            object triggers = null;
            try
            {
                triggers = GetProperty(def, "Triggers");
                if (triggers == null) return "No trigger";
                int count = ToInt(GetProperty(triggers, "Count"), 0);
                for (int i = 1; i <= count; i++)
                {
                    object tr = null;
                    try
                    {
                        tr = GetItem(triggers, i);
                        if (tr == null) continue;
                        bool on = ToBool(GetProperty(tr, "Enabled"), true);
                        if (!on) continue;
                        int type = ToInt(GetProperty(tr, "Type"), -1);
                        string boundary = Convert.ToString(GetProperty(tr, "StartBoundary") ?? "");
                        string label = TriggerLabel(type, boundary);
                        if (!string.IsNullOrEmpty(label) && !labels.Contains(label)) labels.Add(label);
                    }
                    catch { }
                    finally { ReleaseCom(tr); }
                }
            }
            catch { }
            finally { ReleaseCom(triggers); }
            if (labels.Count == 0) return "No active trigger";
            if (labels.Count <= 2) return string.Join(", ", labels.ToArray());
            return labels[0] + ", " + labels[1] + " +" + (labels.Count - 2);
        }

        private static string TriggerLabel(int type, string boundary)
        {
            string time = "";
            DateTime dt;
            if (!string.IsNullOrEmpty(boundary) && DateTime.TryParse(boundary, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                time = dt.ToString("HH:mm", CultureInfo.InvariantCulture);
            switch (type)
            {
                case 0: return "On event";
                case 1:
                    if (!string.IsNullOrEmpty(boundary) && DateTime.TryParse(boundary, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                        return "Once on " + dt.ToString("MMM d, HH:mm", CultureInfo.InvariantCulture);
                    return "Once";
                case 2: return string.IsNullOrEmpty(time) ? "Daily" : "Daily at " + time;
                case 3: return string.IsNullOrEmpty(time) ? "Weekly" : "Weekly at " + time;
                case 4:
                case 5: return string.IsNullOrEmpty(time) ? "Monthly" : "Monthly at " + time;
                case 6: return "When idle";
                case 7: return "When registered";
                case 8: return "At startup";
                case 9: return "At logon";
                case 10: return "On session change";
                case 11: return "Custom trigger";
                default: return "Scheduled trigger";
            }
        }

        private static List<TaskActionInfo> ReadActions(object def, out string command)
        {
            List<TaskActionInfo> actions = new List<TaskActionInfo>();
            List<string> parts = new List<string>();
            command = "";
            object actionsObj = null;
            try
            {
                actionsObj = GetProperty(def, "Actions");
                if (actionsObj == null) return actions;
                int count = ToInt(GetProperty(actionsObj, "Count"), 0);
                for (int i = 1; i <= count; i++)
                {
                    object a = null;
                    try
                    {
                        a = GetItem(actionsObj, i);
                        if (a == null) continue;
                        int type = ToInt(GetProperty(a, "Type"), -1);
                        if (type == 0)
                        {
                            string path = ExpandEnv(Convert.ToString(GetProperty(a, "Path") ?? ""));
                            string aargs = ExpandEnv(Convert.ToString(GetProperty(a, "Arguments") ?? ""));
                            if (string.IsNullOrEmpty(path)) continue;
                            string full = ResolveSystemExe(NormalizePath(path));
                            TaskActionInfo info = new TaskActionInfo();
                            info.ExePath = full;
                            info.Arguments = aargs;
                            info.Command = QuoteIfNeeded(full) + (string.IsNullOrEmpty(aargs) ? "" : " " + aargs);
                            actions.Add(info);
                            parts.Add(info.Command);
                        }
                        else if (type == 5)
                        {
                            string cls = Convert.ToString(GetProperty(a, "ClassId") ?? "");
                            parts.Add("COM handler" + (string.IsNullOrEmpty(cls) ? "" : " " + cls));
                        }
                        else if (type == 6) parts.Add("Email action");
                        else if (type == 7) parts.Add("Message action");
                    }
                    catch { }
                    finally { ReleaseCom(a); }
                }
            }
            catch { }
            finally { ReleaseCom(actionsObj); }
            command = string.Join("  ·  ", parts.ToArray());
            return actions;
        }

        // ------------------------------------------------------------------ Signature and risk assessment

        private SignatureInfo SignatureFor(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            long ticks = 0;
            try { ticks = File.GetLastWriteTimeUtc(path).Ticks; } catch { }
            string key = path.ToLowerInvariant() + "|" + ticks;
            SignatureInfo cached;
            if (_signatures.TryGetValue(key, out cached)) return cached;
            SignatureInfo sig = SignatureInspector.Quick(path);
            try { SignatureInspector.EnsureDeep(sig, path); } catch { }
            if (_signatures.Count > 900) _signatures.Clear();
            _signatures[key] = sig;
            return sig;
        }

        private static bool IsInSystemLocation(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                string win = Rules.WindowsDir();
                if (Rules.IsUnderDirectory(path, Path.Combine(win, "System32"))) return true;
                if (Rules.IsUnderDirectory(path, Path.Combine(win, "SysWOW64"))) return true;
                if (Rules.IsUnderDirectory(path, Path.Combine(win, "SystemApps"))) return true;
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(dir) && dir.TrimEnd('\\').Equals(win.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return false;
        }

        private void Assess(StartupEntry e)
        {
            string exe = e.ExePath ?? "";
            e.ExeName = "";
            try { if (!string.IsNullOrEmpty(exe)) e.ExeName = Path.GetFileName(exe); } catch { }
            bool exists = !string.IsNullOrEmpty(exe) && File.Exists(exe);
            if (!string.IsNullOrEmpty(exe) && !exists) e.FileMissing = true;

            SignatureInfo sig = exists ? SignatureFor(exe) : null;
            e.Signer = sig != null ? (sig.Signer ?? "") : "";
            e.Publisher = sig != null && !string.IsNullOrEmpty(sig.Company) ? sig.Company : e.Signer;

            if (e.FileMissing)
            {
                e.SignatureState = "missing"; e.TrustLabel = "File missing";
            }
            else if (sig != null && sig.Checked)
            {
                bool systemLoc = IsInSystemLocation(exe);
                if (sig.TrustVerified) { e.SignatureState = "valid"; e.TrustLabel = "Verified"; }
                else if (systemLoc) { e.SignatureState = "system"; e.TrustLabel = "Windows"; }
                else if (sig.Invalid) { e.SignatureState = "invalid"; e.TrustLabel = "Invalid signature"; }
                else if (sig.HasCertificate) { e.SignatureState = "signed"; e.TrustLabel = "Signed"; }
                else { e.SignatureState = "unsigned"; e.TrustLabel = "Unsigned"; }
            }
            else
            {
                e.SignatureState = "none"; e.TrustLabel = "Not a file";
            }

            if (!e.Enabled)
            {
                e.Reason = "Disabled. This item will not run automatically.";
                return;
            }
            if (e.FileMissing)
            {
                e.Reason = "The file this item points to was not found. It may be an old entry.";
                return;
            }
            if (e.Kind == "task" && e.StateLabel == "Triggers off")
            {
                e.Reason = "This task is enabled, but none of its triggers are active. It will not run automatically.";
                return;
            }

            int score = 0;
            List<string> signals = new List<string>();
            HashSet<string> seenSignals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool hiddenTask = e.Kind == "task" && e.Hidden && !e.IsMicrosoft;
            if (e.Actions != null && e.Actions.Count > 0)
            {
                for (int i = 0; i < e.Actions.Count; i++)
                {
                    TaskActionInfo action = e.Actions[i];
                    score += ScoreTarget(action.ExePath, action.Command, i == 0, i == 0 ? sig : null, hiddenTask, seenSignals, signals);
                }
            }
            else
            {
                score += ScoreTarget(exe, e.Command ?? "", true, sig, hiddenTask, seenSignals, signals);
            }

            score = Math.Min(100, score);
            e.RiskScore = score;
            e.Signals = signals;
            if (score >= 35)
            {
                e.IsSuspicious = true;
                e.Reason = signals.Count > 0 ? signals[0] : "This item has traits that malware sometimes uses. Review it before you trust it.";
                e.Reasons.Add("This item runs automatically. That is normal for many apps, but malware also uses startup entries and scheduled tasks.");
                e.Reasons.Add("These traits are not proof of a virus. Scan the file with Windows Defender and VirusTotal, or disable the task in Windows if you do not trust it.");
            }
            else
            {
                e.Reason = e.SignatureState == "valid" || e.SignatureState == "system" || e.SignatureState == "signed"
                    ? "Signed or trusted file. Runs automatically. Review it if you do not recognize it."
                    : "Starts automatically. No strong malware traits were found.";
            }
        }

        private static string SignatureStateFor(SignatureInfo sig, bool systemLoc, bool exists)
        {
            if (!exists) return "missing";
            if (sig != null && sig.Checked)
            {
                if (sig.TrustVerified) return "valid";
                if (systemLoc) return "system";
                if (sig.Invalid) return "invalid";
                if (sig.HasCertificate) return "signed";
                return "unsigned";
            }
            return "none";
        }

        private static string LowerFirst(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (char.IsLower(s[0])) return s;
            return char.ToLowerInvariant(s[0]) + s.Substring(1);
        }

        private static string Note(bool isPrimary, string notePrefix, string text)
        {
            return isPrimary ? text : notePrefix + LowerFirst(text);
        }

        private static int AddSignal(int score, List<string> signals, HashSet<string> seen, int points, string text)
        {
            if (string.IsNullOrEmpty(text) || !seen.Add(text)) return score;
            signals.Add(text);
            return score + points;
        }

        private static bool IsScriptInterpreter(string exeName)
        {
            string n = (exeName ?? "").ToLowerInvariant();
            try { n = Path.GetFileName(n) ?? n; } catch { }
            if (n.EndsWith(".exe", StringComparison.Ordinal)) n = n.Substring(0, n.Length - 4);
            return n == "powershell" || n == "powershell_ise" || n == "pwsh" || n == "cmd" || n == "wscript" || n == "cscript" || n == "mshta";
        }

        private static void AddScriptPath(List<string> paths, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string p = NormalizePath(raw.Trim().Trim('"', '\''));
            if (string.IsNullOrEmpty(p)) return;
            foreach (string existing in paths) { if (existing.Equals(p, StringComparison.OrdinalIgnoreCase)) return; }
            paths.Add(p);
        }

        private static List<string> ExtractScriptPaths(string command)
        {
            List<string> paths = new List<string>();
            if (string.IsNullOrWhiteSpace(command)) return paths;
            try
            {
                string expanded = ExpandEnv(command);
                foreach (Match m in QuotedScriptPathRegex.Matches(expanded)) AddScriptPath(paths, m.Groups[1].Value);
                foreach (Match m in ScriptPathRegex.Matches(expanded)) AddScriptPath(paths, m.Value);
            }
            catch { }
            return paths;
        }

        private int ScoreTarget(string path, string cmdLine, bool isPrimary, SignatureInfo primarySig, bool hiddenTask, HashSet<string> seenSignals, List<string> signals)
        {
            int score = 0;
            string exeName = "";
            if (!string.IsNullOrEmpty(path))
            {
                try { exeName = Path.GetFileName(path) ?? ""; } catch { }
            }
            string notePrefix = isPrimary ? "" : "Another action" + (string.IsNullOrEmpty(exeName) ? "" : " (" + exeName + ")") + ": ";
            bool exists = !string.IsNullOrEmpty(path) && File.Exists(path);

            if (exists)
            {
                bool systemFile = IsInSystemLocation(path);
                SignatureInfo sig = isPrimary ? primarySig : SignatureFor(path);
                string state = SignatureStateFor(sig, systemFile, true);
                bool unsigned = state == "unsigned" || state == "invalid";
                bool microsoftSigned = sig != null && sig.TrustVerified && !string.IsNullOrEmpty(sig.Signer) && sig.Signer.IndexOf("microsoft", StringComparison.OrdinalIgnoreCase) >= 0;

                if (state == "invalid")
                    score = AddSignal(score, signals, seenSignals, 40, Note(isPrimary, notePrefix, "The digital signature is present but not valid. The file may have been changed after it was signed."));
                else if (state == "unsigned" && !systemFile)
                {
                    if (Rules.IsRiskFolder(path))
                    {
                        if (Rules.IsDownloadsFolder(path)) score = AddSignal(score, signals, seenSignals, 18, Note(isPrimary, notePrefix, "Unsigned program that starts automatically from a downloads folder."));
                        else score = AddSignal(score, signals, seenSignals, 25, Note(isPrimary, notePrefix, "Unsigned program that starts automatically from a temporary or shared folder."));
                    }
                    else if (Rules.IsUserWritableLocation(path))
                        score = AddSignal(score, signals, seenSignals, 8, Note(isPrimary, notePrefix, "Unsigned program that starts automatically from a user-writable folder."));
                }

                string lowerName = (exeName ?? "").ToLowerInvariant();
                if (!string.IsNullOrEmpty(lowerName) && Rules.StrictSystemNames.Contains(lowerName) && !systemFile)
                    score = AddSignal(score, signals, seenSignals, 65, Note(isPrimary, notePrefix, "Uses the name of a core Windows process, but runs from a different folder."));

                if (!string.IsNullOrEmpty(lowerName) && Rules.ScriptTools.Contains(lowerName) && !systemFile && !microsoftSigned)
                    score = AddSignal(score, signals, seenSignals, 40, Note(isPrimary, notePrefix, "A Windows scripting tool starts automatically from an unusual folder."));

                string ext = "";
                try { ext = (Path.GetExtension(path) ?? "").ToLowerInvariant(); } catch { }
                if ((ext == ".vbs" || ext == ".js" || ext == ".wsf" || ext == ".hta" || ext == ".bat" || ext == ".cmd" || ext == ".ps1") && !systemFile)
                    score = AddSignal(score, signals, seenSignals, 25, Note(isPrimary, notePrefix, "A script file starts automatically. Scripts can hide malicious code."));

                if (unsigned && !systemFile)
                    score = AddSignal(score, signals, seenSignals, 15, Note(isPrimary, notePrefix, "Starts automatically and its digital signature is not verified."));
                if (hiddenTask && unsigned)
                    score = AddSignal(score, signals, seenSignals, 10, Note(isPrimary, notePrefix, "This hidden scheduled task starts a file with no verified signature."));
            }

            string cmd = cmdLine ?? "";
            if (!string.IsNullOrEmpty(cmd))
            {
                if (Rules.HiddenOrEncoded.IsMatch(cmd))
                    score = AddSignal(score, signals, seenSignals, 35, Note(isPrimary, notePrefix, "The command line contains hidden or encoded commands often used to conceal code."));
                if (Rules.LivingOffLand.IsMatch(cmd))
                    score = AddSignal(score, signals, seenSignals, 30, Note(isPrimary, notePrefix, "The command line uses a Windows tool in a way that can download or run hidden code."));
            }

            if (IsScriptInterpreter(exeName) && !string.IsNullOrEmpty(cmd))
            {
                List<string> scripts = ExtractScriptPaths(cmd);
                foreach (string script in scripts)
                {
                    if (IsInSystemLocation(script) || Rules.IsUnderWindows(script) || Rules.IsUnderProgramFiles(script)) continue;
                    bool riskScript = Rules.IsRiskFolder(script);
                    string scriptMsg = isPrimary
                        ? "A Windows scripting tool starts a script from a user-writable folder: " + script + ". Scripts can hide malicious code."
                        : "Another action (" + exeName + ") starts a script from a user-writable folder: " + script + ". Scripts can hide malicious code.";
                    score = AddSignal(score, signals, seenSignals, riskScript ? 45 : 35, scriptMsg);
                    if (riskScript)
                    {
                        string folderMsg = isPrimary
                            ? "The script is in a temporary, downloads, or shared folder: " + script + "."
                            : "Another action (" + exeName + ") runs a script from a temporary, downloads, or shared folder: " + script + ".";
                        score = AddSignal(score, signals, seenSignals, 10, folderMsg);
                    }
                }
            }
            return score;
        }

        // ------------------------------------------------------------------ Antivirus health

        private void ReadSecurityCenter(List<SecurityProduct> products)
        {
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\SecurityCenter2", "SELECT displayName, productState, timestamp, instanceGuid FROM AntiVirusProduct"))
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementObject mo in results)
                {
                    try
                    {
                        SecurityProduct p = new SecurityProduct();
                        p.Name = SafeWmiString(mo, "displayName");
                        if (string.IsNullOrEmpty(p.Name)) p.Name = "Antivirus";
                        int state = SafeWmiInt(mo, "productState", 0);
                        p.ProductState = state;
                        int rtBits = state & 0xF000;
                        p.RealTimeOn = rtBits == 0x1000;
                        p.DefinitionsUpToDate = (state & 0x10) == 0;
                        p.IsWindows = (state & 0x100) != 0 || p.Name.IndexOf("defender", StringComparison.OrdinalIgnoreCase) >= 0;
                        p.TimestampMs = WmiDateMs(SafeWmiValue(mo, "timestamp"));
                        products.Add(p);
                    }
                    catch { }
                    finally { try { mo.Dispose(); } catch { } }
                }
            }
            products.Sort(delegate(SecurityProduct a, SecurityProduct b)
            {
                int c = b.RealTimeOn.CompareTo(a.RealTimeOn);
                if (c != 0) return c;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }

        private void ReadDefender(DefenderStatus d)
        {
            d.Available = false;
            d.Error = "";
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender",
                    "SELECT RealTimeProtectionEnabled, AntivirusSignatureAge, AntivirusSignatureLastUpdated, AntivirusEnabled, IsTamperProtected, AMRunningMode, AntivirusSignatureVersion FROM MSFT_MpComputerStatus"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        try
                        {
                            d.Available = true;
                            d.AntivirusEnabled = SafeWmiBool(mo, "AntivirusEnabled", false);
                            d.RealTimeProtectionEnabled = SafeWmiBool(mo, "RealTimeProtectionEnabled", false);
                            object tamper = SafeWmiValue(mo, "IsTamperProtected");
                            if (tamper != null) { d.TamperKnown = true; d.TamperProtected = SafeWmiBool(mo, "IsTamperProtected", false); }
                            d.SignatureAgeDays = SafeWmiInt(mo, "AntivirusSignatureAge", -1);
                            d.SignatureLastUpdatedMs = WmiDateMs(SafeWmiValue(mo, "AntivirusSignatureLastUpdated"));
                            d.SignatureVersion = SafeWmiString(mo, "AntivirusSignatureVersion");
                            d.RunningMode = SafeWmiString(mo, "AMRunningMode");
                            break;
                        }
                        catch { }
                        finally { try { mo.Dispose(); } catch { } }
                    }
                }
            }
            catch (Exception ex)
            {
                d.Available = false;
                d.Error = ex.Message;
                LogError("Windows Defender status failed: " + ex.Message);
            }
        }

        private static object SafeWmiValue(ManagementBaseObject mo, string name)
        {
            try { return mo[name]; } catch { return null; }
        }

        private static string SafeWmiString(ManagementBaseObject mo, string name)
        {
            object v = SafeWmiValue(mo, name);
            return v == null ? "" : Convert.ToString(v).Trim();
        }

        private static int SafeWmiInt(ManagementBaseObject mo, string name, int fallback)
        {
            object v = SafeWmiValue(mo, name);
            if (v == null) return fallback;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static bool SafeWmiBool(ManagementBaseObject mo, string name, bool fallback)
        {
            object v = SafeWmiValue(mo, name);
            if (v == null) return fallback;
            try
            {
                if (v is bool) return (bool)v;
                bool b;
                if (bool.TryParse(Convert.ToString(v), out b)) return b;
                return Convert.ToInt32(v, CultureInfo.InvariantCulture) != 0;
            }
            catch { return fallback; }
        }

        private static long WmiDateMs(object value)
        {
            if (value == null) return 0;
            try
            {
                DateTime dt;
                if (value is DateTime) dt = (DateTime)value;
                else
                {
                    string s = Convert.ToString(value, CultureInfo.InvariantCulture).Trim();
                    // Defender WMI returns DMTF dates such as 20261228151640.000000+000.
                    if (Regex.IsMatch(s, @"^\d{14}\.\d{6}[+-]\d{3}$"))
                        dt = ManagementDateTimeConverter.ToDateTime(s);
                    else if (!DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                        return 0;
                }
                if (dt.Kind == DateTimeKind.Unspecified) dt = DateTime.SpecifyKind(dt, DateTimeKind.Local);
                DateTime utc = dt.ToUniversalTime();
                return (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            }
            catch { return 0; }
        }

        // ------------------------------------------------------------------ COM helpers

        private static object GetProperty(object o, string name, params object[] args)
        {
            if (o == null) return null;
            try { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, args); }
            catch { return null; }
        }

        private static object CallMethod(object o, string name, params object[] args)
        {
            if (o == null) return null;
            return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args);
        }

        private static object GetItem(object collection, int index)
        {
            if (collection == null) return null;
            try { return collection.GetType().InvokeMember("Item", BindingFlags.GetProperty, null, collection, new object[] { index }); }
            catch
            {
                try { return collection.GetType().InvokeMember("Item", BindingFlags.InvokeMethod, null, collection, new object[] { index }); }
                catch { return null; }
            }
        }

        private static void ReleaseCom(object o)
        {
            if (o == null) return;
            try { if (Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o); } catch { }
        }

        private static int ToInt(object v, int fallback)
        {
            if (v == null) return fallback;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static bool ToBool(object v, bool fallback)
        {
            if (v == null) return fallback;
            try
            {
                if (v is bool) return (bool)v;
                return Convert.ToInt32(v, CultureInfo.InvariantCulture) != 0;
            }
            catch { return fallback; }
        }
    }
}

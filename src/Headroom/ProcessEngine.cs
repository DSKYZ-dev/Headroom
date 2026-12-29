using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Headroom
{
    internal sealed class CpuSample
    {
        public double Seconds;
        public TimeSpan CpuTime;
    }

    internal sealed class WmiProc
    {
        public int Pid;
        public int ParentPid;
        public string CommandLine = "";
        public string ExePath = "";
        public long CreatedUtcTicks;
    }

    internal sealed class StaticCache
    {
        public SignatureInfo Sig = new SignatureInfo();
        public string FileVersion = "";
    }

    internal sealed class HistoryPoint
    {
        public long T;
        public double Cpu;
        public long FreeBytes;
    }

    internal sealed class RawProc
    {
        public int Pid;
        public int ParentPid;
        public string Name = "";
        public string Path = "";
        public string CommandLine = "";
        public long MemoryBytes;
        public long PrivateBytes;
        public long StartTicks;
        public double CpuPercent;
        public bool HasWindow;
        public string StartupName = "";
        public bool StartKnown;
    }

    internal sealed class ProcSample
    {
        public int Pid;
        public int ParentPid;
        public string ParentName = "";
        public string Name = "";
        public string DisplayName = "";
        public string AppName = "";
        public string AppKey = "";
        public string Path = "";
        public string CommandLine = "";
        public long MemoryBytes;
        public long PrivateBytes;
        public double CpuPercent;
        public long StartTicks;
        public bool StartKnown;
        public bool HasWindow;
        public string Category = "unknown";
        public string CategoryLabel = "Other";
        public string Recommendation = "keep";
        public string Reason = "";
        public List<string> Reasons = new List<string>();
        public List<string> Signals = new List<string>();
        public List<string> ProtectedReasons = new List<string>();
        public bool IsProtected;
        public bool IsGame;
        public bool IsOptional;
        public bool IsSuspicious;
        public bool AlwaysKeep;
        public bool StartsWithWindows;
        public bool CanPark;
        public bool CanEnd;
        public bool Signed;
        public bool SignatureValid;
        public bool SignatureInvalid;
        public string SignatureState = "unknown";
        public string Signer = "";
        public string Company = "";
        public string Description = "";
        public string FileVersion = "";
        public int RiskScore;
    }

    internal sealed class PlanProcess
    {
        public int Pid;
        public string Name = "";
        public string Path = "";
        public long StartTicks;
        public bool StartKnown;
        public long MemoryBytes;
        public string CommandLine = "";
    }

    internal sealed class PlanGroup
    {
        public string AppKey = "";
        public string AppName = "";
        public long MemoryBytes;
        public List<PlanProcess> Processes = new List<PlanProcess>();
        public string ExePath = "";
        public string Args = "";
        public string WorkingDir = "";
    }

    internal sealed class EngineScan
    {
        public DateTime GeneratedUtc;
        public ulong TotalBytes;
        public ulong AvailBytes;
        public int MemoryLoad;
        public double CpuPercent;
        public int Cores;
        public string HostName = "";
        public string OsName = "";
        public string CpuName = "";
        public long UptimeSeconds;
        public List<ProcSample> Processes = new List<ProcSample>();
        public List<PlanGroup> PlanGroups = new List<PlanGroup>();
        public long PlanTotalBytes;
        public long ProjectedFreeBytes;
        public long GoalBytes;
        public string GoalMode = "auto";
        public GameInfo ActiveGame;
        public GameInfo SelectedGame;
        public List<GameInfo> Games = new List<GameInfo>();
        public List<HistoryPoint> History = new List<HistoryPoint>();
    }

    internal sealed class ProcessEngine
    {
        private readonly ConfigStore _store;
        private readonly GameLibrary _library;
        private readonly object _gate = new object();
        private readonly Dictionary<int, CpuSample> _cpuSamples = new Dictionary<int, CpuSample>();
        private readonly Dictionary<string, StaticCache> _staticCache = new Dictionary<string, StaticCache>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, WmiProc> _wmi = new Dictionary<int, WmiProc>();
        private readonly List<HistoryPoint> _history = new List<HistoryPoint>();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Dictionary<string, string> _startupByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private DateTime _wmiStamp = DateTime.MinValue;
        private ulong _prevSysIdle, _prevSysKernel, _prevSysUser;
        private bool _hasPrevSys;
        private double _lastCpuPercent;
        private DateTime _lastHistoryUtc = DateTime.MinValue;
        private string _cpuName = "";
        private string _osName = "";
        private DateTime _staticCleanStamp = DateTime.MinValue;

        public ProcessEngine(ConfigStore store, GameLibrary library)
        {
            _store = store;
            _library = library;
            _cpuName = RegistryHelp.CpuName();
            BuildOsName();
            BuildStartupMap();
            try { RefreshWmi(true); } catch { }
        }

        private void BuildOsName()
        {
            try
            {
                string product = RegistryHelp.ReadString(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName");
                string build = RegistryHelp.ReadString(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber");
                string display = RegistryHelp.ReadString(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion");
                int b;
                if (int.TryParse(build, out b) && b >= 22000 && product.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
                    product = "Windows 11" + product.Substring("Windows 10".Length);
                if (string.IsNullOrEmpty(product)) product = "Windows";
                _osName = product + (string.IsNullOrEmpty(display) ? "" : " " + display);
            }
            catch { _osName = "Windows"; }
        }

        private void BuildStartupMap()
        {
            try
            {
                string[] runKeys = new string[] {
                    @"Software\Microsoft\Windows\CurrentVersion\Run",
                    @"Software\Microsoft\Windows\CurrentVersion\RunOnce"
                };
                foreach (string key in runKeys) ReadRunKey(Registry.CurrentUser, key);
                ReadRunKey(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run");
                ReadRunKey(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run");
                string[] folders = new string[] {
                    Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)
                };
                foreach (string folder in folders)
                {
                    if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;
                    foreach (string file in Directory.GetFiles(folder, "*.exe")) AddStartup(file, Path.GetFileNameWithoutExtension(file));
                }
            }
            catch { }
        }

        private void ReadRunKey(RegistryKey root, string subKey)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(subKey, false))
                {
                    if (k == null) return;
                    foreach (string valueName in k.GetValueNames())
                    {
                        string cmd = Convert.ToString(k.GetValue(valueName) ?? "");
                        string exe = ExtractExeFromCommand(cmd);
                        if (!string.IsNullOrEmpty(exe)) AddStartup(exe, valueName);
                    }
                }
            }
            catch { }
        }

        private void AddStartup(string exe, string label)
        {
            try
            {
                string full = Environment.ExpandEnvironmentVariables(exe.Trim().Trim('"'));
                if (string.IsNullOrEmpty(full)) return;
                full = Path.GetFullPath(full);
                if (!_startupByPath.ContainsKey(full)) _startupByPath[full] = label ?? "";
            }
            catch { }
        }

        private static string ExtractExeFromCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return "";
            string s = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1) return s.Substring(1, end - 1);
            }
            int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0) return s.Substring(0, exeIdx + 4).Trim();
            int sp = s.IndexOf(' ');
            return (sp > 0 ? s.Substring(0, sp) : s).Trim();
        }

        private void RefreshWmi(bool force)
        {
            if (!force && (DateTime.UtcNow - _wmiStamp).TotalSeconds < 20) return;
            Dictionary<int, WmiProc> fresh = new Dictionary<int, WmiProc>();
            try
            {
                ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId, CommandLine, ExecutablePath, CreationDate FROM Win32_Process");
                foreach (ManagementObject mo in searcher.Get())
                {
                    try
                    {
                        WmiProc w = new WmiProc();
                        w.Pid = Convert.ToInt32(mo["ProcessId"]);
                        w.ParentPid = Convert.ToInt32(mo["ParentProcessId"]);
                        w.CommandLine = mo["CommandLine"] == null ? "" : Convert.ToString(mo["CommandLine"]);
                        w.ExePath = mo["ExecutablePath"] == null ? "" : Convert.ToString(mo["ExecutablePath"]);
                        object cd = mo["CreationDate"];
                        if (cd != null)
                        {
                            try
                            {
                                DateTime dt = ManagementDateTimeConverter.ToDateTime(Convert.ToString(cd));
                                w.CreatedUtcTicks = dt.ToUniversalTime().Ticks;
                            }
                            catch { }
                        }
                        fresh[w.Pid] = w;
                    }
                    catch { }
                    finally { try { mo.Dispose(); } catch { } }
                }
                _wmi.Clear();
                foreach (KeyValuePair<int, WmiProc> kv in fresh) _wmi[kv.Key] = kv.Value;
                _wmiStamp = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                _wmiStamp = DateTime.UtcNow;
                _store.Log("WMI process detail refresh failed: " + ex.Message);
            }
        }

        private WmiProc GetWmiFor(int pid, long startTicks, bool startKnown)
        {
            WmiProc w;
            if (!_wmi.TryGetValue(pid, out w)) return null;
            if (startKnown && w.CreatedUtcTicks > 0)
            {
                long diff = Math.Abs(w.CreatedUtcTicks - startTicks);
                if (diff > TimeSpan.FromSeconds(8).Ticks) return null;
            }
            return w;
        }

        private StaticCache GetStatic(string path)
        {
            if (string.IsNullOrEmpty(path)) return new StaticCache();
            StaticCache entry;
            if (_staticCache.TryGetValue(path, out entry)) return entry;
            entry = new StaticCache();
            entry.Sig = SignatureInspector.Quick(path);
            entry.FileVersion = entry.Sig.FileVersion;
            _staticCache[path] = entry;
            return entry;
        }

        private static Dictionary<int, int> GetParentPids()
        {
            Dictionary<int, int> map = new Dictionary<int, int>();
            IntPtr snap = CreateToolhelp32Snapshot(0x00000002, 0);
            if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
            try
            {
                PROCESSENTRY32 pe = new PROCESSENTRY32();
                pe.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
                if (Process32First(snap, ref pe))
                {
                    do { map[(int)pe.th32ProcessID] = (int)pe.th32ParentProcessID; }
                    while (Process32Next(snap, ref pe));
                }
            }
            finally { CloseHandle(snap); }
            return map;
        }

        private double SampleCpu()
        {
            ulong idle, kernel, user;
            if (!SignatureInspector.ReadSystemTimes(out idle, out kernel, out user)) return _lastCpuPercent;
            double result = _lastCpuPercent;
            if (_hasPrevSys)
            {
                ulong dIdle = idle - _prevSysIdle;
                ulong dKernel = kernel - _prevSysKernel;
                ulong dUser = user - _prevSysUser;
                ulong total = dKernel + dUser;
                if (total > 0)
                {
                    double busy = (double)(total > dIdle ? total - dIdle : 0);
                    result = Math.Round(Math.Min(100.0, Math.Max(0.0, busy / total * 100.0)), 1);
                }
            }
            _prevSysIdle = idle; _prevSysKernel = kernel; _prevSysUser = user; _hasPrevSys = true;
            _lastCpuPercent = result;
            return result;
        }

        private List<RawProc> CollectRaw(out double systemCpu)
        {
            RefreshWmi(false);
            Dictionary<int, int> parents = GetParentPids();
            Process[] procs;
            try { procs = Process.GetProcesses(); } catch { procs = new Process[0]; }
            List<RawProc> raw = new List<RawProc>();
            int cores = Math.Max(1, Environment.ProcessorCount);
            double nowSec = _clock.Elapsed.TotalSeconds;
            HashSet<int> alive = new HashSet<int>();

            foreach (Process p in procs)
            {
                int pid = 0;
                try
                {
                    pid = p.Id;
                    alive.Add(pid);
                    RawProc r = new RawProc();
                    r.Pid = pid;
                    try { r.Name = p.ProcessName ?? ""; } catch { r.Name = ""; }
                    string low = (r.Name ?? "").Trim().ToLowerInvariant();
                    if (low == "idle") low = "system idle process";
                    else if (low == "system" || low == "registry" || low == "secure system" || low == "memory compression") { }
                    else if (low.Length > 0 && low.IndexOf('.') < 0) low = low + ".exe";
                    r.Name = low;
                    int pp;
                    if (parents.TryGetValue(pid, out pp)) r.ParentPid = pp;
                    try
                    {
                        if (pid > 4)
                        {
                            DateTime st = p.StartTime.ToUniversalTime();
                            r.StartTicks = st.Ticks;
                            r.StartKnown = true;
                        }
                    }
                    catch { }
                    try
                    {
                        if (pid > 4)
                        {
                            r.MemoryBytes = p.WorkingSet64;
                            r.PrivateBytes = p.PrivateMemorySize64;
                        }
                    }
                    catch { }
                    try
                    {
                        if (pid > 4)
                        {
                            string path = "";
                            try { path = p.MainModule.FileName; } catch { path = ""; }
                            if (string.IsNullOrEmpty(path))
                            {
                                try { path = SignatureInspector.GetProcessImagePath(pid); } catch { path = ""; }
                            }
                            r.Path = path ?? "";
                        }
                    }
                    catch { }
                    try { r.HasWindow = pid > 4 && p.MainWindowHandle != IntPtr.Zero; } catch { }
                    // CPU sample.
                    try
                    {
                        if (pid > 4)
                        {
                            TimeSpan cpu = p.TotalProcessorTime;
                            CpuSample prev;
                            if (_cpuSamples.TryGetValue(pid, out prev))
                            {
                                double dt = nowSec - prev.Seconds;
                                if (dt > 0.05)
                                {
                                    double pct = (cpu - prev.CpuTime).TotalSeconds / dt / cores * 100.0;
                                    r.CpuPercent = Math.Round(Math.Min(100.0, Math.Max(0.0, pct)), 1);
                                }
                            }
                            CpuSample s = new CpuSample();
                            s.Seconds = nowSec; s.CpuTime = cpu;
                            _cpuSamples[pid] = s;
                        }
                    }
                    catch { }
                    raw.Add(r);
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            // Drop CPU samples for processes that ended.
            if (_cpuSamples.Count > 400 || (int)(nowSec) % 30 == 0)
            {
                List<int> dead = new List<int>();
                foreach (int id in _cpuSamples.Keys) { if (!alive.Contains(id)) dead.Add(id); }
                foreach (int id in dead) _cpuSamples.Remove(id);
            }
            // Fill missing details from WMI and startup map.
            foreach (RawProc r in raw)
            {
                WmiProc w = GetWmiFor(r.Pid, r.StartTicks, r.StartKnown);
                if (w != null)
                {
                    if (string.IsNullOrEmpty(r.Path)) r.Path = w.ExePath ?? "";
                    r.CommandLine = w.CommandLine ?? "";
                    if (r.ParentPid == 0 || !parents.ContainsKey(r.Pid)) r.ParentPid = w.ParentPid;
                    if (!r.StartKnown && w.CreatedUtcTicks > 0) { r.StartTicks = w.CreatedUtcTicks; r.StartKnown = true; }
                }
                if (!r.StartKnown)
                {
                    CpuSample cs;
                    if (_cpuSamples.TryGetValue(r.Pid, out cs)) { }
                }
                string sname;
                if (!string.IsNullOrEmpty(r.Path) && _startupByPath.TryGetValue(r.Path, out sname)) r.StartupName = sname ?? "yes";
            }
            systemCpu = SampleCpu();
            return raw;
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

        private ProcSample Classify(RawProc r, StaticCache st, GameInfo activeGame, List<GameInfo> games, bool ignored, ProfileDef profile)
        {
            ProcSample p = new ProcSample();
            p.Pid = r.Pid; p.ParentPid = r.ParentPid; p.Name = r.Name; p.Path = r.Path ?? "";
            p.CommandLine = r.CommandLine ?? "";
            p.MemoryBytes = r.MemoryBytes; p.PrivateBytes = r.PrivateBytes; p.CpuPercent = r.CpuPercent;
            p.StartTicks = r.StartTicks; p.StartKnown = r.StartKnown; p.HasWindow = r.HasWindow;
            p.StartsWithWindows = !string.IsNullOrEmpty(r.StartupName);
            SignatureInfo sig = st.Sig;
            // A system folder is not proof of trust. Trust comes only from a verified signature.
            bool unverifiedSystemFile = sig.Checked && !sig.DeepChecked && !sig.HasCertificate && !string.IsNullOrEmpty(p.Path) && IsInSystemLocation(p.Path);
            p.Signer = sig.Signer ?? "";
            p.Company = sig.Company ?? "";
            p.Description = sig.Description ?? "";
            p.FileVersion = st.FileVersion ?? "";
            p.SignatureState = SignatureInspector.TrustState(sig);
            p.Signed = sig.HasCertificate;
            p.SignatureValid = sig.TrustVerified;
            p.SignatureInvalid = sig.Invalid;

            p.AppKey = r.Name.ToLowerInvariant();
            OptionalAppDef optDef;
            Rules.OptionalApps.TryGetValue(r.Name, out optDef);
            string friendly;
            if (optDef != null) friendly = optDef.DisplayName;
            else
            {
                string fr;
                if (Rules.FriendlyNames.TryGetValue(r.Name, out fr)) friendly = fr;
                else if (!string.IsNullOrEmpty(sig.Description)) friendly = sig.Description;
                else friendly = CleanImageName(r.Name);
            }
            p.DisplayName = friendly;
            p.AppName = optDef != null ? optDef.DisplayName : friendly;

            // 1. Game relations have priority: never touch a game.
            if (activeGame != null && GameLibrary.ProcessMatchesGame(p.Path, activeGame, true))
            {
                p.IsGame = true; p.IsProtected = true; p.Category = "game"; p.CategoryLabel = "Game running";
                p.Recommendation = "keep";
                p.Reason = "Your active game stays untouched.";
                p.Reasons.Add("Headroom detects this process as part of " + activeGame.Name + ".");
                p.Reasons.Add("Game processes, overlays, and anti-cheat are always kept.");
                p.ProtectedReasons.Add("Active game");
                p.CanEnd = false; p.CanPark = false;
                return p;
            }
            foreach (GameInfo g in games)
            {
                if (GameLibrary.ProcessMatchesGame(p.Path, g, false))
                {
                    p.IsProtected = true; p.Category = "protected"; p.CategoryLabel = "Protected";
                    p.Recommendation = "keep";
                    p.Reason = "Part of " + g.Name + ". Headroom leaves game files alone.";
                    p.Reasons.Add("This file is inside the install folder for " + g.Name + ".");
                    p.ProtectedReasons.Add("Game install or helper");
                    p.CanEnd = false; p.CanPark = false;
                    return p;
                }
            }

            // 2. Protected names, but only when they run from a believable location.
            string protectKind;
            if (Rules.ProtectedNames.TryGetValue(r.Name, out protectKind))
            {
                bool self = protectKind == "self";
                bool risky = Rules.IsRiskFolder(p.Path);
                bool sysLocationOk = string.IsNullOrEmpty(p.Path) || (IsInSystemLocation(p.Path) && !risky);
                bool strictOk = !Rules.StrictSystemNames.Contains(r.Name) || sysLocationOk;
                bool locationOk = self || (!risky && strictOk);
                if (locationOk)
                {
                    p.IsProtected = true; p.Category = "protected"; p.CategoryLabel = "Protected";
                    p.Recommendation = "keep"; p.CanEnd = false; p.CanPark = false;
                    if (protectKind == "security")
                    {
                        p.Reason = "Security software stays on while you play.";
                        p.ProtectedReasons.Add("Security product");
                        p.Reasons.Add("Headroom never closes antivirus or security tools.");
                    }
                    else if (protectKind == "launcher")
                    {
                        p.Reason = "Launchers and anti-cheat must stay open so games can start and run.";
                        p.ProtectedReasons.Add("Game launcher or anti-cheat");
                        p.Reasons.Add("Closing launchers can stop a game from starting or break anti-cheat.");
                    }
                    else if (protectKind == "hardware")
                    {
                        p.Reason = "Keeps your display, audio, or controls working smoothly.";
                        p.ProtectedReasons.Add("Display, audio, or controls");
                        p.Reasons.Add("Closing drivers and device helpers can cause stutter, lost sound, or broken controls.");
                    }
                    else if (protectKind == "self")
                    {
                        p.Reason = "This is Headroom.";
                        p.ProtectedReasons.Add("Headroom");
                    }
                    else if (protectKind == "runtime")
                    {
                        p.Reason = "Shared WebView2 runtime. Other apps may depend on it.";
                        p.ProtectedReasons.Add("WebView2 runtime");
                        p.Reasons.Add("Many Windows apps share this runtime. Windows manages its lifetime.");
                    }
                    else
                    {
                        p.Reason = "Windows needs this process. Closing it can make the PC or game unstable.";
                        p.ProtectedReasons.Add("Windows system process");
                        p.Reasons.Add("This is a core Windows component.");
                    }
                    return p;
                }
            }

            // 3. Safe-to-park apps: known image name + valid trusted signature from the expected publisher.
            if (optDef != null && IsOptionalSignatureValid(sig, optDef))
            {
                p.IsOptional = true; p.AlwaysKeep = ignored;
                p.Category = "optional"; p.CategoryLabel = "Safe to park";
                p.Reasons.Add("This is a known optional app: " + optDef.DisplayName + ".");
                p.Reasons.Add("Publisher verified: " + (string.IsNullOrEmpty(sig.Signer) ? "valid digital signature" : sig.Signer) + ".");
                p.Reasons.Add("Headroom can park it and reopen it when your session ends.");
                bool keptByProfile = Profiles.KeepsApp(profile.Id, r.Name);
                if (ignored)
                {
                    p.Recommendation = "keep";
                    p.Reason = "You marked " + optDef.DisplayName + " to always keep.";
                    p.CanPark = false;
                }
                else if (keptByProfile)
                {
                    p.Recommendation = "keep";
                    p.Reason = profile.Name + " profile keeps browsers and chat apps open.";
                    p.Reasons.Add("The " + profile.Name + " profile leaves browsers and chat apps running so your docs and teammates stay close. Switch profiles to park it.");
                    p.CanPark = false;
                }
                else
                {
                    p.Recommendation = "park";
                    p.Reason = "Optional app. Safe to park for gaming and reopen later.";
                    p.CanPark = true;
                }
                p.CanEnd = true;
                return p;
            }

            // 4. Suspicion scoring for everything else.
            int score = 0;
            List<string> signals = new List<string>();
            bool certFound = sig.HasCertificate;
            bool valid = sig.TrustVerified;
            bool unsigned = !certFound;

            if (sig.Invalid)
            {
                score += 40;
                signals.Add("The digital signature is present but not valid. The file may have been changed after it was signed.");
            }
            else if (unsigned)
            {
                if (Rules.IsRiskFolder(p.Path))
                {
                    if (Rules.IsDownloadsFolder(p.Path))
                    {
                        score += 18;
                        signals.Add("Unsigned program running from a downloads folder.");
                    }
                    else
                    {
                        score += 25;
                        signals.Add("Unsigned program running from a temporary or shared folder.");
                    }
                }
                else if (Rules.IsUserWritableLocation(p.Path))
                {
                    score += 8;
                    signals.Add("Unsigned program running from a user-writable folder.");
                }
            }

            if (Rules.StrictSystemNames.Contains(r.Name) && !string.IsNullOrEmpty(p.Path) && !IsInSystemLocation(p.Path))
            {
                score += 65;
                signals.Add("Uses the name of a core Windows process, but runs from a different folder.");
            }
            else if (protectKind != null && !p.IsProtected)
            {
                score += 40;
                signals.Add("Uses the name of a trusted system or security process, but runs from an unsafe folder.");
            }

            if (Rules.ScriptTools.Contains(r.Name) && !string.IsNullOrEmpty(p.Path) && !Rules.IsUnderSystemDir(p.Path))
            {
                bool microsoftSigned = valid && !string.IsNullOrEmpty(sig.Signer) && sig.Signer.IndexOf("microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!microsoftSigned)
                {
                    score += 40;
                    signals.Add("A Windows scripting tool is running from an unusual folder.");
                }
            }

            if (!string.IsNullOrEmpty(p.CommandLine))
            {
                if (Rules.HiddenOrEncoded.IsMatch(p.CommandLine))
                {
                    score += 35;
                    signals.Add("The command line contains hidden or encoded commands often used to conceal code.");
                }
                if (Rules.LivingOffLand.IsMatch(p.CommandLine))
                {
                    score += 30;
                    signals.Add("The command line uses a Windows tool in a way that can download or run hidden code.");
                }
            }

            if (p.StartsWithWindows && unsigned)
            {
                score += 15;
                signals.Add("Starts automatically when you sign in and has no digital signature.");
            }

            score = Math.Min(100, score);
            p.RiskScore = score;
            p.Signals = signals;

            if (score >= 35)
            {
                p.IsSuspicious = true; p.Category = "suspicious"; p.CategoryLabel = "Needs review";
                p.Recommendation = "review";
                p.Reason = signals.Count > 0 ? signals[0] : "This process has unusual traits. Review it before you act.";
                p.Reasons.Add("Headroom found traits that malware sometimes uses. This is not proof of a virus.");
                p.Reasons.Add("Review the file, then scan it with Windows Defender and VirusTotal before you delete or end it.");
                p.CanEnd = true; p.CanPark = false;
                return p;
            }

            p.CanEnd = r.Pid > 4;
            if (p.HasWindow)
            {
                p.Category = "app"; p.CategoryLabel = "App";
                p.Recommendation = "keep";
                p.Reason = valid ? "Open app with a valid signature. Keep it if you are using it." : "Open app. Keep it if you are using it, or end it when you are done.";
                if (valid) p.Reasons.Add("The digital signature is valid: " + (string.IsNullOrEmpty(sig.Signer) ? "verified publisher" : sig.Signer) + ".");
                p.Reasons.Add("Open apps are not parked automatically.");
            }
            else if ((certFound && valid) || unverifiedSystemFile)
            {
                p.Category = "background"; p.CategoryLabel = "Background";
                p.Recommendation = "keep";
                if (unverifiedSystemFile)
                {
                    p.Reason = "File in a Windows system folder. Headroom could not verify its signature, so it leaves it alone.";
                    p.Reasons.Add("It runs from a Windows system folder and is not on Headroom's optional app list.");
                }
                else
                {
                    p.Reason = "Signed background process. Not on Headroom's optional app list.";
                    p.Reasons.Add("Signed by " + (string.IsNullOrEmpty(sig.Signer) ? "a verified publisher" : sig.Signer) + ".");
                }
                p.Reasons.Add("Headroom only parks apps it knows are optional, so it leaves this one running.");
            }
            else
            {
                p.Category = "unknown"; p.CategoryLabel = "Other";
                p.Recommendation = "keep";
                p.Reason = "Headroom has no clear label for this process. Keep it unless you know what it is.";
                p.Reasons.Add("No known safe-to-park label. No strong malware traits were found.");
                if (certFound && !valid) p.Reasons.Add("The signature could not be verified.");
            }
            return p;
        }

        private bool IsOptionalSignatureValid(SignatureInfo sig, OptionalAppDef def)
        {
            if (sig == null || def == null) return false;
            if (!sig.DeepChecked) return false;
            if (!sig.TrustVerified) return false;
            if (string.IsNullOrEmpty(sig.Signer)) return false;
            return sig.Signer.IndexOf(def.PublisherKeyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string CleanImageName(string image)
        {
            if (string.IsNullOrEmpty(image)) return "Unknown process";
            string s = image;
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            if (s.Length == 0) return image;
            return Char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        public static long ComputeGoalBytes(ulong totalBytes, string mode, int autoPercent)
        {
            const long GB = 1024L * 1024L * 1024L;
            long total = (long)totalBytes;
            int pct = autoPercent > 0 ? autoPercent : 25;
            if (string.IsNullOrEmpty(mode) || mode.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                return (long)(total * (pct / 100.0));
            }
            int gb;
            if (int.TryParse(mode, out gb) && gb > 0)
            {
                long wanted = gb * GB;
                if (total > 0 && wanted > total) wanted = total;
                return wanted;
            }
            return (long)(total * (pct / 100.0));
        }

        public EngineScan Scan(string selectedGameId, bool forceWmi)
        {
            lock (_gate)
            {
                if (forceWmi) RefreshWmi(true);
                _library.EnsureDetected(false);
                double sysCpu;
                List<RawProc> raw = CollectRaw(out sysCpu);
                List<string> paths = new List<string>();
                foreach (RawProc r in raw) { if (!string.IsNullOrEmpty(r.Path)) paths.Add(r.Path); }

                string preferredGameId = "";
                if (_store.Config.Session != null && !string.IsNullOrEmpty(_store.Config.Session.GameId)) preferredGameId = _store.Config.Session.GameId;
                else if (!string.IsNullOrEmpty(selectedGameId)) preferredGameId = selectedGameId;
                GameInfo active = _library.FindOwningGame(paths, preferredGameId);
                List<GameInfo> games = _library.Snapshot();
                foreach (GameInfo g in games)
                {
                    g.Running = false;
                    foreach (string path in paths)
                    {
                        if (GameLibrary.ProcessMatchesGame(path, g, true)) { g.Running = true; break; }
                    }
                }
                GameInfo selected = _library.Find(selectedGameId);
                if (selected == null && active != null) selected = _library.Find(active.Id);
                if (selected == null && games.Count > 0) selected = games[0];

                // Validate signatures of user-space files (cheap, cached) before classification.
                HashSet<string> ignored = new HashSet<string>(_store.Config.IgnoredApps ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
                Dictionary<int, StaticCache> staticByPid = new Dictionary<int, StaticCache>();
                foreach (RawProc r in raw)
                {
                    StaticCache st;
                    if (string.IsNullOrEmpty(r.Path)) st = new StaticCache();
                    else
                    {
                        st = GetStatic(r.Path);
                        if (!st.Sig.DeepChecked && !Rules.IsUnderWindows(r.Path) && File.Exists(r.Path))
                        {
                            try { SignatureInspector.EnsureDeep(st.Sig, r.Path); } catch { }
                        }
                    }
                    staticByPid[r.Pid] = st;
                }

                EngineScan scan = new EngineScan();
                scan.GeneratedUtc = DateTime.UtcNow;
                ulong total, avail; int load;
                SignatureInspector.ReadSystemMemory(out total, out avail, out load);
                scan.TotalBytes = total; scan.AvailBytes = avail; scan.MemoryLoad = load;
                scan.CpuPercent = sysCpu;
                scan.Cores = Environment.ProcessorCount;
                scan.HostName = Environment.MachineName;
                scan.OsName = _osName;
                scan.CpuName = _cpuName;
                scan.UptimeSeconds = (long)(SignatureInspector.GetUptimeMs() / 1000UL);
                scan.ActiveGame = active;
                scan.SelectedGame = selected;
                scan.Games = games;

                // Make sure an active game's process gets its signature validated if needed (already done for non-Windows).
                ProfileDef profile = Profiles.Get(_store.Config.ActiveProfile);
                Dictionary<int, ProcSample> byPid = new Dictionary<int, ProcSample>();
                foreach (RawProc r in raw)
                {
                    StaticCache st = staticByPid[r.Pid];
                    ProcSample sample;
                    try { sample = Classify(r, st, active, games, ignored.Contains(r.Name), profile); }
                    catch (Exception ex)
                    {
                        _store.Log("Classification failed for " + r.Name + ": " + ex.Message);
                        sample = new ProcSample();
                        sample.Pid = r.Pid; sample.Name = r.Name; sample.Path = r.Path ?? ""; sample.MemoryBytes = r.MemoryBytes; sample.PrivateBytes = r.PrivateBytes; sample.CpuPercent = r.CpuPercent;
                        sample.StartTicks = r.StartTicks; sample.StartKnown = r.StartKnown; sample.DisplayName = CleanImageName(r.Name); sample.AppName = sample.DisplayName; sample.AppKey = r.Name;
                        sample.Category = "protected"; sample.CategoryLabel = "Protected"; sample.Recommendation = "keep"; sample.IsProtected = true; sample.CanEnd = false; sample.CanPark = false;
                        sample.Reason = "Headroom could not fully inspect this process, so it is kept safe.";
                    }
                    scan.Processes.Add(sample);
                    byPid[sample.Pid] = sample;
                }
                foreach (ProcSample p in scan.Processes)
                {
                    ProcSample par;
                    if (p.ParentPid > 0 && byPid.TryGetValue(p.ParentPid, out par)) p.ParentName = par.DisplayName;
                }
                scan.Processes.Sort(delegate(ProcSample a, ProcSample b)
                {
                    int c = b.MemoryBytes.CompareTo(a.MemoryBytes);
                    if (c != 0) return c;
                    return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
                });

                // Plan groups.
                Dictionary<string, PlanGroup> groups = new Dictionary<string, PlanGroup>(StringComparer.OrdinalIgnoreCase);
                foreach (ProcSample p in scan.Processes)
                {
                    if (p.Recommendation != "park" || p.Category != "optional") continue;
                    PlanGroup g;
                    if (!groups.TryGetValue(p.AppKey, out g))
                    {
                        g = new PlanGroup();
                        g.AppKey = p.AppKey; g.AppName = p.AppName;
                        groups[p.AppKey] = g;
                    }
                    PlanProcess pp = new PlanProcess();
                    pp.Pid = p.Pid; pp.Name = p.Name; pp.Path = p.Path; pp.StartTicks = p.StartTicks; pp.StartKnown = p.StartKnown; pp.MemoryBytes = p.MemoryBytes; pp.CommandLine = p.CommandLine;
                    g.Processes.Add(pp);
                    g.MemoryBytes += p.MemoryBytes;
                }
                scan.PlanGroups = groups.Values.ToList();
                foreach (PlanGroup g in scan.PlanGroups)
                {
                    g.Processes.Sort(delegate(PlanProcess a, PlanProcess b) { return b.MemoryBytes.CompareTo(a.MemoryBytes); });
                    g.MemoryBytes = g.Processes.Sum(delegate(PlanProcess x) { return x.MemoryBytes; });
                    ChooseRestoreTarget(g);
                    scan.PlanTotalBytes += g.MemoryBytes;
                }
                scan.PlanGroups.Sort(delegate(PlanGroup a, PlanGroup b) { return b.MemoryBytes.CompareTo(a.MemoryBytes); });
                long planTotal = Math.Min(scan.PlanTotalBytes, Math.Max(0, (long)total - (long)avail));
                scan.PlanTotalBytes = planTotal;
                scan.ProjectedFreeBytes = Math.Min((long)total, (long)avail + planTotal);
                scan.GoalMode = string.IsNullOrEmpty(_store.Config.FreeGoalMode) ? "auto" : _store.Config.FreeGoalMode;
                scan.GoalBytes = ComputeGoalBytes(total, scan.GoalMode, profile.GoalPercent);

                // History (about one point every 1.2 seconds).
                if ((DateTime.UtcNow - _lastHistoryUtc).TotalMilliseconds >= 1100)
                {
                    HistoryPoint hp = new HistoryPoint();
                    hp.T = NowMs(); hp.Cpu = scan.CpuPercent; hp.FreeBytes = (long)avail;
                    _history.Add(hp);
                    while (_history.Count > 48) _history.RemoveAt(0);
                    _lastHistoryUtc = DateTime.UtcNow;
                }
                scan.History = new List<HistoryPoint>(_history);

                // Cache cleanup.
                if ((DateTime.UtcNow - _staticCleanStamp).TotalMinutes > 5 && _staticCache.Count > 400)
                {
                    _staticCache.Clear();
                    _staticCleanStamp = DateTime.UtcNow;
                }
                return scan;
            }
        }

        private static void ChooseRestoreTarget(PlanGroup g)
        {
            PlanProcess main = null;
            PlanProcess fallback = null;
            foreach (PlanProcess pp in g.Processes)
            {
                if (fallback == null && !string.IsNullOrEmpty(pp.Path)) fallback = pp;
                if (string.IsNullOrEmpty(pp.Path)) continue;
                string cmd = pp.CommandLine ?? "";
                bool helper = cmd.IndexOf("--type=", StringComparison.OrdinalIgnoreCase) >= 0
                    || cmd.IndexOf("--utility-sub-type", StringComparison.OrdinalIgnoreCase) >= 0
                    || cmd.IndexOf("--processStart", StringComparison.OrdinalIgnoreCase) >= 0
                    || pp.Name.IndexOf("helper", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!helper) { main = pp; break; }
            }
            if (main == null) main = fallback;
            if (main != null)
            {
                g.ExePath = main.Path ?? "";
                g.Args = ExtractArgs(main.CommandLine, g.ExePath);
                try { g.WorkingDir = Path.GetDirectoryName(g.ExePath) ?? ""; } catch { g.WorkingDir = ""; }
            }
        }

        private static string ExtractArgs(string cmdLine, string exePath)
        {
            if (string.IsNullOrWhiteSpace(cmdLine) || string.IsNullOrEmpty(exePath)) return "";
            string s = cmdLine.Trim();
            string exe = exePath.Trim();
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                if (end > 0)
                {
                    string after = s.Substring(end + 1).Trim();
                    return after;
                }
            }
            if (s.StartsWith(exe, StringComparison.OrdinalIgnoreCase)) return s.Substring(exe.Length).Trim();
            string name = Path.GetFileName(exe);
            if (s.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return s.Substring(name.Length).Trim();
            return "";
        }

        public SignatureInfo GetStaticSignature(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            lock (_gate)
            {
                StaticCache st;
                if (!_staticCache.TryGetValue(path, out st)) return null;
                return st.Sig;
            }
        }

        public StaticCache FindStatic(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            lock (_gate)
            {
                StaticCache st;
                if (!_staticCache.TryGetValue(path, out st)) return null;
                return st;
            }
        }

        public bool IsOptionalSignatureValidForTest(SignatureInfo sig, string imageName)
        {
            OptionalAppDef def;
            if (!Rules.OptionalApps.TryGetValue(imageName, out def)) return false;
            return IsOptionalSignatureValid(sig, def);
        }

        public ProcSample FindInScan(EngineScan scan, int pid, long startTicks)
        {
            foreach (ProcSample p in scan.Processes)
            {
                if (p.Pid == pid) return p;
            }
            return null;
        }

        public static bool SameInstance(ProcSample p, Process proc)
        {
            if (p == null || proc == null) return false;
            try
            {
                if (p.Pid != proc.Id) return false;
                string n = (proc.ProcessName ?? "").ToLowerInvariant();
                if (!n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && n.IndexOf('.') < 0) n += ".exe";
                if (!n.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) return false;
                if (p.StartKnown)
                {
                    try
                    {
                        long ticks = proc.StartTime.ToUniversalTime().Ticks;
                        if (Math.Abs(ticks - p.StartTicks) > TimeSpan.FromSeconds(2).Ticks) return false;
                    }
                    catch { }
                }
                return true;
            }
            catch { return false; }
        }

        public static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);
    }
}

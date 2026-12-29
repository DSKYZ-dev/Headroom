using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Headroom
{
    // ============================================================== Hardware detection

    internal sealed class GpuInfo
    {
        public string Name = "";
        public string Vendor = "other";
        public string VendorLabel = "Other";
        public string Kind = "discrete";
        public string KindLabel = "Dedicated";
        public long VramBytes = 0;
        public string DriverVersion = "";
    }

    internal sealed class HardwareInfo
    {
        public string CpuName = "";
        public int Cores = 0;
        public long TotalBytes = 0;
        public List<GpuInfo> Gpus = new List<GpuInfo>();
        public bool Hybrid = false;
        public string GameGpuName = "";
        public string PowerGpuName = "";
    }

    internal static class HardwareDetector
    {
        public static HardwareInfo Detect()
        {
            HardwareInfo h = new HardwareInfo();
            try { h.CpuName = RegistryHelp.CpuName(); } catch { h.CpuName = ""; }
            if (string.IsNullOrEmpty(h.CpuName)) h.CpuName = "Processor";
            h.Cores = Environment.ProcessorCount;
            ulong total, avail; int load;
            SignatureInspector.ReadSystemMemory(out total, out avail, out load);
            h.TotalBytes = (long)total;
            h.Gpus = DetectGpus();
            bool hasDiscrete = false, hasIntegrated = false;
            foreach (GpuInfo g in h.Gpus)
            {
                if (g.Kind == "discrete") hasDiscrete = true;
                else if (g.Kind == "integrated") hasIntegrated = true;
            }
            h.Hybrid = hasDiscrete && hasIntegrated;
            foreach (GpuInfo g in h.Gpus)
            {
                if (g.Kind == "discrete" && h.GameGpuName == "") h.GameGpuName = g.Name;
            }
            foreach (GpuInfo g in h.Gpus)
            {
                if (g.Kind == "integrated" && h.PowerGpuName == "") h.PowerGpuName = g.Name;
            }
            if (h.GameGpuName == "" && h.Gpus.Count > 0) h.GameGpuName = h.Gpus[0].Name;
            if (h.PowerGpuName == "" && h.Gpus.Count > 1) h.PowerGpuName = h.Gpus[h.Gpus.Count - 1].Name;
            return h;
        }

        private static List<GpuInfo> DetectGpus()
        {
            List<GpuInfo> list = new List<GpuInfo>();
            Dictionary<string, long> vramMap = ReadVramMap();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM, DriverVersion, PNPDeviceID FROM Win32_VideoController");
                foreach (ManagementObject mo in searcher.Get())
                {
                    try
                    {
                        string name = mo["Name"] == null ? "" : Convert.ToString(mo["Name"]).Trim();
                        if (string.IsNullOrEmpty(name)) continue;
                        string low = name.ToLowerInvariant();
                        if (low.IndexOf("basic display") >= 0 || low.IndexOf("remote display") >= 0 || low.IndexOf("virtual display") >= 0) continue;
                        if (!seen.Add(name)) continue;
                        string pnp = mo["PNPDeviceID"] == null ? "" : Convert.ToString(mo["PNPDeviceID"]);
                        string driver = mo["DriverVersion"] == null ? "" : Convert.ToString(mo["DriverVersion"]);
                        long vram = 0;
                        long regVram;
                        if (vramMap.TryGetValue(name, out regVram)) vram = regVram;
                        if (vram <= 0 && mo["AdapterRAM"] != null)
                        {
                            try { vram = Convert.ToInt64(mo["AdapterRAM"]); } catch { vram = 0; }
                        }
                        GpuInfo g = new GpuInfo();
                        g.Name = name;
                        g.DriverVersion = driver;
                        g.VramBytes = vram;
                        g.Vendor = VendorOf(name, pnp);
                        g.VendorLabel = g.Vendor == "nvidia" ? "NVIDIA" : (g.Vendor == "amd" ? "AMD" : (g.Vendor == "intel" ? "Intel" : "Other"));
                        g.Kind = KindOf(name, g.Vendor, vram);
                        g.KindLabel = g.Kind == "integrated" ? "Integrated" : "Dedicated";
                        list.Add(g);
                    }
                    catch { }
                    finally { try { mo.Dispose(); } catch { } }
                }
            }
            catch { }
            list.Sort(delegate(GpuInfo a, GpuInfo b)
            {
                bool ad = a.Kind == "discrete", bd = b.Kind == "discrete";
                if (ad != bd) return ad ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private static string VendorOf(string name, string pnp)
        {
            string p = (pnp ?? "").ToUpperInvariant();
            if (p.IndexOf("VEN_10DE") >= 0) return "nvidia";
            if (p.IndexOf("VEN_1002") >= 0 || p.IndexOf("VEN_1022") >= 0) return "amd";
            if (p.IndexOf("VEN_8086") >= 0) return "intel";
            string n = (name ?? "").ToLowerInvariant();
            if (n.IndexOf("nvidia") >= 0 || n.IndexOf("geforce") >= 0 || n.IndexOf("quadro") >= 0 || n.IndexOf("rtx") >= 0 || n.IndexOf("gtx") >= 0) return "nvidia";
            if (n.IndexOf("radeon") >= 0 || n.IndexOf("amd") >= 0 || n.IndexOf("firepro") >= 0) return "amd";
            if (n.IndexOf("intel") >= 0 || n.IndexOf("iris") >= 0 || n.IndexOf("uhd graphics") >= 0) return "intel";
            return "other";
        }

        private static string KindOf(string name, string vendor, long vramBytes)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (vendor == "nvidia") return "discrete";
            if (vendor == "intel")
            {
                // Arc A/B series and Pro cards are dedicated. UHD, Iris, and plain "Arc Graphics" are integrated.
                if (Regex.IsMatch(n, @"\barc\s+[ab]\d{3}\b") || n.IndexOf("arc pro") >= 0) return "discrete";
                return "integrated";
            }
            if (vendor == "amd")
            {
                if (n.IndexOf("rx ") >= 0 || n.IndexOf("rx7") >= 0 || n.IndexOf("rx9") >= 0 || n.IndexOf("pro w") >= 0 || n.IndexOf("firepro") >= 0) return "discrete";
                if (n.IndexOf("radeon(tm) graphics") >= 0 || n.IndexOf("radeon graphics") >= 0 || n.IndexOf("vega") >= 0) return "integrated";
                if (Regex.IsMatch(n, @"radeon\s+\d{3}\s*m\b")) return "integrated";
                if (vramBytes > 0 && vramBytes <= 1073741824L) return "integrated";
                return "discrete";
            }
            return vramBytes > 0 && vramBytes <= 1073741824L ? "integrated" : "discrete";
        }

        private static Dictionary<string, long> ReadVramMap()
        {
            Dictionary<string, long> map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}", false))
                {
                    if (root == null) return map;
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey k = root.OpenSubKey(sub, false))
                            {
                                if (k == null) continue;
                                string desc = Convert.ToString(k.GetValue("DriverDesc") ?? "").Trim();
                                if (string.IsNullOrEmpty(desc)) continue;
                                object raw = k.GetValue("HardwareInformation.qwMemorySize");
                                if (raw == null) raw = k.GetValue("HardwareInformation.MemorySize");
                                long bytes = 0;
                                if (raw is long) bytes = (long)raw;
                                else if (raw is ulong) bytes = (long)(ulong)raw;
                                else if (raw is int) bytes = (uint)(int)raw;
                                else if (raw is byte[])
                                {
                                    byte[] b = (byte[])raw;
                                    if (b.Length >= 8) bytes = BitConverter.ToInt64(b, 0);
                                    else if (b.Length >= 4) bytes = BitConverter.ToUInt32(b, 0);
                                }
                                if (bytes > 0 && !map.ContainsKey(desc)) map[desc] = bytes;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return map;
        }
    }

    // ============================================================== Windows per-app GPU preference

    internal static class GpuPreferenceStore
    {
        private const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";

        /// <summary>Returns "high", "power", "default", or "none" when there is no executable path.</summary>
        public static string Get(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return "none";
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath, false))
                {
                    if (k == null) return "default";
                    object v = k.GetValue(exePath);
                    string s = v == null ? "" : Convert.ToString(v) ?? "";
                    if (s.IndexOf("GpuPreference=2", StringComparison.OrdinalIgnoreCase) >= 0) return "high";
                    if (s.IndexOf("GpuPreference=1", StringComparison.OrdinalIgnoreCase) >= 0) return "power";
                    return "default";
                }
            }
            catch { return "default"; }
        }

        /// <summary>Writes the same value that Settings > System > Display > Graphics uses for a desktop app.</summary>
        public static bool Set(string exePath, string state)
        {
            if (string.IsNullOrEmpty(exePath)) return false;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    if (k == null) return false;
                    object raw = k.GetValue(exePath);
                    string existing = raw == null ? "" : (Convert.ToString(raw) ?? "");
                    List<string> parts = new List<string>();
                    foreach (string part in existing.Split(';'))
                    {
                        string p = part.Trim();
                        if (p.Length == 0) continue;
                        if (p.StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase)) continue;
                        parts.Add(p);
                    }
                    bool isDefault = state == "default" || state == "none" || string.IsNullOrEmpty(state);
                    if (!isDefault) parts.Add(state == "power" ? "GpuPreference=1" : "GpuPreference=2");
                    if (parts.Count == 0)
                    {
                        k.DeleteValue(exePath, false);
                        return true;
                    }
                    k.SetValue(exePath, string.Join(";", parts.ToArray()) + ";", RegistryValueKind.String);
                    return true;
                }
            }
            catch { return false; }
        }
    }

    internal static class GameModeStore
    {
        private const string KeyPath = @"Software\Microsoft\GameBar";

        public static bool IsOn()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath, false))
                {
                    if (k == null) return true; // Windows turns Game Mode on by default.
                    object v = k.GetValue("AutoGameModeEnabled");
                    if (v == null) return true;
                    try { return Convert.ToInt32(v) != 0; } catch { return true; }
                }
            }
            catch { return true; }
        }

        public static bool Enable()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    if (k == null) return false;
                    k.SetValue("AutoGameModeEnabled", 1, RegistryValueKind.DWord);
                    return true;
                }
            }
            catch { return false; }
        }

        /// <summary>Used only to undo a Game Mode change that a Headroom profile made.</summary>
        public static bool Disable()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    if (k == null) return false;
                    k.SetValue("AutoGameModeEnabled", 0, RegistryValueKind.DWord);
                    return true;
                }
            }
            catch { return false; }
        }
    }

    // ============================================================== Temp file cleaner

    internal sealed class TempLocationStat
    {
        public string Label = "";
        public string Path = "";
        public long Bytes = 0;
        public int Files = 0;
    }

    internal sealed class TempScanResult
    {
        public int AgeHours = 72;
        public long TotalBytes = 0;
        public int Files = 0;
        public List<TempLocationStat> Locations = new List<TempLocationStat>();
        public long ScannedAtMs = 0;
        public bool Partial = false;
    }

    internal sealed class TempCleanSummary
    {
        public int AgeHours = 72;
        public long FreedBytes = 0;
        public int Removed = 0;
        public int Skipped = 0;
    }

    internal static class TempCleaner
    {
        private sealed class Target
        {
            public string Label = "";
            public string Path = "";
        }

        private static List<Target> Targets()
        {
            List<Target> list = new List<Target>();
            AddTarget(list, "User temp", SafeTempPath());
            AddTarget(list, "Windows temp", SafeSpecialPath(Environment.SpecialFolder.Windows, "Temp"));
            AddTarget(list, "Crash dumps", SafeLocalPath("CrashDumps"));
            return list;
        }

        private static string SafeTempPath()
        {
            try { return Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\'); } catch { return ""; }
        }

        private static string SafeSpecialPath(Environment.SpecialFolder folder, string child)
        {
            try
            {
                string root = Environment.GetFolderPath(folder);
                if (string.IsNullOrEmpty(root)) return "";
                return Path.GetFullPath(Path.Combine(root, child)).TrimEnd('\\');
            }
            catch { return ""; }
        }

        private static string SafeLocalPath(string child)
        {
            try
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(root)) return "";
                return Path.GetFullPath(Path.Combine(root, child)).TrimEnd('\\');
            }
            catch { return ""; }
        }

        private static void AddTarget(List<Target> list, string label, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            string p = path.TrimEnd('\\');
            if (p.Length < 4) return; // Never allow a drive root or bare folder.
            string root = "";
            try { root = Path.GetPathRoot(p) ?? ""; } catch { }
            if (p.Equals(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            foreach (Target t in list) { if (t.Path.Equals(p, StringComparison.OrdinalIgnoreCase)) return; }
            Target target = new Target();
            target.Label = label; target.Path = p;
            list.Add(target);
        }

        public static TempScanResult Scan(int ageHours, int budgetMs)
        {
            if (ageHours < 1) ageHours = 1;
            TempScanResult result = new TempScanResult();
            result.AgeHours = ageHours;
            result.ScannedAtMs = ProcessEngine.NowMs();
            DateTime cutoff = DateTime.UtcNow.AddHours(-ageHours);
            Stopwatch watch = Stopwatch.StartNew();
            foreach (Target target in Targets())
            {
                if (!Directory.Exists(target.Path)) continue;
                TempLocationStat stat = new TempLocationStat();
                stat.Label = target.Label; stat.Path = target.Path;
                bool timedOut = false;
                int left = budgetMs - (int)watch.ElapsedMilliseconds;
                if (left < 150) { result.Partial = true; continue; }
                Walk(target.Path, cutoff, false, left, stat, null, ref timedOut);
                if (timedOut) result.Partial = true;
                result.Locations.Add(stat);
                result.TotalBytes += stat.Bytes;
                result.Files += stat.Files;
            }
            return result;
        }

        public static TempCleanSummary Clean(int ageHours, int budgetMs)
        {
            if (ageHours < 1) ageHours = 1;
            TempCleanSummary summary = new TempCleanSummary();
            summary.AgeHours = ageHours;
            DateTime cutoff = DateTime.UtcNow.AddHours(-ageHours);
            Stopwatch watch = Stopwatch.StartNew();
            foreach (Target target in Targets())
            {
                if (!Directory.Exists(target.Path)) continue;
                TempLocationStat stat = new TempLocationStat();
                stat.Label = target.Label; stat.Path = target.Path;
                bool timedOut = false;
                int left = budgetMs - (int)watch.ElapsedMilliseconds;
                if (left < 150) break;
                Walk(target.Path, cutoff, true, left, stat, summary, ref timedOut);
                try { RemoveEmptyDirs(target.Path); } catch { }
            }
            return summary;
        }

        private static void Walk(string root, DateTime cutoff, bool delete, int budgetMs, TempLocationStat stat, TempCleanSummary clean, ref bool timedOut)
        {
            Stopwatch watch = Stopwatch.StartNew();
            Stack<string> dirs = new Stack<string>();
            dirs.Push(root);
            int visited = 0;
            while (dirs.Count > 0)
            {
                if (watch.ElapsedMilliseconds > budgetMs || visited > 40000) { timedOut = true; break; }
                string dir = dirs.Pop();
                string[] files;
                try { files = Directory.GetFiles(dir); } catch { files = new string[0]; }
                for (int i = 0; i < files.Length; i++)
                {
                    string file = files[i];
                    visited++;
                    try
                    {
                        FileInfo fi = new FileInfo(file);
                        FileAttributes attrs = fi.Attributes;
                        if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                        if (fi.LastWriteTimeUtc >= cutoff) continue;
                        if (!delete)
                        {
                            stat.Bytes += fi.Length;
                            stat.Files++;
                        }
                        else
                        {
                            if ((attrs & FileAttributes.ReadOnly) != 0) { clean.Skipped++; continue; }
                            long len = fi.Length;
                            try
                            {
                                File.Delete(file);
                                stat.Bytes += len; stat.Files++;
                                clean.FreedBytes += len; clean.Removed++;
                            }
                            catch { clean.Skipped++; }
                        }
                    }
                    catch { if (delete) clean.Skipped++; }
                }
                string[] subdirs;
                try { subdirs = Directory.GetDirectories(dir); } catch { subdirs = new string[0]; }
                for (int i = 0; i < subdirs.Length; i++)
                {
                    try
                    {
                        FileAttributes a = File.GetAttributes(subdirs[i]);
                        if ((a & FileAttributes.ReparsePoint) != 0) continue;
                        dirs.Push(subdirs[i]);
                    }
                    catch { }
                }
            }
        }

        private static void RemoveEmptyDirs(string root)
        {
            if (!Directory.Exists(root)) return;
            List<string> all = new List<string>();
            try
            {
                Stack<string> dirs = new Stack<string>();
                dirs.Push(root);
                int guard = 0;
                while (dirs.Count > 0 && guard++ < 5000)
                {
                    string dir = dirs.Pop();
                    string[] subs;
                    try { subs = Directory.GetDirectories(dir); } catch { subs = new string[0]; }
                    for (int i = 0; i < subs.Length; i++)
                    {
                        try
                        {
                            FileAttributes a = File.GetAttributes(subs[i]);
                            if ((a & FileAttributes.ReparsePoint) != 0) continue;
                            all.Add(subs[i]);
                            dirs.Push(subs[i]);
                        }
                        catch { }
                    }
                }
            }
            catch { return; }
            all.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
            foreach (string dir in all)
            {
                try
                {
                    if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir, false);
                }
                catch { }
            }
        }
    }

    // ============================================================== Performance center

    internal sealed class ProfileApplyResult
    {
        public string ProfileId = "standard";
        public bool GpuApplied = false;
        public string GpuName = "";
        public string GameName = "";
        public bool GameMode = false;
        public bool CleanRan = false;
        public long CleanedBytes = 0;
        public int Removed = 0;
        public int Skipped = 0;
        public int TempAgeHours = 72;
        public string Summary = "";
    }

    internal sealed class PerformanceCenter
    {
        private readonly object _lock = new object();
        private readonly object _cleanGate = new object();
        private HardwareInfo _hardware = new HardwareInfo();
        private TempScanResult _tempCache = null;
        private DateTime _tempCacheUtc = DateTime.MinValue;
        private readonly ConfigStore _store;

        public PerformanceCenter(ConfigStore store)
        {
            _store = store;
            try { _hardware = HardwareDetector.Detect(); } catch (Exception ex) { _store.Log("Hardware detection failed: " + ex.Message); }
        }

        public HardwareInfo Hardware
        {
            get { lock (_lock) { return _hardware; } }
        }

        public void RefreshHardware()
        {
            try
            {
                HardwareInfo h = HardwareDetector.Detect();
                lock (_lock) { _hardware = h; }
            }
            catch (Exception ex) { _store.Log("Hardware refresh failed: " + ex.Message); }
        }

        public void InvalidateTempCache()
        {
            lock (_lock) { _tempCache = null; _tempCacheUtc = DateTime.MinValue; }
        }

        public TempScanResult ScanTemp(int ageHours, bool useCache)
        {
            lock (_lock)
            {
                if (useCache && _tempCache != null && _tempCache.AgeHours == ageHours && (DateTime.UtcNow - _tempCacheUtc).TotalSeconds < 45)
                    return _tempCache;
            }
            TempScanResult result = TempCleaner.Scan(ageHours, 2800);
            lock (_lock) { _tempCache = result; _tempCacheUtc = DateTime.UtcNow; }
            return result;
        }

        public TempCleanSummary CleanTemp(int ageHours, int budgetMs)
        {
            lock (_cleanGate)
            {
                TempCleanSummary s = TempCleaner.Clean(ageHours, budgetMs);
                InvalidateTempCache();
                return s;
            }
        }

        /// <summary>Runs a temp clean on a worker thread so the window never waits for file deletes. <paramref name="done"/> gets a summary (never null) and may run on a worker thread.</summary>
        public void CleanTempInBackground(int ageHours, int budgetMs, Action<TempCleanSummary> done)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                TempCleanSummary s = null;
                try { s = CleanTemp(ageHours, budgetMs); }
                catch (Exception ex) { try { _store.Log("Background temp clean failed: " + ex.Message); } catch { } }
                if (s == null) { s = new TempCleanSummary(); s.AgeHours = ageHours; }
                if (done != null) { try { done(s); } catch { } }
            });
        }

        // ---------------------------------------------------------- GPU preference for games

        public static List<string> GameExePaths(GameInfo game)
        {
            List<string> paths = new List<string>();
            if (game == null) return paths;
            AddExePath(paths, game.ExePath);
            if (game.LaunchKind == "exe") AddExePath(paths, game.LaunchTarget);
            return paths;
        }

        private static void AddExePath(List<string> paths, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
            string full;
            try { full = Path.GetFullPath(path); } catch { return; }
            foreach (string p in paths) { if (p.Equals(full, StringComparison.OrdinalIgnoreCase)) return; }
            paths.Add(full);
        }

        public static bool SetGameGpuPreference(GameInfo game, string state)
        {
            List<string> paths = GameExePaths(game);
            if (paths.Count == 0) return false;
            bool any = false;
            foreach (string p in paths) { if (GpuPreferenceStore.Set(p, state)) any = true; }
            return any;
        }

        public static string GetGameGpuPreference(GameInfo game)
        {
            List<string> paths = GameExePaths(game);
            if (paths.Count == 0) return "none";
            bool high = false, power = false;
            foreach (string p in paths)
            {
                string s = GpuPreferenceStore.Get(p);
                if (s == "high") high = true;
                else if (s == "power") power = true;
            }
            if (high) return "high";
            if (power) return "power";
            return "default";
        }

        // ---------------------------------------------------------- Profile actions

        public ProfileApplyResult ApplyProfile(ProfileDef def, GameInfo game)
        {
            ProfileApplyResult r = new ProfileApplyResult();
            r.ProfileId = def.Id;
            r.TempAgeHours = def.TempAgeHours;
            if (game != null) r.GameName = game.Name;
            if (def.GpuHighPerf && game != null)
            {
                List<string> paths = GameExePaths(game);
                bool dirty = false;
                foreach (string p in paths)
                {
                    if (GpuPreferenceStore.Get(p) == "high") continue;
                    if (!_store.Config.ProfileGpuPrefPaths.Contains(p)) { _store.Config.ProfileGpuPrefPaths.Add(p); dirty = true; }
                }
                if (dirty) _store.Save();
                r.GpuApplied = SetGameGpuPreference(game, "high");
                HardwareInfo h = Hardware;
                r.GpuName = h.GameGpuName;
            }
            if (def.GameMode)
            {
                if (!GameModeStore.IsOn() && !_store.Config.ProfileGameModeChanged)
                {
                    _store.Config.ProfileGameModeChanged = true;
                    _store.Save();
                }
                r.GameMode = GameModeStore.Enable();
            }
            if (!def.GpuHighPerf && !def.GameMode) RevertProfileGraphics();
            r.Summary = SummaryText(r, def, false);
            return r;
        }

        /// <summary>Undoes graphics and Game Mode changes made by a profile, leaving the user's own settings alone.</summary>
        private void RevertProfileGraphics()
        {
            bool dirty = false;
            List<string> paths = _store.Config.ProfileGpuPrefPaths;
            if (paths.Count > 0)
            {
                foreach (string p in paths)
                {
                    if (GpuPreferenceStore.Get(p) == "high") GpuPreferenceStore.Set(p, "default");
                }
                paths.Clear();
                dirty = true;
            }
            if (_store.Config.ProfileGameModeChanged)
            {
                GameModeStore.Disable();
                _store.Config.ProfileGameModeChanged = false;
                dirty = true;
            }
            if (dirty) _store.Save();
        }

        public ProfileApplyResult Optimize(ProfileDef def, GameInfo game)
        {
            ProfileApplyResult r = ApplyProfile(def, game);
            TempCleanSummary c = CleanTemp(def.TempAgeHours, 7000);
            return FinishOptimize(r, def, c);
        }

        /// <summary>Adds a completed temp clean to a profile apply result. Call on the UI thread with the config lock held.</summary>
        public ProfileApplyResult FinishOptimize(ProfileApplyResult r, ProfileDef def, TempCleanSummary c)
        {
            if (c == null) { c = new TempCleanSummary(); c.AgeHours = def.TempAgeHours; }
            r.CleanRan = true;
            r.CleanedBytes = c.FreedBytes; r.Removed = c.Removed; r.Skipped = c.Skipped;
            r.Summary = SummaryText(r, def, true);
            return r;
        }

        /// <summary>Process names that can belong to a game (used for the priority boost and the in-game overlay).</summary>
        public static List<string> GameProcessNames(GameInfo game)
        {
            List<string> names = new List<string>();
            if (game == null) return names;
            if (game.LaunchKind == "exe")
            {
                string n1 = SafeBaseName(game.LaunchTarget);
                if (n1 != "") names.Add(n1);
            }
            string n2 = SafeBaseName(game.ExePath);
            if (n2 != "" && !names.Contains(n2)) names.Add(n2);
            return names;
        }

        /// <summary>Raise the running game process priority when the profile asks for it. Best effort.</summary>
        public static bool BoostGameProcess(GameInfo game)
        {
            List<string> names = GameProcessNames(game);
            if (names.Count == 0) return false;
            bool boosted = false;
            for (int attempt = 0; attempt < 14; attempt++)
            {
                foreach (string name in names)
                {
                    try
                    {
                        Process[] procs = Process.GetProcessesByName(name);
                        foreach (Process p in procs)
                        {
                            try
                            {
                                if (p.PriorityClass != ProcessPriorityClass.High)
                                {
                                    p.PriorityClass = ProcessPriorityClass.High;
                                    boosted = true;
                                }
                            }
                            catch { }
                            finally { try { p.Dispose(); } catch { } }
                        }
                    }
                    catch { }
                }
                if (boosted) break;
                try { System.Threading.Thread.Sleep(180); } catch { }
            }
            return boosted;
        }

        private static string SafeBaseName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try
            {
                if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return "";
                return Path.GetFileNameWithoutExtension(path) ?? "";
            }
            catch { return ""; }
        }

        public static string FormatSize(long bytes)
        {
            const long MB = 1024L * 1024L;
            const long GB = 1024L * MB;
            if (bytes >= GB) return (bytes / (double)GB).ToString("0.0") + " GB";
            if (bytes >= MB) return (bytes / (double)MB).ToString("0") + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " KB";
            return bytes + " bytes";
        }

        private static string SummaryText(ProfileApplyResult r, ProfileDef def, bool includeClean)
        {
            List<string> parts = new List<string>();
            if (r.GpuApplied)
                parts.Add((string.IsNullOrEmpty(r.GameName) ? "Your game" : r.GameName) + " set to use " + (string.IsNullOrEmpty(r.GpuName) ? "the high-performance GPU" : r.GpuName));
            if (r.GameMode) parts.Add("Windows Game Mode on");
            if (includeClean)
            {
                if (r.CleanedBytes > 0) parts.Add("cleaned " + FormatSize(r.CleanedBytes) + " of temp files");
                else parts.Add("temp files were already clean");
            }
            if (parts.Count == 0) return def.Tagline;
            string text = parts[0];
            for (int i = 1; i < parts.Count; i++) text += ", " + parts[i];
            return Char.ToUpperInvariant(text[0]) + text.Substring(1) + ".";
        }

        // ---------------------------------------------------------- Snapshot JSON

        public static JObj ProfileToJson(ProfileDef def)
        {
            return new JObj()
                .Set("id", def.Id).Set("name", def.Name).Set("tagline", def.Tagline).Set("icon", def.Icon)
                .Set("goalPercent", def.GoalPercent).Set("gpuHighPerf", def.GpuHighPerf).Set("gameMode", def.GameMode)
                .Set("boostGame", def.BoostGame).Set("keepWorkApps", def.KeepWorkApps)
                .Set("tempAgeHours", def.TempAgeHours).Set("autoCleanBeforePlay", def.AutoCleanBeforePlay)
                .Set("tempCleanLabel", def.TempCleanLabel);
        }

        public JObj HardwareToJson()
        {
            HardwareInfo h = Hardware;
            ulong total, avail; int load;
            SignatureInspector.ReadSystemMemory(out total, out avail, out load);
            List<object> gpus = new List<object>();
            foreach (GpuInfo g in h.Gpus)
            {
                gpus.Add(new JObj().Set("name", g.Name).Set("vendor", g.Vendor).Set("vendorLabel", g.VendorLabel)
                    .Set("kind", g.Kind).Set("kindLabel", g.KindLabel).Set("vramBytes", g.VramBytes)
                    .Set("driverVersion", g.DriverVersion));
            }
            return new JObj()
                .Set("cpuName", h.CpuName).Set("cores", h.Cores)
                .Set("totalBytes", (long)total).Set("availableBytes", (long)avail)
                .Set("gpus", gpus).Set("hybrid", h.Hybrid)
                .Set("gameGpuName", h.GameGpuName).Set("powerGpuName", h.PowerGpuName);
        }

        public static JObj GpuPrefToJson(GameInfo game)
        {
            List<string> paths = GameExePaths(game);
            return new JObj()
                .Set("gameId", game != null ? game.Id : "")
                .Set("gameName", game != null ? game.Name : "")
                .Set("exePath", paths.Count > 0 ? paths[0] : "")
                .Set("supported", paths.Count > 0)
                .Set("state", GetGameGpuPreference(game));
        }

        public static JObj TempScanToJson(TempScanResult r)
        {
            List<object> locs = new List<object>();
            foreach (TempLocationStat l in r.Locations)
                locs.Add(new JObj().Set("label", l.Label).Set("path", l.Path).Set("bytes", l.Bytes).Set("files", l.Files));
            return new JObj()
                .Set("ageHours", r.AgeHours).Set("totalBytes", r.TotalBytes).Set("files", r.Files)
                .Set("locations", locs).Set("scannedAtMs", r.ScannedAtMs).Set("partial", r.Partial);
        }

        public static JObj ApplyResultToJson(ProfileApplyResult r)
        {
            return new JObj()
                .Set("profileId", r.ProfileId).Set("gpuApplied", r.GpuApplied).Set("gpuName", r.GpuName)
                .Set("gameName", r.GameName).Set("gameMode", r.GameMode).Set("cleanedBytes", r.CleanedBytes)
                .Set("removed", r.Removed).Set("skipped", r.Skipped).Set("tempAgeHours", r.TempAgeHours)
                .Set("summary", r.Summary);
        }
    }
}

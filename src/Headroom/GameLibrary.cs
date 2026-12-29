using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Headroom
{
    internal sealed class GameInfo
    {
        public string Id = "";
        public string Name = "";
        public string Source = "custom";
        public string InstallDir = "";
        public string ExePath = "";
        public string LaunchTarget = "";
        public string LaunchArgs = "";
        public string WorkingDir = "";
        public string LaunchKind = "exe";
        public bool IsCustom = false;
        public bool Running = false;
        public string ArtSource = "";
        public string ArtUrl = "";
        public string ArtAccent = "";
    }

    internal sealed class GameLibrary
    {
        private readonly ConfigStore _store;
        private List<GameInfo> _games = new List<GameInfo>();
        private DateTime _lastDetectUtc = DateTime.MinValue;
        private readonly object _lock = new object();

        public GameLibrary(ConfigStore store)
        {
            _store = store;
        }

        public void EnsureDetected(bool force)
        {
            lock (_lock)
            {
                if (!force && (DateTime.UtcNow - _lastDetectUtc).TotalSeconds < 45) return;
                List<GameInfo> list = new List<GameInfo>();
                HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try { DetectSteam(list, ids); } catch (Exception ex) { _store.Log("Steam detection failed: " + ex.Message); }
                try { DetectEpic(list, ids); } catch (Exception ex) { _store.Log("Epic detection failed: " + ex.Message); }
                try { DetectOverwatch(list, ids); } catch (Exception ex) { _store.Log("Overwatch detection failed: " + ex.Message); }
                foreach (CustomGameConfig c in _store.Config.CustomGames)
                {
                    if (string.IsNullOrEmpty(c.ExePath) || !File.Exists(c.ExePath)) continue;
                    if (ids.Contains(c.Id)) continue;
                    GameInfo g = new GameInfo();
                    g.Id = c.Id;
                    g.Name = string.IsNullOrEmpty(c.Name) ? CleanGameName(Path.GetFileNameWithoutExtension(c.ExePath)) : c.Name;
                    g.Source = "custom";
                    g.ExePath = c.ExePath;
                    g.InstallDir = string.IsNullOrEmpty(c.InstallDir) ? SafeDir(c.ExePath) : c.InstallDir;
                        g.LaunchTarget = c.ExePath;
                    g.LaunchKind = "exe";
                    g.IsCustom = true;
                    list.Add(g);
                    ids.Add(g.Id);
                }
                list.Sort(delegate(GameInfo a, GameInfo b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
                foreach (GameInfo g in list) ApplyArt(g);
                _games = list;
                _lastDetectUtc = DateTime.UtcNow;
            }
        }

        public List<GameInfo> Snapshot()
        {
            lock (_lock) { return new List<GameInfo>(_games); }
        }

        public GameInfo Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            lock (_lock)
            {
                foreach (GameInfo g in _games) { if (g.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) return g; }
            }
            return null;
        }

        private static string SafeDir(string file)
        {
            try { return Path.GetDirectoryName(file) ?? ""; } catch { return ""; }
        }

        private static string CleanGameName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Game";
            name = name.Replace('_', ' ').Trim();
            if (name.Length == 0) return "Game";
            return name;
        }

        private static void DetectSteam(List<GameInfo> list, HashSet<string> ids)
        {
            string steamPath = RegistryHelp.ReadString(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath");
            if (string.IsNullOrEmpty(steamPath)) steamPath = RegistryHelp.ReadString(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
            if (string.IsNullOrEmpty(steamPath)) steamPath = RegistryHelp.ReadString(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath");
            if (string.IsNullOrEmpty(steamPath) || !Directory.Exists(steamPath)) return;
            steamPath = Path.GetFullPath(steamPath.Replace('/', '\\'));

            List<string> libraries = new List<string>();
            AddUniqueDir(libraries, steamPath);
            string vdf = Path.Combine(steamPath, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                try
                {
                    string text = File.ReadAllText(vdf);
                    MatchCollection mc = Regex.Matches(text, "\"path\"\\s+\"((?:\\\\.|[^\"])*)\"", RegexOptions.IgnoreCase);
                    foreach (Match m in mc)
                    {
                        string p = m.Groups[1].Value.Replace("\\\\", "\\");
                        if (!string.IsNullOrEmpty(p)) AddUniqueDir(libraries, p);
                    }
                    // Older Steam library format: "1"  "D:\\SteamLibrary"
                    MatchCollection legacy = Regex.Matches(text, "\"\\d+\"\\s+\"([A-Za-z]:\\\\[^\"]+)\"");
                    foreach (Match m in legacy)
                    {
                        AddUniqueDir(libraries, m.Groups[1].Value.Replace("\\\\", "\\"));
                    }
                }
                catch { }
            }

            HashSet<string> skipIds = new HashSet<string>(new string[] { "228980", "1070560", "1391110", "1628350", "1493710", "2180100", "2805730", "250820", "1826330" });
            foreach (string lib in libraries)
            {
                string apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                string[] manifests;
                try { manifests = Directory.GetFiles(apps, "appmanifest_*.acf"); } catch { continue; }
                foreach (string manifest in manifests)
                {
                    try
                    {
                        string text = File.ReadAllText(manifest);
                        Dictionary<string, string> kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        MatchCollection mc = Regex.Matches(text, "\"([^\"]+)\"\\s+\"([^\"]*)\"");
                        foreach (Match m in mc)
                        {
                            if (!kv.ContainsKey(m.Groups[1].Value)) kv[m.Groups[1].Value] = m.Groups[2].Value.Replace("\\\\", "\\");
                        }
                        string appId, name, installDirName;
                        if (!kv.TryGetValue("appid", out appId)) continue;
                        if (skipIds.Contains(appId)) continue;
                        if (!kv.TryGetValue("name", out name) || string.IsNullOrWhiteSpace(name)) continue;
                        if (!kv.TryGetValue("installdir", out installDirName)) continue;
                        if (name.StartsWith("Proton", StringComparison.OrdinalIgnoreCase) ||
                            name.IndexOf("Steam Linux Runtime", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            name.IndexOf("SteamVR", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        string installDir = Path.Combine(apps, "common", installDirName);
                        if (!Directory.Exists(installDir)) continue;
                        string id = "steam:" + appId;
                        if (ids.Contains(id)) continue;
                        GameInfo g = new GameInfo();
                        g.Id = id;
                        g.Name = CleanGameName(name);
                        g.Source = "steam";
                        g.InstallDir = installDir;
                        string guessedExe = GuessGameExe(installDir, name);
                        g.ExePath = guessedExe;
                        g.LaunchTarget = "steam://rungameid/" + appId;
                        g.LaunchKind = "uri";
                        g.IsCustom = false;
                        g.ArtSource = FindSteamArt(steamPath, appId);
                        if (string.IsNullOrEmpty(g.ArtSource)) g.ArtSource = guessedExe;
                        list.Add(g);
                        ids.Add(id);
                    }
                    catch { }
                }
            }
        }

        private static string FindSteamArt(string steamPath, string appId)
        {
            try
            {
                string cache = Path.Combine(steamPath, "appcache", "librarycache");
                string[] names = new string[] { appId + "_icon.jpg", appId + "_icon.png", appId + "_logo.png" };
                foreach (string n in names)
                {
                    string p = Path.Combine(cache, n);
                    if (File.Exists(p)) return p;
                }
            }
            catch { }
            return "";
        }

        private static string NormalizeArtName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");
        }

        private static string GuessGameExe(string installDir, string gameName)
        {
            try
            {
                if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) return "";
                string[] files = Directory.GetFiles(installDir, "*.exe", SearchOption.TopDirectoryOnly);
                string wanted = NormalizeArtName(gameName);
                string best = ""; long bestSize = -1; int usable = 0;
                foreach (string f in files)
                {
                    if (IsHelperExe(f)) continue;
                    string have = NormalizeArtName(Path.GetFileNameWithoutExtension(f));
                    if (wanted.Length >= 3 && have.Length >= 3 && (have.IndexOf(wanted, StringComparison.Ordinal) >= 0 || wanted.IndexOf(have, StringComparison.Ordinal) >= 0)) return f;
                    long size = 0;
                    try { size = new FileInfo(f).Length; } catch { }
                    if (size > bestSize) { bestSize = size; best = f; }
                    usable++;
                }
                return usable == 1 ? best : "";
            }
            catch { return ""; }
        }

        private void ApplyArt(GameInfo g)
        {
            if (g == null) return;
            try
            {
                GameArtResult art = GameArt.Ensure(g, _store.DataDir);
                g.ArtUrl = art.Url ?? "";
                g.ArtAccent = art.Accent ?? "";
            }
            catch { }
        }

        private static void AddUniqueDir(List<string> list, string dir)
        {
            try
            {
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                foreach (string d in list) { if (d.Equals(full, StringComparison.OrdinalIgnoreCase)) return; }
                list.Add(full);
            }
            catch { }
        }

        private static void DetectEpic(List<GameInfo> list, HashSet<string> ids)
        {
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string manifests = Path.Combine(programData, @"Epic\EpicGamesLauncher\Data\Manifests");
            if (!Directory.Exists(manifests)) return;
            string[] files;
            try { files = Directory.GetFiles(manifests, "*.item"); } catch { return; }
            foreach (string file in files)
            {
                try
                {
                    Dictionary<string, object> d = JsonUtil.DeserializeDict(File.ReadAllText(file));
                    string displayName = JsonUtil.Str(d, "DisplayName", "");
                    string installLocation = JsonUtil.Str(d, "InstallLocation", "");
                    string launchExe = JsonUtil.Str(d, "LaunchExecutable", "");
                    string appName = JsonUtil.Str(d, "AppName", "");
                    bool incomplete = JsonUtil.Bool(d, "bIsIncompleteInstall", false);
                    if (incomplete || string.IsNullOrEmpty(displayName) || string.IsNullOrEmpty(appName)) continue;
                    if (string.IsNullOrEmpty(installLocation) || !Directory.Exists(installLocation)) continue;
                    if (string.IsNullOrEmpty(launchExe)) continue;
                    string exeFull = Path.Combine(installLocation, launchExe.Replace('/', '\\'));
                    if (!File.Exists(exeFull)) continue;
                    string id = "epic:" + appName;
                    if (ids.Contains(id)) continue;
                    GameInfo g = new GameInfo();
                    g.Id = id;
                    g.Name = CleanGameName(displayName);
                    g.Source = "epic";
                    g.InstallDir = Path.GetFullPath(installLocation);
                    g.ExePath = Path.GetFullPath(exeFull);
                    g.LaunchTarget = "com.epicgames.launcher://apps/" + Uri.EscapeDataString(appName) + "?action=launch&silent=true";
                    g.LaunchKind = "uri";
                    g.IsCustom = false;
                    list.Add(g);
                    ids.Add(id);
                }
                catch { }
            }
        }

        private static void DetectOverwatch(List<GameInfo> list, HashSet<string> ids)
        {
            foreach (string dir in FindOverwatchDirs())
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                string launcher = Path.Combine(dir, "Overwatch Launcher.exe");
                string gameExe = Path.Combine(dir, "_retail_", "Overwatch.exe");
                if (!File.Exists(launcher) || !File.Exists(gameExe)) continue;
                string id = "battlenet:pro";
                if (ids.Contains(id)) return;
                string fullDir = Path.GetFullPath(dir).TrimEnd('\\');
                GameInfo g = new GameInfo();
                g.Id = id;
                g.Name = "Overwatch";
                g.Source = "battlenet";
                g.InstallDir = fullDir;
                g.ExePath = Path.GetFullPath(gameExe);
                g.LaunchTarget = Path.GetFullPath(launcher);
                g.LaunchArgs = "--productcode=pro";
                g.WorkingDir = fullDir;
                g.LaunchKind = "exe";
                g.IsCustom = false;
                list.Add(g);
                ids.Add(id);
                return;
            }
        }

        private static List<string> FindOverwatchDirs()
        {
            List<string> dirs = new List<string>();
            try
            {
                string x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                if (!string.IsNullOrEmpty(x86)) AddUniqueDir(dirs, Path.Combine(x86, "Overwatch"));
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                if (!string.IsNullOrEmpty(pf)) AddUniqueDir(dirs, Path.Combine(pf, "Overwatch"));
            }
            catch { }
            // Battle.net Agent stores each installed game folder in a small product database.
            // Read the paths so an Overwatch install on another drive is found too.
            try
            {
                string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string db = Path.Combine(common, "Battle.net", "Agent", "product.db");
                if (File.Exists(db))
                {
                    string text = Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(db));
                    foreach (Match m in Regex.Matches(text, @"[A-Za-z]:[\\/][\x20-\x7E]{3,200}"))
                    {
                        string p = m.Value.Replace('/', '\\').Trim();
                        int cut = p.IndexOfAny(new char[] { '"', '|', '<', '>', '*' });
                        if (cut >= 0) p = p.Substring(0, cut);
                        p = p.TrimEnd('\\', ' ');
                        if (!p.EndsWith("\\Overwatch", StringComparison.OrdinalIgnoreCase)) continue;
                        AddUniqueDir(dirs, p);
                    }
                }
            }
            catch { }
            return dirs;
        }

        public GameInfo AddCustom(string exePath, out bool added, out string message)
        {
            added = false;
            message = "";
            if (string.IsNullOrEmpty(exePath)) throw new ApiException("invalid_path", "Choose a game program first.");
            string full;
            try { full = Path.GetFullPath(exePath); } catch { throw new ApiException("invalid_path", "That path is not valid."); }
            if (!File.Exists(full)) throw new ApiException("not_found", "That file no longer exists.");
            if (!Path.GetExtension(full).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                throw new ApiException("invalid_type", "Choose a game's .exe file.");
            EnsureDetected(false);
            lock (_lock)
            {
                foreach (GameInfo g in _games)
                {
                    bool sameExe = !string.IsNullOrEmpty(g.ExePath) && g.ExePath.Equals(full, StringComparison.OrdinalIgnoreCase);
                    bool sameLauncher = g.LaunchKind == "exe" && !string.IsNullOrEmpty(g.LaunchTarget) && g.LaunchTarget.Equals(full, StringComparison.OrdinalIgnoreCase);
                    bool insideGame = !g.IsCustom && !string.IsNullOrEmpty(g.InstallDir) && Rules.IsUnderDirectory(full, g.InstallDir);
                    if (sameExe || sameLauncher || insideGame)
                    {
                        message = g.Name + " is already in your library.";
                        return g;
                    }
                }
            }
            string id = "custom:" + ShortHash(full.ToLowerInvariant());
            string name = GameNameFromExe(full);
            CustomGameConfig cfg = new CustomGameConfig();
            cfg.Id = id;
            cfg.Name = name;
            cfg.ExePath = full;
            cfg.InstallDir = SafeDir(full);
            cfg.AddedAtMs = NowMs();
            _store.Config.CustomGames.Add(cfg);
            _store.Save();

            GameInfo info = new GameInfo();
            info.Id = id;
            info.Name = name;
            info.Source = "custom";
            info.ExePath = full;
            info.InstallDir = cfg.InstallDir;
            info.LaunchTarget = full;
            info.LaunchKind = "exe";
            info.IsCustom = true;
            ApplyArt(info);
            lock (_lock)
            {
                _games.Add(info);
                _games.Sort(delegate(GameInfo a, GameInfo b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            }
            added = true;
            message = name + " added to your library.";
            return info;
        }

        public void RemoveCustom(string id)
        {
            CustomGameConfig found = null;
            foreach (CustomGameConfig c in _store.Config.CustomGames) { if (c.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) { found = c; break; } }
            if (found == null) throw new ApiException("not_custom", "Only games you added yourself can be removed.");
            _store.Config.CustomGames.Remove(found);
            _store.Save();
            lock (_lock) { _games.RemoveAll(delegate(GameInfo g) { return g.Id.Equals(id, StringComparison.OrdinalIgnoreCase); }); }
        }

        public static string Launch(GameInfo game, out string error)
        {
            error = "";
            if (game == null) { error = "No game is selected."; return ""; }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.UseShellExecute = true;
                if (game.LaunchKind == "uri")
                {
                    psi.FileName = game.LaunchTarget;
                }
                else
                {
                    psi.FileName = game.LaunchTarget;
                    if (!File.Exists(game.LaunchTarget)) { error = "The game file could not be found."; return ""; }
                    string workDir = !string.IsNullOrEmpty(game.WorkingDir) ? game.WorkingDir : SafeDir(game.LaunchTarget);
                    if (!string.IsNullOrEmpty(workDir) && Directory.Exists(workDir)) psi.WorkingDirectory = workDir;
                    if (!string.IsNullOrEmpty(game.LaunchArgs)) psi.Arguments = game.LaunchArgs;
                }
                Process.Start(psi);
                return DateTime.UtcNow.ToString("o");
            }
            catch (Exception ex)
            {
                error = "Windows could not start the game: " + ex.Message;
                _storeLog("Launch failed for " + game.Name + ": " + ex.Message);
                return "";
            }
        }

        private static void _storeLog(string msg)
        {
            // Launch errors are returned to the caller; this keeps the static method independent of the store.
        }

        public static string ShortHash(string text)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 5; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static string GameNameFromExe(string exePath)
        {
            string name = "";
            try
            {
                FileVersionInfo vi = FileVersionInfo.GetVersionInfo(exePath);
                string d = vi.FileDescription;
                string p = vi.ProductName;
                if (!string.IsNullOrWhiteSpace(d) && d.Trim().Length <= 60 && d.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) < 0) name = d.Trim();
                else if (!string.IsNullOrWhiteSpace(p) && p.Trim().Length <= 60) name = p.Trim();
            }
            catch { }
            if (string.IsNullOrEmpty(name)) name = CleanGameName(Path.GetFileNameWithoutExtension(exePath));
            return name;
        }

        private static bool IsHelperExe(string path)
        {
            string n = Path.GetFileName(path).ToLowerInvariant();
            if (n.IndexOf("crash", StringComparison.Ordinal) >= 0) return true;
            if (n.IndexOf("unins", StringComparison.Ordinal) >= 0) return true;
            if (n.IndexOf("redist", StringComparison.Ordinal) >= 0) return true;
            if (n.IndexOf("dxsetup", StringComparison.Ordinal) >= 0) return true;
            if (n.IndexOf("setup", StringComparison.Ordinal) >= 0) return true;
            if (n.IndexOf("report", StringComparison.Ordinal) >= 0) return true;
            if (n.IndexOf("handler", StringComparison.Ordinal) >= 0 && n.IndexOf("game") < 0) return true;
            return false;
        }

        /// <summary>Returns true when the process path belongs to this game's install or main executable.</summary>
        public static bool ProcessMatchesGame(string path, GameInfo game, bool activeCheck)
        {
            if (string.IsNullOrEmpty(path) || game == null) return false;
            if (!string.IsNullOrEmpty(game.ExePath) && path.Equals(game.ExePath, StringComparison.OrdinalIgnoreCase)) return true;
            // Custom games can point at a shared folder such as System32. Match those by exact .exe only.
            if (game.IsCustom) return false;
            if (string.IsNullOrEmpty(game.InstallDir)) return false;
            if (!Rules.IsUnderDirectory(path, game.InstallDir)) return false;
            if (!activeCheck) return true;
            if (IsHelperExe(path)) return false;
            return true;
        }

        /// <summary>Finds the game that owns the given running executable, if any.</summary>
        public GameInfo FindOwningGame(List<string> paths, string preferredGameId)
        {
            List<GameInfo> games;
            lock (_lock) { games = new List<GameInfo>(_games); }
            GameInfo preferred = null;
            if (!string.IsNullOrEmpty(preferredGameId))
            {
                foreach (GameInfo g in games) { if (g.Id.Equals(preferredGameId, StringComparison.OrdinalIgnoreCase)) { preferred = g; break; } }
            }
            if (preferred != null)
            {
                foreach (string p in paths) { if (ProcessMatchesGame(p, preferred, true)) return preferred; }
            }
            // Exact executable matches win over folder matches.
            foreach (GameInfo g in games)
            {
                if (string.IsNullOrEmpty(g.ExePath)) continue;
                foreach (string p in paths) { if (p.Equals(g.ExePath, StringComparison.OrdinalIgnoreCase)) return g; }
            }
            foreach (GameInfo g in games)
            {
                foreach (string p in paths) { if (ProcessMatchesGame(p, g, true)) return g; }
            }
            return null;
        }

        private static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }
    }
}

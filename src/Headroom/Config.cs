using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Headroom
{
    internal sealed class CustomGameConfig
    {
        public string Id = "";
        public string Name = "";
        public string ExePath = "";
        public string InstallDir = "";
        public long AddedAtMs = 0;
    }

    internal sealed class ParkedAppState
    {
        public string AppKey = "";
        public string Name = "";
        public string ExePath = "";
        public string Args = "";
        public string WorkingDir = "";
        public long MemoryBytes = 0;
        public int ProcessCount = 0;
    }

    internal sealed class SessionState
    {
        public string Id = "";
        public long StartedAtMs = 0;
        public string GameId = "";
        public string GameName = "";
        public string GameSource = "";
        public long LaunchRequestedAtMs = 0;
        public long FreedBytes = 0;
        public List<ParkedAppState> Parked = new List<ParkedAppState>();
    }

    internal sealed class ScanHistoryEntry
    {
        public string Id = "";
        public string Name = "";
        public string Path = "";
        public long SizeBytes = 0;
        public long ScannedAtMs = 0;
        public string Verdict = "unknown";
        public string VerdictLabel = "Unverified";
        public string Summary = "";
        public string Sha256 = "";
        public string Signer = "";
        public bool HasSignature = false;
        public bool SignatureValid = false;
        public int VtMalicious = 0;
        public int VtSuspicious = 0;
        public int VtTotal = 0;
        public string VtStatus = "no_key";
        public string DefenderStatus = "unavailable";
        public int StaticScore = 0;
    }

    internal sealed class ActivityEvent
    {
        public string Id = "";
        public string Type = "info";
        public string Title = "";
        public string Detail = "";
        public long TimestampMs = 0;
        public string Tone = "info";
    }

    internal sealed class AppConfig
    {
        public string VtKeyEncrypted = "";
        public string FreeGoalMode = "auto";
        public bool HideToTray = true;
        public string ActiveProfile = "standard";
        public bool XvirusEnabled = true;
        public bool OverlayEnabled = true;
        public List<string> ProfileGpuPrefPaths = new List<string>();
        public bool ProfileGameModeChanged = false;
        public List<string> IgnoredApps = new List<string>();
        public List<CustomGameConfig> CustomGames = new List<CustomGameConfig>();
        public string SelectedGameId = "";
        public SessionState Session = null;
        public List<ScanHistoryEntry> ScanHistory = new List<ScanHistoryEntry>();
        public List<ActivityEvent> Activity = new List<ActivityEvent>();
    }

    internal sealed class ConfigStore
    {
        private readonly string _dataDir;
        private readonly string _configPath;
        private readonly object _ioLock = new object();

        public AppConfig Config { get; private set; }

        public string DataDir { get { return _dataDir; } }
        public string ConfigPath { get { return _configPath; } }
        public object SyncRoot { get { return _ioLock; } }

        public ConfigStore()
        {
            string overrideDir = Environment.GetEnvironmentVariable("HEADROOM_DATA_DIR");
            if (!string.IsNullOrEmpty(overrideDir))
            {
                _dataDir = overrideDir;
            }
            else
            {
                _dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Headroom");
            }
            Directory.CreateDirectory(_dataDir);
            _configPath = Path.Combine(_dataDir, "config.json");
            Load();
        }

        private void Load()
        {
            Config = null;
            string[] candidates = new string[] { _configPath, _configPath + ".bak" };
            for (int i = 0; i < candidates.Length; i++)
            {
                try
                {
                    if (!File.Exists(candidates[i])) continue;
                    string json = File.ReadAllText(candidates[i], Encoding.UTF8);
                    AppConfig loaded = JsonUtil.Deserialize<AppConfig>(json);
                    if (loaded == null) continue;
                    Config = loaded;
                    if (i > 0) Log("Recovered settings from the backup file.");
                    break;
                }
                catch (Exception ex) { Log("Could not read " + candidates[i] + ": " + ex.Message); }
            }
            if (Config == null) Config = new AppConfig();
            Normalize();
        }

        private void Normalize()
        {
            if (Config.IgnoredApps == null) Config.IgnoredApps = new List<string>();
            if (Config.CustomGames == null) Config.CustomGames = new List<CustomGameConfig>();
            if (Config.ScanHistory == null) Config.ScanHistory = new List<ScanHistoryEntry>();
            if (Config.Activity == null) Config.Activity = new List<ActivityEvent>();
            if (Config.ProfileGpuPrefPaths == null) Config.ProfileGpuPrefPaths = new List<string>();
            if (string.IsNullOrEmpty(Config.FreeGoalMode)) Config.FreeGoalMode = "auto";
            Config.ActiveProfile = Profiles.Normalize(Config.ActiveProfile);
            if (Config.Session != null && Config.Session.Parked == null) Config.Session.Parked = new List<ParkedAppState>();
        }

        public bool Save()
        {
            lock (_ioLock)
            {
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        Directory.CreateDirectory(_dataDir);
                        string json = JsonUtil.Serialize(Config);
                        string tmp = _configPath + ".tmp";
                        File.WriteAllText(tmp, json, new UTF8Encoding(false));
                        if (File.Exists(_configPath))
                        {
                            string bak = _configPath + ".bak";
                            try { File.Replace(tmp, _configPath, bak, true); }
                            catch
                            {
                                File.Copy(tmp, _configPath, true);
                                try { File.Delete(tmp); } catch { }
                            }
                        }
                        else
                        {
                            File.Move(tmp, _configPath);
                        }
                        return true;
                    }
                    catch (Exception ex)
                    {
                        Log("Could not save settings (attempt " + (attempt + 1) + "): " + ex.Message);
                        try { System.Threading.Thread.Sleep(45 * (attempt + 1)); } catch { }
                    }
                }
                return false;
            }
        }

        public void Log(string message)
        {
            try
            {
                string logDir = Path.Combine(_dataDir, "logs");
                Directory.CreateDirectory(logDir);
                string file = Path.Combine(logDir, "headroom.log");
                File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
    }
}

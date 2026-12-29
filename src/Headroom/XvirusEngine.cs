using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Headroom
{
    internal sealed class XvirusResult
    {
        public string Status = "disabled"; // disabled, unavailable, clean, threat, error
        public string Name = "";
        public int Score = 0;
        public bool SuspiciousOnly = false;
        public string Message = "";
    }

    /// <summary>
    /// On-demand Xvirus engine. Nothing is installed or started until the user runs a file scan.
    /// The engine is the official self-contained Xvirus CLI release (MIT), pinned by version and SHA-256.
    /// </summary>
    internal sealed class XvirusEngine
    {
        public const string EngineVersion = "5.3.0";
        private const string ReleaseUrl = "https://github.com/danisss9/Xvirus/releases/download/XvirusSDK_5.3.0/XvirusCLI-Windows.zip";
        private const string ReleaseSha256 = "a728e8c96a180ed400f2a36c6febdd47b1e4e2cc35717bd24186e60e50057799";

        private readonly ConfigStore _store;
        private readonly object _gate = new object();      // guards the size cache only (never held across I/O)
        private readonly object _workGate = new object();  // serializes install, scan, and removal
        private long _sizeCache = -1;
        private DateTime _sizeCacheUtc = DateTime.MinValue;

        public XvirusEngine(ConfigStore store)
        {
            _store = store;
        }

        public string BaseDir
        {
            get { return Path.Combine(_store.DataDir, "xvirus"); }
        }

        public string CliPath
        {
            get { return Path.Combine(BaseDir, "XvirusCLI.exe"); }
        }

        private string DatabasePath
        {
            get { return Path.Combine(BaseDir, "Database", "viruslist.db"); }
        }

        private string SettingsPath
        {
            get { return Path.Combine(BaseDir, "settings.json"); }
        }

        public bool IsInstalled()
        {
            try { return File.Exists(CliPath) && File.Exists(DatabasePath) && File.Exists(SettingsPath); }
            catch { return false; }
        }

        public long SizeOnDisk()
        {
            lock (_gate)
            {
                if (_sizeCache >= 0 && (DateTime.UtcNow - _sizeCacheUtc).TotalSeconds < 30) return _sizeCache;
                long total = 0;
                try
                {
                    if (Directory.Exists(BaseDir))
                    {
                        Stack<string> dirs = new Stack<string>();
                        dirs.Push(BaseDir);
                        int guard = 0;
                        while (dirs.Count > 0 && guard++ < 4000)
                        {
                            string dir = dirs.Pop();
                            string[] files;
                            try { files = Directory.GetFiles(dir); } catch { files = new string[0]; }
                            foreach (string f in files)
                            {
                                try { total += new FileInfo(f).Length; } catch { }
                            }
                            string[] subs;
                            try { subs = Directory.GetDirectories(dir); } catch { subs = new string[0]; }
                            foreach (string s in subs) dirs.Push(s);
                        }
                    }
                }
                catch { }
                _sizeCache = total;
                _sizeCacheUtc = DateTime.UtcNow;
                return total;
            }
        }

        public void Remove()
        {
            lock (_workGate)
            {
                try
                {
                    if (Directory.Exists(BaseDir)) Directory.Delete(BaseDir, true);
                }
                catch (Exception ex)
                {
                    _store.Log("Could not remove the Xvirus engine files: " + ex.Message);
                }
                lock (_gate) { _sizeCache = -1; _sizeCacheUtc = DateTime.MinValue; }
            }
        }

        // ------------------------------------------------------------------ Scan entry point

        /// <summary>Scans one file. Installs the engine and signatures first if this is the first scan. Runs only when called.</summary>
        public XvirusResult Scan(string path, Action<int, string> progress)
        {
            XvirusResult r = new XvirusResult();
            if (!_store.Config.XvirusEnabled)
            {
                r.Status = "disabled";
                r.Message = "Xvirus is off. Turn it on in Settings to add it to your scans.";
                return r;
            }
            lock (_workGate)
            {
                string installError;
                if (!EnsureInstalled(progress, out installError))
                {
                    r.Status = "unavailable";
                    r.Message = installError;
                    return r;
                }
                if (progress != null) progress(94, "Scanning with Xvirus...");
                string stdout, stderr;
                string args = "scan \"" + path.Replace("\"", "") + "\"";
                bool ok = RunCli(CliPath, args, BaseDir, 90000, out stdout, out stderr);
                string output = (stdout ?? "") + "\n" + (stderr ?? "");
                XvirusResult parsed = ParseScanOutput(output);
                if (parsed != null)
                {
                    if (progress != null) progress(100, parsed.Status == "threat" ? "Xvirus flagged this file." : "Xvirus found no threats.");
                    return parsed;
                }
                _store.Log("Xvirus scan failed (" + (ok ? "exit 0" : "exit error") + "): " + Trim(output, 600));
                r.Status = "unavailable";
                r.Message = "Xvirus could not scan this file right now. The other checks still apply.";
                if (progress != null) progress(100, "Xvirus could not scan this file.");
                return r;
            }
        }

        private static XvirusResult ParseScanOutput(string output)
        {
            if (string.IsNullOrEmpty(output)) return null;
            string[] lines = output.Replace("\r", "").Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string line = lines[i].Trim();
                if (line.Length < 2 || line[0] != '{') continue;
                try
                {
                    Dictionary<string, object> d = JsonUtil.DeserializeDict(line);
                    if (d == null || !d.ContainsKey("IsMalware")) continue;
                    XvirusResult r = new XvirusResult();
                    bool malware = JsonUtil.Bool(d, "IsMalware", false);
                    r.Name = JsonUtil.Str(d, "Name", malware ? "Threat" : "Safe");
                    r.Score = JsonUtil.Int(d, "MalwareScore", 0);
                    if (malware)
                    {
                        r.Status = "threat";
                        r.SuspiciousOnly = r.Name.StartsWith("Suspicious", StringComparison.OrdinalIgnoreCase);
                        r.Message = "Xvirus flagged this file: " + r.Name + (r.Score > 0 ? " (risk score " + r.Score + ")." : ".");
                    }
                    else
                    {
                        r.Status = "clean";
                        r.Message = "Xvirus found no threats in this file.";
                    }
                    return r;
                }
                catch { }
            }
            return null;
        }

        // ------------------------------------------------------------------ Install / update on first scan

        private bool EnsureInstalled(Action<int, string> progress, out string error)
        {
            error = "";
            try
            {
                Directory.CreateDirectory(BaseDir);
                if (!File.Exists(CliPath))
                {
                    string zip;
                    if (progress != null) progress(2, "Preparing Xvirus engine (first scan only)...");
                    if (!DownloadZip(progress, out zip, out error)) return false;
                    try
                    {
                        if (progress != null) progress(70, "Unpacking Xvirus engine...");
                        ExtractZip(zip);
                    }
                    catch (Exception ex)
                    {
                        _store.Log("Xvirus extract failed: " + ex);
                        error = "Xvirus could not be unpacked. Check that the Headroom data folder is writable and scan again.";
                        return false;
                    }
                    finally { try { File.Delete(zip); } catch { } }
                    if (!File.Exists(CliPath))
                    {
                        error = "The Xvirus engine download did not contain the scanner program.";
                        return false;
                    }
                }
                if (!File.Exists(SettingsPath)) WriteDefaultSettings();
                if (!File.Exists(DatabasePath))
                {
                    if (progress != null) progress(78, "Downloading Xvirus signatures (first scan only)...");
                    string stdout, stderr;
                    bool ok = RunCli(CliPath, "update", BaseDir, 240000, out stdout, out stderr);
                    if (!File.Exists(DatabasePath))
                    {
                        _store.Log("Xvirus signature update failed: " + Trim((stdout ?? "") + " " + (stderr ?? ""), 600));
                        error = "Xvirus could not download its signatures. Check your internet connection and scan again.";
                        return false;
                    }
                    if (progress != null) progress(90, "Xvirus signatures are ready.");
                }
                lock (_gate) { _sizeCache = -1; _sizeCacheUtc = DateTime.MinValue; }
                return true;
            }
            catch (Exception ex)
            {
                _store.Log("Xvirus install failed: " + ex);
                error = "Xvirus could not be prepared: " + ex.Message;
                return false;
            }
        }

        private bool DownloadZip(Action<int, string> progress, out string zipPath, out string error)
        {
            zipPath = Path.Combine(BaseDir, "xvirus-cli-download.zip");
            error = "";
            try
            {
                try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { }
                using (HttpClient http = new HttpClient())
                {
                    http.Timeout = TimeSpan.FromMinutes(10);
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Headroom");
                    using (HttpResponseMessage resp = http.GetAsync(ReleaseUrl, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            error = "Xvirus could not be downloaded right now (GitHub returned " + (int)resp.StatusCode + "). Check your internet connection and scan again.";
                            return false;
                        }
                        long total = resp.Content.Headers.ContentLength ?? 0;
                        using (Stream input = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                        using (FileStream output = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072))
                        {
                            byte[] buffer = new byte[131072];
                            long done = 0;
                            int lastPct = -1;
                            int read;
                            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                output.Write(buffer, 0, read);
                                done += read;
                                if (total > 0)
                                {
                                    int pct = (int)(done * 100 / total);
                                    if (pct != lastPct)
                                    {
                                        lastPct = pct;
                                        if (progress != null)
                                            progress(4 + pct * 62 / 100, "Downloading Xvirus engine (first scan only)... " + pct + "%");
                                    }
                                }
                            }
                        }
                    }
                }
                string hash = Sha256File(zipPath);
                if (!hash.Equals(ReleaseSha256, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(zipPath); } catch { }
                    _store.Log("Xvirus download failed its integrity check. Got " + hash + ".");
                    error = "The Xvirus download did not pass its integrity check, so Headroom did not run it. Try again later.";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                _store.Log("Xvirus download failed: " + ex.Message);
                error = "Xvirus could not be downloaded. Check your internet connection and scan again.";
                return false;
            }
        }

        private void ExtractZip(string zipPath)
        {
            string baseFull = Path.GetFullPath(BaseDir).TrimEnd('\\') + "\\";
            using (FileStream fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (ZipArchive archive = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string rel = (entry.FullName ?? "").Replace('/', '\\').TrimStart('\\');
                    if (rel.Length == 0) continue;
                    bool directory = rel.EndsWith("\\", StringComparison.Ordinal);
                    bool topLevel = rel.IndexOf('\\') < 0;
                    bool winX64 = rel.StartsWith(@"runtimes\win-x64\", StringComparison.OrdinalIgnoreCase);
                    if (!topLevel && !winX64) continue;
                    if (rel.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                    if (rel.IndexOf("..", StringComparison.Ordinal) >= 0 || rel.IndexOf(':') >= 0) continue;
                    string dest = Path.GetFullPath(Path.Combine(BaseDir, rel));
                    if (!dest.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase)) continue;
                    if (directory)
                    {
                        Directory.CreateDirectory(dest);
                        continue;
                    }
                    string parent = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    using (Stream source = entry.Open())
                    using (FileStream target = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        source.CopyTo(target);
                    }
                }
            }
        }

        private void WriteDefaultSettings()
        {
            Dictionary<string, object> s = new Dictionary<string, object>();
            s["EnableSignatures"] = true;
            s["EnableHeuristics"] = true;
            s["EnableAIScan"] = true;
            s["EnableAIScriptScan"] = false;
            s["EnableCloudScan"] = false;
            s["OnlyScanExecutables"] = false;
            s["HeuristicsLevel"] = 4;
            s["AILevel"] = 10;
            s["MaxScanLength"] = null;
            s["MaxHeuristicsPeScanLength"] = 20971520;
            s["MaxHeuristicsOthersScanLength"] = 10485760;
            s["MaxAIScanLength"] = 20971520;
            s["MaxAIScriptScanLength"] = 1048576;
            s["EnableArchiveScan"] = false;
            s["MaxArchiveDepth"] = 3;
            s["MaxArchiveTotalSize"] = 104857600;
            s["MaxArchiveFileCount"] = 1000;
            s["CheckSDKUpdates"] = false;
            s["DatabaseFolder"] = "Database";
            s["LastUpdateCheck"] = null;
            Dictionary<string, object> versions = new Dictionary<string, object>();
            versions["AIModel"] = 0; versions["ScriptAIModel"] = 0; versions["MainDB"] = 0; versions["DailyDB"] = 0;
            versions["WhiteDB"] = 0; versions["DailywlDB"] = 0; versions["HeurDB"] = 0; versions["HeurDB2"] = 0; versions["MalvendorDB"] = 0;
            s["DatabaseVersion"] = versions;
            File.WriteAllText(SettingsPath, JsonUtil.Serialize(s), new UTF8Encoding(false));
        }

        private static bool RunCli(string exe, string args, string workDir, int timeoutMs, out string stdout, out string stderr)
        {
            stdout = ""; stderr = "";
            Process proc = null;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = args;
                psi.WorkingDirectory = workDir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                proc = new Process();
                proc.StartInfo = psi;
                proc.Start();
                Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                Task<string> errTask = proc.StandardError.ReadToEndAsync();
                bool exited = proc.WaitForExit(timeoutMs);
                if (!exited)
                {
                    try { proc.Kill(); } catch { }
                    try { stdout = outTask.Wait(1200) ? outTask.Result : ""; } catch { }
                    return false;
                }
                try { stdout = outTask.Result ?? ""; } catch { }
                try { stderr = errTask.Result ?? ""; } catch { }
                return proc.ExitCode == 0;
            }
            catch (Exception ex)
            {
                stderr = ex.Message;
                return false;
            }
            finally { if (proc != null) { try { proc.Dispose(); } catch { } } }
        }

        private static string Sha256File(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.SequentialScan))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static string Trim(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length <= max ? s : s.Substring(0, max) + "...";
        }
    }
}

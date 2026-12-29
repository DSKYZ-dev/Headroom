using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Headroom
{
    internal sealed class DefenderResult
    {
        public string Status = "unavailable";
        public string Message = "";
        public string ThreatName = "";
    }

    internal sealed class VtResult
    {
        public string Status = "no_key"; // no_key, checked, not_found, pending, error
        public string Message = "";
        public int Malicious;
        public int Suspicious;
        public int Undetected;
        public int Harmless;
        public int Timeout;
        public int Failure;
        public int Total;
        public string ThreatLabel = "";
        public long LastAnalysisMs = 0;
        public long Reputation = 0;
        public string AnalysisId = "";
        public string Link = "";
    }

    internal sealed class ScanContext
    {
        public string ScanId = "";
        public string Path = "";
        public string Name = "";
        public string Extension = "";
        public long SizeBytes;
        public long ModifiedMs;
        public long CreatedMs;
        public string Sha256 = "";
        public string FileType = "File";
        public bool IsPe;
        public bool IsScript;
        public bool IsDotNet;
        public SignatureInfo Sig;
        public List<JObj> Notices = new List<JObj>();
        public int StaticScore = 0;
        public DefenderResult Defender = new DefenderResult();
        public XvirusResult Xvirus = new XvirusResult();
        public VtResult Vt = new VtResult();
        public bool HasKey = false;
        public JObj Result;
    }

    internal sealed class FileScanner
    {
        public Action<JObj> Emit;

        private readonly ConfigStore _store;
        private readonly XvirusEngine _xvirus;
        private readonly Dictionary<string, ScanContext> _contexts = new Dictionary<string, ScanContext>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _pendingUploads = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // sha -> analysis id
        private readonly object _ctxLock = new object();
        private static readonly HttpClient Http = CreateHttp();
        private const long MaxUploadBytes = 650L * 1024L * 1024L;
        private const long SimpleUploadBytes = 32L * 1024L * 1024L;

        private static HttpClient CreateHttp()
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { } // TLS 1.2
            HttpClient c = new HttpClient();
            c.Timeout = Timeout.InfiniteTimeSpan;
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Headroom");
            return c;
        }

        public FileScanner(ConfigStore store)
        {
            _store = store;
            _xvirus = new XvirusEngine(store);
        }

        public XvirusEngine Xvirus { get { return _xvirus; } }

        // ------------------------------------------------------------------ API key

        public string GetApiKey()
        {
            string env = Environment.GetEnvironmentVariable("VIRUSTOTAL_API_KEY");
            if (!string.IsNullOrEmpty(env)) return env.Trim();
            string enc = _store.Config.VtKeyEncrypted;
            if (string.IsNullOrEmpty(enc)) return "";
            try
            {
                byte[] data = Convert.FromBase64String(enc);
                byte[] plain = ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
            catch { return ""; }
        }

        public bool HasApiKey()
        {
            return !string.IsNullOrEmpty(GetApiKey());
        }

        public string KeyHint()
        {
            string k = GetApiKey();
            if (string.IsNullOrEmpty(k)) return "";
            if (k.Length <= 4) return "••••";
            return "••••" + k.Substring(k.Length - 4);
        }

        public JObj SaveKey(string key)
        {
            key = (key ?? "").Trim();
            if (!Regex.IsMatch(key, "^[A-Fa-f0-9]{64}$"))
                throw new ApiException("invalid_key", "A VirusTotal API key has 64 letters and numbers (0-9, a-f). Check the key and try again.");
            try
            {
                byte[] enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser);
                _store.Config.VtKeyEncrypted = Convert.ToBase64String(enc);
                _store.Save();
            }
            catch (Exception ex)
            {
                throw new ApiException("key_save_failed", "Windows could not protect the key: " + ex.Message);
            }
            return new JObj().Set("saved", true).Set("hint", KeyHint());
        }

        public void ClearKey()
        {
            _store.Config.VtKeyEncrypted = "";
            _store.Save();
        }

        // ------------------------------------------------------------------ Scan job

        public string StartScan(string path, string scanId)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ApiException("invalid_path", "Choose a file to scan.");
            string full;
            try { full = Path.GetFullPath(path); } catch { throw new ApiException("invalid_path", "That path is not valid."); }
            if (!File.Exists(full)) throw new ApiException("not_found", "That file could not be found. It may have been moved or deleted.");
            if (string.IsNullOrEmpty(scanId)) scanId = "fs_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            ScanJob job = new ScanJob();
            job.Scanner = this; job.Path = full; job.ScanId = scanId;
            Task.Run(delegate { job.Run(); });
            return scanId;
        }

        private sealed class ScanJob
        {
            public FileScanner Scanner;
            public string Path;
            public string ScanId;

            public void Run()
            {
                try { Scanner.RunScan(Path, ScanId); }
                catch (Exception ex)
                {
                    Scanner._store.Log("File scan failed: " + ex);
                    Scanner.EmitProgress(ScanId, "error", 0, 100, "Scan failed: " + ex.Message);
                }
            }
        }

        private void EmitProgress(string scanId, string status, int stepIndex, int progress, string message)
        {
            Action<JObj> emit = Emit;
            if (emit == null) return;
            try
            {
                emit(new JObj().Set("event", "file.scan").Set("data", new JObj()
                    .Set("scanId", scanId).Set("status", status).Set("stepIndex", stepIndex)
                    .Set("progress", progress).Set("message", message)));
            }
            catch { }
        }

        private void EmitDone(string scanId, JObj result)
        {
            Action<JObj> emit = Emit;
            if (emit == null) return;
            try
            {
                emit(new JObj().Set("event", "file.scan").Set("data", new JObj()
                    .Set("scanId", scanId).Set("status", "done").Set("stage", "done").Set("stepIndex", 5)
                    .Set("progress", 100).Set("message", "Scan complete.").Set("result", result)));
            }
            catch { }
        }

        private void EmitUploadError(string scanId, string message)
        {
            Action<JObj> emit = Emit;
            if (emit == null) return;
            try
            {
                emit(new JObj().Set("event", "file.scan").Set("data", new JObj()
                    .Set("scanId", scanId).Set("status", "upload_error").Set("message", message)));
            }
            catch { }
        }

        private void RunScan(string path, string scanId)
        {
            ScanContext ctx = new ScanContext();
            ctx.ScanId = scanId; ctx.Path = path; ctx.Name = Path.GetFileName(path);
            ctx.Extension = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            FileInfo fi = new FileInfo(path);
            ctx.SizeBytes = fi.Length;
            ctx.ModifiedMs = ToMs(fi.LastWriteTimeUtc);
            ctx.CreatedMs = ToMs(fi.CreationTimeUtc);

            EmitProgress(scanId, "running", 0, 5, "Reading file details...");
            EmitProgress(scanId, "running", 0, 10, "Making a SHA-256 fingerprint...");
            ctx.Sha256 = ComputeSha256(path);

            EmitProgress(scanId, "running", 1, 26, "Checking the digital signature and file type...");
            ctx.Sig = SignatureInspector.Quick(path);
            SignatureInspector.EnsureDeep(ctx.Sig, path, true);
            AnalyzeStatic(ctx);

            EmitProgress(scanId, "running", 2, 44, "Scanning with Windows Defender...");
            ctx.Defender = RunDefender(path);

            EmitProgress(scanId, "running", 3, 64, "Checking with Xvirus...");
            ctx.Xvirus = _xvirus.Scan(path, delegate(int pct, string message)
            {
                int stepProgress = 64 + Math.Max(0, Math.Min(100, pct)) * 20 / 100;
                EmitProgress(scanId, "running", 3, stepProgress, message);
            });
            if (ctx.Xvirus.Status == "disabled") EmitProgress(scanId, "running", 3, 84, "Xvirus is off in Settings. Skipped.");
            else if (ctx.Xvirus.Status == "unavailable") EmitProgress(scanId, "running", 3, 84, "Xvirus is not available for this scan.");

            EmitProgress(scanId, "running", 4, 86, "Checking VirusTotal reputation...");
            string key = GetApiKey();
            ctx.HasKey = !string.IsNullOrEmpty(key);
            if (ctx.HasKey)
            {
                ctx.Vt = VtLookup(ctx.Sha256, key, true);
                EmitProgress(scanId, "running", 4, 93, ctx.Vt.Status == "checked" ? "VirusTotal report received." : ctx.Vt.Message);
            }
            else
            {
                ctx.Vt = new VtResult();
                ctx.Vt.Status = "no_key";
                ctx.Vt.Message = "No VirusTotal API key. Add one in Settings for cloud checks.";
                EmitProgress(scanId, "running", 4, 92, "Cloud check skipped: no VirusTotal API key.");
            }

            EmitProgress(scanId, "running", 4, 97, "Building the verdict...");
            ctx.Result = BuildResult(ctx);
            lock (_ctxLock)
            {
                _contexts[scanId] = ctx;
                // Limit memory held by finished scans.
                if (_contexts.Count > 30)
                {
                    List<string> old = new List<string>(_contexts.Keys);
                    for (int i = 0; i < old.Count - 20; i++) { if (old[i] != scanId) _contexts.Remove(old[i]); }
                }
            }
            RecordHistory(ctx);
            EmitDone(scanId, ctx.Result);
        }

        private static long ToMs(DateTime utc)
        {
            return (long)(utc.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static string ComputeSha256(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024 * 128, FileOptions.SequentialScan))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        // ------------------------------------------------------------------ Static analysis

        private static void AddNotice(ScanContext ctx, string tone, string text)
        {
            ctx.Notices.Add(new JObj().Set("tone", tone).Set("text", text));
        }

        private static readonly HashSet<string> ExecutableLikeExtensions = new HashSet<string>(new string[] {
            ".exe", ".dll", ".sys", ".scr", ".com", ".cpl", ".ocx", ".msi", ".mui", ".efi", ".pyd", ".ax",
            ".drv", ".node", ".winmd", ".acm", ".tsp", ".msc", ".gadget", ".application"
        }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> DocumentLikeExtensions = new HashSet<string>(new string[] {
            ".pdf", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".txt", ".rtf", ".doc", ".docx", ".xls",
            ".xlsx", ".ppt", ".pptx", ".csv", ".mp3", ".wav", ".mp4", ".mkv", ".avi", ".mov", ".zip", ".rar",
            ".7z", ".iso", ".json", ".xml", ".log"
        }, StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> ScriptExtensions = new HashSet<string>(new string[] {
            ".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".scr", ".py", ".sh"
        }, StringComparer.OrdinalIgnoreCase);

        private static readonly Regex ScriptStrong = new Regex(
            @"(?i)(?:[-/](?:e|en|enc|encodedcommand|ec)\s+[A-Za-z0-9+/=]{12,}|[-/](?:w|win|windowstyle)\s+hidden\b|frombase64string|downloadstring|downloadfile|invoke-expression|\biex\s*\(|wscript\.shell|shell\.application|invoke-webrequest|start-bitstransfer|net\.webclient)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DoubleExtension = new Regex(
            @"(?i)\.(?:pdf|docx?|xlsx?|pptx?|jpe?g|png|gif|txt|rtf|mp3|mp4|zip|rar|7z|html?|svg|webp|csv|mov)\.(?:exe|scr|com|pif|bat|cmd|js|vbs|ps1|lnk)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static void AnalyzeStatic(ScanContext ctx)
        {
            string path = ctx.Path;
            string ext = ctx.Extension;
            byte[] head = new byte[4096];
            int headLen = 0;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    headLen = fs.Read(head, 0, head.Length);
                }
            }
            catch { }

            bool isPdf = headLen >= 4 && head[0] == 0x25 && head[1] == 0x50 && head[2] == 0x44 && head[3] == 0x46;
            bool isZip = headLen >= 4 && head[0] == 0x50 && head[1] == 0x4B && (head[2] == 3 || head[2] == 5 || head[2] == 7);
            bool isRar = headLen >= 4 && head[0] == 0x52 && head[1] == 0x61 && head[2] == 0x72 && head[3] == 0x21;
            bool is7z = headLen >= 6 && head[0] == 0x37 && head[1] == 0x7A && head[2] == 0xBC && head[3] == 0xAF && head[4] == 0x27 && head[5] == 0x1C;
            bool isPng = headLen >= 4 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47;
            bool isJpg = headLen >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF;
            bool isMZ = headLen >= 2 && head[0] == 0x4D && head[1] == 0x5A;
            bool peSignature = false;
            bool isDotNet = false;
            bool isDll = false;
            string peError = "";

            if (isMZ)
            {
                try
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (BinaryReader br = new BinaryReader(fs))
                    {
                        fs.Seek(0x3C, SeekOrigin.Begin);
                        int peOff = br.ReadInt32();
                        if (peOff > 0 && peOff < fs.Length - 24)
                        {
                            fs.Seek(peOff, SeekOrigin.Begin);
                            byte[] pe = br.ReadBytes(24);
                            if (pe.Length == 24 && pe[0] == 0x50 && pe[1] == 0x45 && pe[2] == 0 && pe[3] == 0)
                            {
                                peSignature = true;
                                ushort machine = BitConverter.ToUInt16(pe, 4);
                                ushort sections = BitConverter.ToUInt16(pe, 6);
                                ushort optSize = BitConverter.ToUInt16(pe, 20);
                                ushort chars = BitConverter.ToUInt16(pe, 22);
                                isDll = (chars & 0x2000) != 0;
                                if (optSize >= 2 && sections > 0 && machine != 0)
                                {
                                    try
                                    {
                                        fs.Seek(peOff + 24, SeekOrigin.Begin);
                                        ushort magic = br.ReadUInt16();
                                        int dirBase = magic == 0x20B ? 112 : (magic == 0x10B ? 96 : -1);
                                        if (dirBase > 0 && optSize >= dirBase + 15 * 8)
                                        {
                                            fs.Seek(peOff + 24 + dirBase + 14 * 8, SeekOrigin.Begin);
                                            uint comRva = br.ReadUInt32();
                                            uint comSize = br.ReadUInt32();
                                            if (comRva != 0 && comSize != 0) isDotNet = true;
                                        }
                                    }
                                    catch { }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex) { peError = ex.Message; }
            }

            ctx.IsPe = isMZ && peSignature;
            ctx.IsDotNet = ctx.IsPe && isDotNet;
            ctx.IsScript = ScriptExtensions.Contains(ext);

            if (ctx.IsPe)
            {
                if (isDotNet) ctx.FileType = isDll ? "Windows library (.NET)" : "Windows program (.NET)";
                else ctx.FileType = isDll ? "Windows library" : "Windows program";
            }
            else if (isPdf) ctx.FileType = "PDF document";
            else if (isZip) ctx.FileType = ext == ".docx" || ext == ".xlsx" || ext == ".pptx" ? "Office document" : "ZIP archive";
            else if (isRar) ctx.FileType = "RAR archive";
            else if (is7z) ctx.FileType = "7-Zip archive";
            else if (isPng) ctx.FileType = "PNG image";
            else if (isJpg) ctx.FileType = "JPEG image";
            else if (ctx.IsScript) ctx.FileType = "Script file (" + ext + ")";
            else if (isMZ) ctx.FileType = "File with a Windows program header";
            else if (ext == ".lnk") ctx.FileType = "Windows shortcut";
            else if (ext == ".txt" || ext == ".md" || ext == ".log" || ext == ".ini" || ext == ".cfg") ctx.FileType = "Text file";
            else if (!string.IsNullOrEmpty(ext)) ctx.FileType = ext.TrimStart('.').ToUpperInvariant() + " file";

            // Signature findings.
            if (ctx.Sig.TrustVerified)
            {
                AddNotice(ctx, "good", "Valid digital signature" + (string.IsNullOrEmpty(ctx.Sig.Signer) ? " (verified by Windows)." : " from " + ctx.Sig.Signer + "."));
            }
            else if (ctx.Sig.Invalid)
            {
                ctx.StaticScore += 40;
                AddNotice(ctx, "bad", "The digital signature is not valid. The file may have been changed after it was signed.");
            }
            else
            {
                AddNotice(ctx, "warn", "No digital signature. Headroom cannot confirm who made this file.");
            }

            bool riskyFolder = Rules.IsRiskFolder(path);
            if (riskyFolder)
                AddNotice(ctx, "info", Rules.IsDownloadsFolder(path) ? "This file is in a downloads folder." : "This file is in a temporary or shared folder.");

            // Disguised executable.
            if (ctx.IsPe && DocumentLikeExtensions.Contains(ext))
            {
                ctx.StaticScore += 45;
                AddNotice(ctx, "bad", "The file is really a Windows program, but its name ends in " + ext + ". This is a common disguise for malware.");
            }
            else if (isPdf && ExecutableLikeExtensions.Contains(ext))
            {
                ctx.StaticScore += 45;
                AddNotice(ctx, "bad", "The file is really a PDF document, but its name ends in " + ext + ".");
            }
            else if ((isZip || isRar || is7z) && (ext == ".exe" || ext == ".scr" || ext == ".com" || ext == ".pif"))
            {
                ctx.StaticScore += 20;
                AddNotice(ctx, "warn", "The file is an archive, but its name ends in " + ext + ".");
            }

            if (DoubleExtension.IsMatch(ctx.Name))
            {
                ctx.StaticScore += 15;
                AddNotice(ctx, "warn", "The file name has two extensions. This is sometimes used to make a program look like a document.");
            }

            if (!ctx.Sig.TrustVerified && !ctx.Sig.HasCertificate && ctx.IsPe && riskyFolder)
            {
                ctx.StaticScore += 15;
                AddNotice(ctx, "warn", "Unsigned program in a download or temporary folder. Check where it came from before you open it.");
            }

            // Script content check.
            if (ctx.IsScript && ctx.SizeBytes > 0)
            {
                string sample = "";
                try
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        byte[] buf = new byte[256 * 1024];
                        int n = fs.Read(buf, 0, buf.Length);
                        sample = Encoding.UTF8.GetString(buf, 0, n);
                    }
                }
                catch { }
                if (!string.IsNullOrEmpty(sample))
                {
                    if (ScriptStrong.IsMatch(sample))
                    {
                        ctx.StaticScore += 30;
                        AddNotice(ctx, "warn", "This script contains hidden, encoded, or download commands that malware often uses.");
                    }
                    else
                    {
                        AddNotice(ctx, "info", "Script files can run commands when opened. Only open scripts from sources you trust.");
                    }
                }
            }

            if (peError.Length > 0 && ctx.IsPe) AddNotice(ctx, "info", "Part of the program header could not be read.");

            if (ctx.StaticScore > 100) ctx.StaticScore = 100;
        }

        // ------------------------------------------------------------------ Windows Defender

        private static string FindMpCmdRun()
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string a = Path.Combine(pf, @"Windows Defender\MpCmdRun.exe");
            if (File.Exists(a)) return a;
            try
            {
                string platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows Defender\Platform");
                if (Directory.Exists(platform))
                {
                    string[] dirs = Directory.GetDirectories(platform);
                    Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                    for (int i = dirs.Length - 1; i >= 0; i--)
                    {
                        string b = Path.Combine(dirs[i], "MpCmdRun.exe");
                        if (File.Exists(b)) return b;
                    }
                }
            }
            catch { }
            return "";
        }

        private DefenderResult RunDefender(string path)
        {
            DefenderResult r = new DefenderResult();
            string exe = FindMpCmdRun();
            if (string.IsNullOrEmpty(exe))
            {
                r.Status = "unavailable";
                r.Message = "Windows Defender was not found on this PC. Another security app may be managing protection.";
                return r;
            }
            Process proc = null;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = "-Scan -ScanType 3 -File \"" + path + "\" -DisableRemediation";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                proc = new Process();
                proc.StartInfo = psi;
                proc.Start();
                Task<string> outTask = proc.StandardOutput.ReadToEndAsync();
                Task<string> errTask = proc.StandardError.ReadToEndAsync();
                bool exited = proc.WaitForExit(45000);
                if (!exited)
                {
                    try { proc.Kill(); } catch { }
                    r.Status = "unavailable";
                    r.Message = "Windows Defender took too long to scan this file. Try again, or check the file with VirusTotal.";
                    return r;
                }
                string output = "";
                try { output = outTask.Result ?? ""; } catch { }
                string err = "";
                try { err = errTask.Result ?? ""; } catch { }
                string all = output + "\n" + err;
                int code = proc.ExitCode;
                if (code == 0)
                {
                    r.Status = "clean";
                    r.Message = "Windows Defender found no threats in this file.";
                }
                else if (code == 2)
                {
                    r.Status = "threat";
                    r.ThreatName = ExtractThreatName(all);
                    r.Message = string.IsNullOrEmpty(r.ThreatName) ? "Windows Defender found a threat in this file." : "Windows Defender found: " + r.ThreatName;
                }
                else
                {
                    r.Status = "unavailable";
                    r.Message = "Windows Defender could not complete the scan. It may be turned off or another antivirus app may be in control.";
                }
                return r;
            }
            catch (Exception ex)
            {
                r.Status = "unavailable";
                r.Message = "Windows Defender could not run: " + ex.Message;
                return r;
            }
            finally { if (proc != null) { try { proc.Dispose(); } catch { } } }
        }

        private static string ExtractThreatName(string output)
        {
            if (string.IsNullOrEmpty(output)) return "";
            try
            {
                MatchCollection mc = Regex.Matches(output, @"(?im)^\s*(?:Threat|Name)\s*:\s*(.+?)\s*$");
                foreach (Match m in mc)
                {
                    string v = m.Groups[1].Value.Trim();
                    if (v.Length > 0 && v.Length < 120) return v;
                }
                Match m2 = Regex.Match(output, @"(?i)(?:Threat|Name)\s*:\s*([^\r\n]+)");
                if (m2.Success)
                {
                    string v = m2.Groups[1].Value.Trim();
                    if (v.Length > 0 && v.Length < 120) return v;
                }
            }
            catch { }
            return "";
        }

        // ------------------------------------------------------------------ VirusTotal

        private void RememberPending(string sha, string analysisId)
        {
            lock (_ctxLock) { _pendingUploads[sha] = analysisId; }
        }

        private string GetPending(string sha)
        {
            lock (_ctxLock)
            {
                string id;
                return _pendingUploads.TryGetValue(sha, out id) ? id : "";
            }
        }

        private void ClearPending(string sha)
        {
            lock (_ctxLock) { _pendingUploads.Remove(sha); }
        }

        private VtResult VtLookup(string sha, string key, bool allowPendingCheck)
        {
            VtResult r = new VtResult();
            r.Link = "https://www.virustotal.com/gui/file/" + sha + "/detection";
            try
            {
                HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, "https://www.virustotal.com/api/v3/files/" + sha);
                req.Headers.Add("x-apikey", key);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
                using (HttpResponseMessage resp = Http.SendAsync(req, cts.Token).GetAwaiter().GetResult())
                {
                    string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    int code = (int)resp.StatusCode;
                    if (code == 200)
                    {
                        r.Status = "checked";
                        ParseFileReport(r, body);
                        return r;
                    }
                    if (code == 404)
                    {
                        string pendingId = GetPending(sha);
                        if (allowPendingCheck && !string.IsNullOrEmpty(pendingId))
                        {
                            string state = GetAnalysisState(pendingId, key, out r);
                            if (state == "completed")
                            {
                                ClearPending(sha);
                                return VtLookup(sha, key, false);
                            }
                            if (state == "pending")
                            {
                                r = new VtResult();
                                r.Status = "pending";
                                r.Message = "VirusTotal is still analyzing this file. Try again in a minute.";
                                r.Link = "https://www.virustotal.com/gui/file/" + sha + "/detection";
                                r.AnalysisId = pendingId;
                                return r;
                            }
                            ClearPending(sha);
                        }
                        r = new VtResult();
                        r.Status = "not_found";
                        r.Message = "VirusTotal has not seen this file before.";
                        r.Link = "https://www.virustotal.com/gui/file/" + sha + "/detection";
                        return r;
                    }
                    return ErrorFromResponse(r, code, body);
                }
            }
            catch (OperationCanceledException)
            {
                r.Status = "error"; r.Message = "VirusTotal did not answer in time. Check your connection and try again."; return r;
            }
            catch (Exception ex)
            {
                r.Status = "error"; r.Message = "Could not reach VirusTotal: " + RootMessage(ex); return r;
            }
        }

        private static string RootMessage(Exception ex)
        {
            AggregateException ae = ex as AggregateException;
            if (ae != null && ae.InnerExceptions.Count > 0) return ae.InnerExceptions[0].Message;
            if (ex.InnerException != null) return ex.InnerException.Message;
            return ex.Message;
        }

        private VtResult ErrorFromResponse(VtResult r, int code, string body)
        {
            string apiMessage = "";
            try
            {
                Dictionary<string, object> d = JsonUtil.DeserializeDict(body);
                Dictionary<string, object> err = JsonUtil.Dict(d.ContainsKey("error") ? d["error"] : null);
                apiMessage = JsonUtil.Str(err, "message", "");
            }
            catch { }
            if (code == 401 || code == 403)
            {
                r.Status = "error"; r.Message = "VirusTotal rejected the API key. Check the key in Settings.";
            }
            else if (code == 429)
            {
                r.Status = "error"; r.Message = "VirusTotal's free limit was reached. Wait a minute, then try again.";
            }
            else
            {
                r.Status = "error"; r.Message = "VirusTotal returned an error" + (string.IsNullOrEmpty(apiMessage) ? "." : ": " + apiMessage);
            }
            return r;
        }

        private void ParseFileReport(VtResult r, string body)
        {
            Dictionary<string, object> root = JsonUtil.DeserializeDict(body);
            Dictionary<string, object> data = JsonUtil.Dict(root.ContainsKey("data") ? root["data"] : null);
            Dictionary<string, object> attrs = JsonUtil.Dict(data.ContainsKey("attributes") ? data["attributes"] : null);
            Dictionary<string, object> stats = JsonUtil.Dict(attrs.ContainsKey("last_analysis_stats") ? attrs["last_analysis_stats"] : null);
            r.Malicious = StatsInt(stats, "malicious");
            r.Suspicious = StatsInt(stats, "suspicious");
            r.Undetected = StatsInt(stats, "undetected");
            r.Harmless = StatsInt(stats, "harmless");
            r.Timeout = StatsInt(stats, "timeout");
            r.Failure = StatsInt(stats, "failure");
            r.Total = r.Malicious + r.Suspicious + r.Undetected + r.Harmless;
            if (r.Total == 0) r.Total = r.Malicious + r.Suspicious + r.Undetected + r.Harmless + r.Timeout + r.Failure;
            r.LastAnalysisMs = StatsLong(attrs, "last_analysis_date") * 1000L;
            r.Reputation = StatsLong(attrs, "reputation");
            try
            {
                if (attrs.ContainsKey("popular_threat_classification"))
                {
                    Dictionary<string, object> ptc = JsonUtil.Dict(attrs["popular_threat_classification"]);
                    r.ThreatLabel = JsonUtil.Str(ptc, "suggested_threat_label", "");
                }
            }
            catch { }
            if (r.Malicious > 0 || r.Suspicious > 0)
                r.Message = (r.Malicious + r.Suspicious) + " of " + r.Total + " security engines flagged this file.";
            else
                r.Message = "0 of " + r.Total + " security engines flagged this file.";
        }

        private static int StatsInt(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return 0;
            return Convert.ToInt32(d[key]);
        }

        private static long StatsLong(Dictionary<string, object> d, string key)
        {
            if (d == null || !d.ContainsKey(key) || d[key] == null) return 0;
            return Convert.ToInt64(d[key]);
        }

        private string GetAnalysisState(string analysisId, string key, out VtResult unused)
        {
            unused = null;
            try
            {
                HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, "https://www.virustotal.com/api/v3/analyses/" + analysisId);
                req.Headers.Add("x-apikey", key);
                using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                using (HttpResponseMessage resp = Http.SendAsync(req, cts.Token).GetAwaiter().GetResult())
                {
                    string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    if (!resp.IsSuccessStatusCode) return "error";
                    Dictionary<string, object> root = JsonUtil.DeserializeDict(body);
                    Dictionary<string, object> data = JsonUtil.Dict(root.ContainsKey("data") ? root["data"] : null);
                    Dictionary<string, object> attrs = JsonUtil.Dict(data.ContainsKey("attributes") ? data["attributes"] : null);
                    string status = JsonUtil.Str(attrs, "status", "");
                    if (status == "completed") return "completed";
                    if (status == "queued" || status == "in-progress" || status == "running") return "pending";
                    return "error";
                }
            }
            catch { return "error"; }
        }

        // ------------------------------------------------------------------ Upload unknown files (explicit user confirmation)

        public void StartUpload(string scanId, string path, string sha256)
        {
            ScanContext ctx;
            lock (_ctxLock) { _contexts.TryGetValue(scanId ?? "", out ctx); }
            if (ctx == null) throw new ApiException("no_scan", "Scan the file again before uploading it.");
            if (!ctx.Vt.Link.StartsWith("https://www.virustotal.com/")) ctx.Vt.Link = "https://www.virustotal.com/gui/file/" + ctx.Sha256 + "/detection";
            if (ctx.Vt.Status != "not_found" && ctx.Vt.Status != "pending")
                throw new ApiException("not_needed", "This file already has a VirusTotal result or cannot be uploaded right now.");
            if (!string.Equals(sha256 ?? "", ctx.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new ApiException("hash_mismatch", "The file changed since the scan. Scan it again first.");
            string key = GetApiKey();
            if (string.IsNullOrEmpty(key)) throw new ApiException("no_key", "Add a VirusTotal API key in Settings first.");
            if (ctx.SizeBytes <= 0) throw new ApiException("empty_file", "An empty file cannot be uploaded.");
            if (ctx.SizeBytes > MaxUploadBytes) throw new ApiException("too_large", "VirusTotal accepts files up to 650 MB.");
            if (!File.Exists(ctx.Path)) throw new ApiException("not_found", "The file no longer exists.");
            UploadJob job = new UploadJob();
            job.Scanner = this; job.Context = ctx; job.Key = key;
            Task.Run(delegate { job.Run(); });
        }

        private sealed class UploadJob
        {
            public FileScanner Scanner;
            public ScanContext Context;
            public string Key;

            public void Run()
            {
                Scanner.RunUpload(Context, Key);
            }
        }

        private void EmitUpload(string scanId, int progress, string message)
        {
            Action<JObj> emit = Emit;
            if (emit == null) return;
            try
            {
                emit(new JObj().Set("event", "file.scan").Set("data", new JObj()
                    .Set("scanId", scanId).Set("status", "uploading").Set("stage", "upload").Set("progress", progress).Set("message", message)));
            }
            catch { }
        }

        private void RunUpload(ScanContext ctx, string key)
        {
            try
            {
                EmitUpload(ctx.ScanId, 10, "Checking that the file has not changed...");
                string nowHash = ComputeSha256(ctx.Path);
                if (!nowHash.Equals(ctx.Sha256, StringComparison.OrdinalIgnoreCase)) { EmitUploadError(ctx.ScanId, "The file changed since the scan. Scan it again first."); return; }
                long size = new FileInfo(ctx.Path).Length;

                EmitUpload(ctx.ScanId, 22, "Uploading " + FormatSize(size) + " to VirusTotal...");
                string analysisId;
                string error;
                if (!UploadToVirusTotal(ctx.Path, key, out analysisId, out error))
                {
                    EmitUploadError(ctx.ScanId, error);
                    return;
                }
                RememberPending(ctx.Sha256, analysisId);

                int[] waits = new int[] { 10, 15, 15 };
                VtResult done = null;
                for (int i = 0; i < waits.Length; i++)
                {
                    EmitUpload(ctx.ScanId, 45 + i * 15, i == 0 ? "VirusTotal is checking the file with security engines..." : "Still checking with security engines (" + (i + 1) + " of " + waits.Length + ")...");
                    Thread.Sleep(waits[i] * 1000);
                    VtResult dummy;
                    string state = GetAnalysisState(analysisId, key, out dummy);
                    if (state == "completed")
                    {
                        ClearPending(ctx.Sha256);
                        done = VtLookup(ctx.Sha256, key, false);
                        if (done.Status == "not_found")
                        {
                            Thread.Sleep(2000);
                            done = VtLookup(ctx.Sha256, key, false);
                        }
                        break;
                    }
                    if (state == "error") break;
                }
                if (done == null)
                {
                    EmitUpload(ctx.ScanId, 85, "VirusTotal accepted the file. Some engines are still working.");
                    done = VtLookup(ctx.Sha256, key, true);
                }
                if (done.Status == "not_found") { EmitUploadError(ctx.ScanId, "VirusTotal finished but the report is not ready yet. Scan the file again in a minute."); return; }
                if (done.Status == "error") { EmitUploadError(ctx.ScanId, done.Message); return; }
                ctx.Vt = done;
                EmitUpload(ctx.ScanId, 95, "Building the updated verdict...");
                ctx.Result = BuildResult(ctx);
                RecordHistory(ctx);
                EmitDone(ctx.ScanId, ctx.Result);
            }
            catch (Exception ex)
            {
                _store.Log("File upload failed: " + ex);
                EmitUploadError(ctx.ScanId, "Upload failed: " + RootMessage(ex));
            }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("0.0") + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.0") + " KB";
            return bytes + " bytes";
        }

        private bool UploadToVirusTotal(string path, string key, out string analysisId, out string error)
        {
            analysisId = ""; error = "";
            try
            {
                long size = new FileInfo(path).Length;
                string url = "https://www.virustotal.com/api/v3/files";
                if (size > SimpleUploadBytes)
                {
                    HttpRequestMessage uReq = new HttpRequestMessage(HttpMethod.Get, "https://www.virustotal.com/api/v3/files/upload_url");
                    uReq.Headers.Add("x-apikey", key);
                    using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromSeconds(25)))
                    using (HttpResponseMessage uResp = Http.SendAsync(uReq, cts.Token).GetAwaiter().GetResult())
                    {
                        string uBody = uResp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        if (!uResp.IsSuccessStatusCode)
                        {
                            VtResult tmp = ErrorFromResponse(new VtResult(), (int)uResp.StatusCode, uBody);
                            error = tmp.Message; return false;
                        }
                        Dictionary<string, object> ud = JsonUtil.DeserializeDict(uBody);
                        url = JsonUtil.Str(ud, "data", "");
                        if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { error = "VirusTotal did not return an upload address."; return false; }
                    }
                }
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 128, FileOptions.SequentialScan))
                using (MultipartFormDataContent form = new MultipartFormDataContent())
                {
                    StreamContent fileContent = new StreamContent(fs, 1024 * 128);
                    fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    form.Add(fileContent, "file", Path.GetFileName(path));
                    HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, url);
                    req.Headers.Add("x-apikey", key);
                    req.Content = form;
                    using (CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromMinutes(5)))
                    using (HttpResponseMessage resp = Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).GetAwaiter().GetResult())
                    {
                        string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        if (!resp.IsSuccessStatusCode)
                        {
                            VtResult tmp = ErrorFromResponse(new VtResult(), (int)resp.StatusCode, body);
                            error = tmp.Message; return false;
                        }
                        Dictionary<string, object> root = JsonUtil.DeserializeDict(body);
                        Dictionary<string, object> data = JsonUtil.Dict(root.ContainsKey("data") ? root["data"] : null);
                        analysisId = JsonUtil.Str(data, "id", "");
                        if (string.IsNullOrEmpty(analysisId)) { error = "VirusTotal did not return an analysis ID."; return false; }
                        return true;
                    }
                }
            }
            catch (OperationCanceledException) { error = "The upload took too long. Check your connection and try again."; return false; }
            catch (Exception ex) { error = "Upload failed: " + RootMessage(ex); return false; }
        }

        // ------------------------------------------------------------------ Verdict

        private JObj BuildResult(ScanContext ctx)
        {
            bool vtChecked = ctx.Vt.Status == "checked";
            bool vtFlag = vtChecked && (ctx.Vt.Malicious >= 1 || ctx.Vt.Suspicious >= 1);
            bool defThreat = ctx.Defender.Status == "threat";
            bool defClean = ctx.Defender.Status == "clean";
            bool xvThreat = ctx.Xvirus.Status == "threat";
            bool xvHard = xvThreat && !ctx.Xvirus.SuspiciousOnly;
            bool xvClean = ctx.Xvirus.Status == "clean";
            string verdict;
            if (defThreat || xvHard || (vtChecked && ctx.Vt.Malicious >= 3)) verdict = "malicious";
            else if (vtFlag || ctx.StaticScore >= 35 || xvThreat) verdict = "suspicious";
            else if (vtChecked) verdict = "clean";
            else if (defClean && ctx.Sig.TrustVerified && ctx.StaticScore < 20) verdict = "likely_clean";
            else verdict = "unknown";

            string verdictLabel, tone, summary, advice, confidence;
            if (verdict == "malicious")
            {
                verdictLabel = "Malicious"; tone = "bad"; confidence = "high";
                if (defThreat && vtChecked && vtFlag) summary = "Windows Defender and " + (ctx.Vt.Malicious + ctx.Vt.Suspicious) + " VirusTotal engines flagged this file.";
                else if (defThreat && xvHard) summary = "Windows Defender and Xvirus flagged this file.";
                else if (xvHard && !defThreat) summary = ctx.Xvirus.Message;
                else if (defThreat) summary = ctx.Defender.Message;
                else summary = ctx.Vt.Malicious + " security engines flagged this file as malicious.";
                advice = "Do not open this file. Remove it or let Windows Security handle it.";
            }
            else if (verdict == "suspicious")
            {
                verdictLabel = "Suspicious"; tone = "warn"; confidence = "medium";
                if (vtFlag) summary = ctx.Vt.Message + " " + (ctx.Vt.Malicious < 3 ? "Most engines did not flag it, but review the details before you open it." : "Do not open it unless you trust the source.");
                else if (xvThreat) summary = ctx.Xvirus.Message + " Review the details before you open it.";
                else summary = "Headroom found traits that malware often uses. This is not proof of a virus, but review it before opening.";
                advice = "Do not open it unless you trust the source. Scan it again or get a second opinion from VirusTotal.";
            }
            else if (verdict == "clean")
            {
                verdictLabel = "Clean"; tone = "good"; confidence = "high";
                summary = ctx.Vt.Total > 0 ? ("0 of " + ctx.Vt.Total + " security engines flagged this file.") : "VirusTotal reports no detections for this file.";
                if (defClean) summary += " Windows Defender also found no threats.";
                if (xvClean) summary += " Xvirus also found no threats.";
                advice = "No action needed. Keep Windows Security up to date.";
            }
            else if (verdict == "likely_clean")
            {
                verdictLabel = "Looks safe"; tone = "good"; confidence = "medium";
                string localLine = defClean
                    ? (xvClean ? "The digital signature is valid. Windows Defender and Xvirus found no threats." : "The digital signature is valid and Windows Defender found no threats.")
                    : "The digital signature is valid.";
                if (ctx.Vt.Status == "error")
                {
                    summary = localLine + " The VirusTotal cloud check failed.";
                    advice = "Check your VirusTotal key in Settings and scan again to get a cloud result.";
                }
                else if (ctx.Vt.Status == "not_found")
                {
                    summary = localLine + " VirusTotal has not seen this file before.";
                    advice = "Open it only if you trust where it came from. Upload it for a cloud check if you want a second opinion.";
                }
                else if (ctx.Vt.Status == "pending")
                {
                    summary = localLine + " VirusTotal analysis is still pending.";
                    advice = "Open it only if you trust where it came from. Scan it again in a minute for a cloud result.";
                }
                else
                {
                    summary = localLine + " For a cloud check, add a VirusTotal key.";
                    advice = "Open it only if you trust where it came from. Add a VirusTotal key for a full cloud check.";
                }
            }
            else
            {
                verdictLabel = "Unverified"; tone = "neutral"; confidence = "low";
                if (ctx.Defender.Status == "clean")
                {
                    if (ctx.Vt.Status == "error") summary = "Windows Defender found no threats, but this file is not signed and the VirusTotal cloud check failed.";
                    else if (ctx.Vt.Status == "not_found") summary = "Windows Defender found no threats, but this file is not signed. VirusTotal has not seen it before.";
                    else if (ctx.Vt.Status == "pending") summary = "Windows Defender found no threats, but this file is not signed. VirusTotal analysis is still pending.";
                    else summary = "Windows Defender found no threats, but this file is not signed and has no cloud check.";
                }
                else summary = "Headroom could not fully check this file. It has no cloud result and the local antivirus check was not available.";
                advice = ctx.Vt.Status == "error" ? "Check your VirusTotal key in Settings, or scan it with Windows Security before you open it." : (ctx.Vt.Status == "pending" ? "Scan it again in a minute for a cloud result, or use Windows Security before you open it." : "Use VirusTotal for a second opinion, or scan it with Windows Security before you open it.");
            }

            string sigState = SignatureInspector.TrustState(ctx.Sig);
            string sigLabel = ctx.Sig.TrustVerified ? "Valid signature" : (ctx.Sig.Invalid ? "Invalid signature" : "Not signed");
            string defLabel = ctx.Defender.Status == "clean" ? "No threats found" : (ctx.Defender.Status == "threat" ? "Threat found" : "Not available");
            string xvLabel = ctx.Xvirus.Status == "clean" ? "No threats found" : (ctx.Xvirus.Status == "threat" ? (string.IsNullOrEmpty(ctx.Xvirus.Name) ? "Threat found" : ctx.Xvirus.Name) : (ctx.Xvirus.Status == "disabled" ? "Off" : "Not available"));
            string cloudLabel;
            if (ctx.Vt.Status == "checked") cloudLabel = (ctx.Vt.Malicious + ctx.Vt.Suspicious) + " of " + ctx.Vt.Total + " engines flagged";
            else if (ctx.Vt.Status == "not_found") cloudLabel = "Not seen before";
            else if (ctx.Vt.Status == "pending") cloudLabel = "Analysis pending";
            else if (ctx.Vt.Status == "error") cloudLabel = "Check failed";
            else cloudLabel = "Not checked";

            bool canUpload = ctx.HasKey && ctx.Vt.Status == "not_found" && ctx.SizeBytes > 0 && ctx.SizeBytes <= MaxUploadBytes;
            JObj cloud = new JObj()
                .Set("status", ctx.Vt.Status).Set("label", cloudLabel).Set("found", ctx.Vt.Status == "checked")
                .Set("malicious", ctx.Vt.Malicious).Set("suspicious", ctx.Vt.Suspicious).Set("undetected", ctx.Vt.Undetected)
                .Set("harmless", ctx.Vt.Harmless).Set("total", ctx.Vt.Total).Set("threatLabel", ctx.Vt.ThreatLabel)
                .Set("lastAnalysisMs", ctx.Vt.LastAnalysisMs).Set("reputation", ctx.Vt.Reputation)
                .Set("message", ctx.Vt.Message).Set("link", ctx.Vt.Link).Set("canUpload", canUpload)
                .Set("maxUploadMb", 650).Set("hasKey", ctx.HasKey);

            JObj result = new JObj()
                .Set("id", ctx.ScanId).Set("path", ctx.Path).Set("name", ctx.Name).Set("extension", ctx.Extension)
                .Set("sizeBytes", ctx.SizeBytes).Set("modifiedMs", ctx.ModifiedMs).Set("createdMs", ctx.CreatedMs)
                .Set("sha256", ctx.Sha256).Set("fileType", ctx.FileType)
                .Set("verdict", verdict).Set("verdictLabel", verdictLabel).Set("tone", tone)
                .Set("summary", summary).Set("advice", advice).Set("confidence", confidence)
                .Set("staticScore", ctx.StaticScore).Set("scannedAtMs", ProcessEngine.NowMs())
                .Set("signature", new JObj().Set("state", sigState).Set("label", sigLabel)
                    .Set("valid", ctx.Sig.TrustVerified).Set("signed", ctx.Sig.HasCertificate).Set("invalid", ctx.Sig.Invalid)
                    .Set("signer", ctx.Sig.Signer).Set("company", ctx.Sig.Company).Set("fileVersion", ctx.Sig.FileVersion))
                .Set("defender", new JObj().Set("status", ctx.Defender.Status).Set("label", defLabel)
                    .Set("message", ctx.Defender.Message).Set("threatName", ctx.Defender.ThreatName))
                .Set("xvirus", new JObj().Set("status", ctx.Xvirus.Status).Set("label", xvLabel)
                    .Set("name", ctx.Xvirus.Name).Set("score", ctx.Xvirus.Score).Set("suspiciousOnly", ctx.Xvirus.SuspiciousOnly)
                    .Set("message", ctx.Xvirus.Message).Set("engineVersion", XvirusEngine.EngineVersion))
                .Set("cloud", cloud)
                .Set("notices", ctx.Notices)
                .Set("hasKey", ctx.HasKey);
            return result;
        }

        // ------------------------------------------------------------------ History

        private void RecordHistory(ScanContext ctx)
        {
            JObj result = ctx.Result;
            if (result == null) return;
            ScanHistoryEntry e = new ScanHistoryEntry();
            e.Id = ctx.ScanId; e.Name = ctx.Name; e.Path = ctx.Path; e.SizeBytes = ctx.SizeBytes;
            e.ScannedAtMs = ProcessEngine.NowMs();
            e.Verdict = Convert.ToString(result["verdict"]);
            e.VerdictLabel = Convert.ToString(result["verdictLabel"]);
            e.Summary = Convert.ToString(result["summary"]);
            e.Sha256 = ctx.Sha256;
            e.Signer = ctx.Sig.Signer ?? "";
            e.HasSignature = ctx.Sig.HasCertificate;
            e.SignatureValid = ctx.Sig.TrustVerified;
            e.VtMalicious = ctx.Vt.Malicious; e.VtSuspicious = ctx.Vt.Suspicious; e.VtTotal = ctx.Vt.Total;
            e.VtStatus = ctx.Vt.Status; e.DefenderStatus = ctx.Defender.Status; e.StaticScore = ctx.StaticScore;

            lock (_store.SyncRoot)
            {
                int existing = -1;
                for (int i = 0; i < _store.Config.ScanHistory.Count; i++)
                {
                    if (_store.Config.ScanHistory[i].Id.Equals(e.Id, StringComparison.OrdinalIgnoreCase)) { existing = i; break; }
                }
                bool isUpdate = existing >= 0;
                if (isUpdate) _store.Config.ScanHistory.RemoveAt(existing);
                _store.Config.ScanHistory.Insert(0, e);
                while (_store.Config.ScanHistory.Count > 12) _store.Config.ScanHistory.RemoveAt(_store.Config.ScanHistory.Count - 1);
                if (!isUpdate)
                {
                    ActivityEvent ev = new ActivityEvent();
                    ev.Id = Guid.NewGuid().ToString("N"); ev.Type = "file"; ev.TimestampMs = ProcessEngine.NowMs();
                    ev.Title = "File scan: " + ctx.Name;
                    ev.Detail = e.VerdictLabel + " · " + (e.Verdict == "clean" || e.Verdict == "likely_clean" ? "No action needed." : "Open the scanner to review.");
                    ev.Tone = e.Verdict == "malicious" ? "bad" : (e.Verdict == "suspicious" ? "warn" : (e.Verdict == "unknown" ? "info" : "good"));
                    _store.Config.Activity.Insert(0, ev);
                    while (_store.Config.Activity.Count > 20) _store.Config.Activity.RemoveAt(_store.Config.Activity.Count - 1);
                }
                _store.Save();
            }
        }
    }
}

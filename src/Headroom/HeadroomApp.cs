using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Headroom
{
    internal sealed class HeadroomApp
    {
        private const long MB = 1024L * 1024L;
        private const long GB = 1024L * MB;

        private readonly ConfigStore _store;
        private readonly GameLibrary _library;
        private readonly ProcessEngine _engine;
        private readonly StartupSecurityEngine _security;
        private readonly FileScanner _scanner;
        private readonly PerformanceCenter _perf;
        private readonly object _actionLock = new object();
        private bool _firstSnapshotLogged = false;

        public Action<JObj> Emit;
        /// <summary>Marshals a callback to the window thread (set by MainWindow).</summary>
        public Action<Action> RunOnUi;
        /// <summary>Handles window and native-dialog methods (set by MainWindow). Return null when not handled.</summary>
        public Func<string, Dictionary<string, object>, JObj> ExtraHandler;

        public ConfigStore Store { get { return _store; } }
        public GameLibrary Library { get { return _library; } }
        public HardwareInfo Hardware { get { return _perf.Hardware; } }

        public HeadroomApp()
        {
            _store = new ConfigStore();
            _perf = new PerformanceCenter(_store);
            _library = new GameLibrary(_store);
            _engine = new ProcessEngine(_store, _library);
            _security = new StartupSecurityEngine(_store);
            _scanner = new FileScanner(_store);
            _scanner.Emit = delegate(JObj ev)
            {
                Action<JObj> emit = Emit;
                if (emit != null) emit(ev);
            };
            try { _library.EnsureDetected(false); } catch (Exception ex) { _store.Log("Game library scan failed: " + ex.Message); }
        }

        public JObj Handle(string method, Dictionary<string, object> p)
        {
            if (p == null) p = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (ExtraHandler != null)
            {
                JObj special = ExtraHandler(method, p);
                if (special != null) return special;
            }
            switch (method)
            {
                case "app.getSnapshot": return GetSnapshot();
                case "scan.run": return RunSafetyScan();
                case "security.refresh": return RefreshSecurity();
                case "games.detect": return DetectGames(JsonUtil.Bool(p, "force", true));
                case "games.select": return SelectGame(JsonUtil.Str(p, "gameId", ""));
                case "games.add": return AddGame(JsonUtil.Str(p, "path", ""));
                case "games.remove": return RemoveGame(JsonUtil.Str(p, "gameId", ""));
                case "session.apply": return SessionApply(JsonUtil.Str(p, "gameId", ""), JsonUtil.Bool(p, "launch", true), JsonUtil.StringList(p, "appKeys"), p.ContainsKey("appKeys"));
                case "session.park": return SessionPark(JsonUtil.StringList(p, "appKeys"), JsonUtil.Str(p, "gameId", ""));
                case "session.launchGame": return SessionLaunchGame(JsonUtil.Str(p, "gameId", ""));
                case "session.end": return SessionEnd(JsonUtil.Bool(p, "restore", true));
                case "process.end": return ProcessEnd(JsonUtil.Int(p, "pid", -1), JsonUtil.Str(p, "name", ""), JsonUtil.Long(p, "startTicks", 0));
                case "process.details": return ProcessDetails(JsonUtil.Int(p, "pid", -1), JsonUtil.Long(p, "startTicks", 0));
                case "process.setAlwaysKeep": return SetAlwaysKeep(JsonUtil.Str(p, "name", ""), JsonUtil.Bool(p, "keep", true));
                case "process.openLocation": return OpenLocation(JsonUtil.Str(p, "path", ""));
                case "settings.update": return UpdateSettings(p);
                case "settings.saveKey": return SaveKey(JsonUtil.Str(p, "apiKey", ""));
                case "settings.clearKey": return ClearKey();
                case "profile.set": return SetProfile(JsonUtil.Str(p, "profileId", ""));
                case "perf.optimize": return OptimizeNow();
                case "perf.cleanTemp": return CleanTempNow();
                case "perf.tempScan": return TempScanNow();
                case "perf.setGpuPref": return SetGpuPref(JsonUtil.Bool(p, "high", true));
                case "perf.refreshHardware": _perf.RefreshHardware(); return GetSnapshot();
                case "xvirus.remove": return RemoveXvirusEngine();
                case "file.scan": return StartFileScan(JsonUtil.Str(p, "path", ""), JsonUtil.Str(p, "scanId", ""));
                case "file.upload": return StartUpload(JsonUtil.Str(p, "scanId", ""), JsonUtil.Str(p, "path", ""), JsonUtil.Str(p, "sha256", ""));
                case "app.copy":
                    try { Clipboard.SetText(JsonUtil.Str(p, "text", "")); return new JObj().Set("ok", true); }
                    catch (Exception ex) { throw new ApiException("clipboard", "Could not copy to the clipboard: " + ex.Message); }
                default:
                    throw new ApiException("unknown_method", "Headroom does not know that action (" + method + ").");
            }
        }

        /// <summary>
        /// Handles slow performance actions on worker threads so the window stays responsive while temp files are scanned or cleaned.
        /// Returns true when the request was accepted; ok(result) or fail(error) is then called exactly once, possibly from another thread.
        /// </summary>
        public bool TryHandleAsync(string method, Dictionary<string, object> p, Action<JObj> ok, Action<ApiException> fail)
        {
            if (method == "perf.tempScan")
            {
                ProfileDef def = Profiles.Get(_store.Config.ActiveProfile);
                int age = def.TempAgeHours;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        TempScanResult scan = _perf.ScanTemp(age, true);
                        ok(PerformanceCenter.TempScanToJson(scan));
                    }
                    catch (Exception ex)
                    {
                        fail(new ApiException("temp_scan_failed", "Temp folders could not be scanned: " + ex.Message));
                    }
                });
                return true;
            }
            if (method == "perf.cleanTemp")
            {
                ProfileDef def = Profiles.Get(_store.Config.ActiveProfile);
                _perf.CleanTempInBackground(def.TempAgeHours, 7000, delegate(TempCleanSummary c)
                {
                    PostToUi(delegate
                    {
                        try
                        {
                            lock (_actionLock)
                            {
                                string detail = CleanDetail(c, def);
                                AddEvent("clean", "Cleaned temp files", detail, c.FreedBytes > 0 ? "good" : "info");
                                JObj summary = new JObj().Set("freedBytes", c.FreedBytes).Set("removed", c.Removed).Set("skipped", c.Skipped).Set("ageHours", c.AgeHours).Set("detail", detail);
                                ok(new JObj().Set("summary", summary).Set("snapshot", GetSnapshot()));
                            }
                        }
                        catch (Exception ex) { fail(new ApiException("internal", "Something went wrong: " + ex.Message)); }
                    });
                });
                return true;
            }
            if (method == "perf.optimize")
            {
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    ProfileDef def;
                    ProfileApplyResult r;
                    try
                    {
                        lock (_actionLock)
                        {
                            def = Profiles.Get(_store.Config.ActiveProfile);
                            GameInfo game = _library.Find(SelectedId());
                            r = _perf.ApplyProfile(def, game);
                        }
                    }
                    catch (Exception ex)
                    {
                        PostToUi(delegate { fail(new ApiException("optimize_failed", "Optimize could not run: " + ex.Message)); });
                        return;
                    }
                    TempCleanSummary c;
                    try { c = _perf.CleanTemp(def.TempAgeHours, 7000); }
                    catch (Exception ex)
                    {
                        PostToUi(delegate { fail(new ApiException("clean_failed", "Temp files could not be cleaned: " + ex.Message)); });
                        return;
                    }
                    PostToUi(delegate
                    {
                        try
                        {
                            lock (_actionLock)
                            {
                                ProfileApplyResult done = _perf.FinishOptimize(r, def, c);
                                AddEvent("optimize", "Optimized for " + def.Name, done.Summary, "good");
                                ok(new JObj().Set("summary", PerformanceCenter.ApplyResultToJson(done)).Set("snapshot", GetSnapshot()));
                            }
                        }
                        catch (Exception ex) { fail(new ApiException("internal", "Something went wrong: " + ex.Message)); }
                    });
                });
                return true;
            }
            return false;
        }

        private void PostToUi(Action action)
        {
            if (action == null) return;
            Action<Action> run = RunOnUi;
            if (run != null) { run(action); return; }
            action();
        }

        private static string CleanDetail(TempCleanSummary c, ProfileDef def)
        {
            string unit = def.TempAgeHours == 1 ? " hour." : " hours.";
            return c.FreedBytes > 0
                ? "Removed " + c.Removed + (c.Removed == 1 ? " file" : " files") + " and freed " + PerformanceCenter.FormatSize(c.FreedBytes) + (c.Skipped > 0 ? ". " + c.Skipped + " files in use were skipped." : ".")
                : "No temp files were older than " + def.TempAgeHours + unit;
        }

        /// <summary>Runs the pre-launch temp clean on a worker thread so parking and launching never wait for it.</summary>
        private void QueuePreLaunchClean(ProfileDef def)
        {
            if (def == null || !def.AutoCleanBeforePlay) return;
            int age = def.TempAgeHours;
            _perf.CleanTempInBackground(age, 3500, delegate(TempCleanSummary c)
            {
                PostToUi(delegate
                {
                    try
                    {
                        string detail = c.FreedBytes > 0
                            ? "Removed " + c.Removed + (c.Removed == 1 ? " file" : " files") + " and freed " + PerformanceCenter.FormatSize(c.FreedBytes) + " before play."
                            : "No temp files were older than " + age + (age == 1 ? " hour" : " hours") + " before play.";
                        AddEvent("clean", "Cleaned temp files before play", detail, c.FreedBytes > 0 ? "good" : "info");
                    }
                    catch { }
                });
            });
        }

        /// <summary>Raises the game priority on a worker thread; launching does not wait for the game process to appear.</summary>
        private void QueueBoostGame(GameInfo game)
        {
            if (game == null) return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try { PerformanceCenter.BoostGameProcess(game); } catch { }
            });
        }

        // ============================================================== Snapshot

        private string SelectedId()
        {
            return _store.Config.SelectedGameId ?? "";
        }

        public JObj GetSnapshot()
        {
            lock (_actionLock)
            {
                EngineScan scan = _engine.Scan(SelectedId(), false);
                SecurityAudit audit = _security.Get(false);
                if (string.IsNullOrEmpty(_store.Config.SelectedGameId) && scan.SelectedGame != null)
                {
                    _store.Config.SelectedGameId = scan.SelectedGame.Id;
                    _store.Save();
                }
                if (!_firstSnapshotLogged)
                {
                    _firstSnapshotLogged = true;
                    int review = scan.Processes.Count(delegate(ProcSample x) { return x.IsSuspicious; });
                    int parkable = scan.Processes.Count(delegate(ProcSample x) { return x.Recommendation == "park"; });
                    AddEvent("scan", "Safety scan finished", ScanDetail(scan.Processes.Count, parkable, review, audit),
                        review + audit.FlaggedCount > 0 ? "warn" : "good");
                }
                return BuildSnapshotJson(scan, audit);
            }
        }

        private JObj RunSafetyScan()
        {
            lock (_actionLock)
            {
                _library.EnsureDetected(true);
                string wanted = SelectedId();
                if (!string.IsNullOrEmpty(wanted) && _library.Find(wanted) == null) wanted = "";
                if (_store.Config.Session != null && _library.Find(_store.Config.Session.GameId) != null) wanted = _store.Config.Session.GameId;
                EngineScan scan = _engine.Scan(wanted, true);
                SecurityAudit audit = _security.Get(true);
                if (scan.SelectedGame != null && (string.IsNullOrEmpty(_store.Config.SelectedGameId) || _library.Find(_store.Config.SelectedGameId) == null))
                {
                    _store.Config.SelectedGameId = _store.Config.Session != null && _library.Find(_store.Config.Session.GameId) != null ? _store.Config.Session.GameId : scan.SelectedGame.Id;
                    _store.Save();
                }
                _firstSnapshotLogged = true;
                int review = scan.Processes.Count(delegate(ProcSample x) { return x.IsSuspicious; });
                int parkable = scan.Processes.Count(delegate(ProcSample x) { return x.Recommendation == "park"; });
                AddEvent("scan", "Safety scan finished", ScanDetail(scan.Processes.Count, parkable, review, audit),
                    review + audit.FlaggedCount > 0 ? "warn" : "good");
                return BuildSnapshotJson(scan, audit);
            }
        }

        private JObj RefreshSecurity()
        {
            lock (_actionLock)
            {
                SecurityAudit audit = _security.Get(true);
                EngineScan scan = _engine.Scan(SelectedId(), false);
                AddEvent("scan", "Security check finished", SecurityDetail(audit), audit.FlaggedCount > 0 ? "warn" : "good");
                return BuildSnapshotJson(scan, audit);
            }
        }

        private static string ScanDetail(int processes, int parkable, int review, SecurityAudit audit)
        {
            int totalReview = review + audit.FlaggedCount;
            return processes + " processes, " + audit.StartupCount + " startup items, " + TaskStatusText(audit) + " checked · " +
                (totalReview == 0 ? "no red flags" : totalReview + (totalReview == 1 ? " needs review" : " need review")) + " · " + parkable + " safe to park";
        }

        private static string SecurityDetail(SecurityAudit audit)
        {
            return audit.StartupCount + " startup items and " + TaskStatusText(audit) + " checked · " +
                (audit.FlaggedCount == 0 ? "no red flags" : audit.FlaggedCount + (audit.FlaggedCount == 1 ? " needs review" : " need review"));
        }

        private static string TaskStatusText(SecurityAudit audit)
        {
            return audit.TaskCount + " tasks" + (audit.TasksAvailable ? "" : " (task list unavailable)");
        }

        private JObj BuildSnapshotJson(EngineScan scan, SecurityAudit audit)
        {
            JObj root = new JObj();
            root.Set("timestamp", ProcessEngine.NowMs());

            long total = (long)scan.TotalBytes;
            long avail = (long)scan.AvailBytes;
            long used = Math.Max(0, total - avail);
            double usedPct = total > 0 ? Math.Round(used * 100.0 / total, 1) : 0;
            double freePct = total > 0 ? Math.Round(avail * 100.0 / total, 1) : 0;

            JObj sys = new JObj();
            sys.Set("hostname", scan.HostName).Set("osName", scan.OsName).Set("cpuName", scan.CpuName).Set("cores", scan.Cores)
               .Set("totalBytes", total).Set("availableBytes", avail).Set("usedBytes", used)
               .Set("usedPercent", usedPct).Set("freePercent", freePct).Set("memoryLoad", scan.MemoryLoad)
               .Set("cpuPercent", scan.CpuPercent).Set("uptimeSeconds", scan.UptimeSeconds)
               .Set("processCount", scan.Processes.Count);
            List<object> hist = new List<object>();
            foreach (HistoryPoint h in scan.History)
                hist.Add(new JObj().Set("t", h.T).Set("cpu", h.Cpu).Set("freeBytes", h.FreeBytes));
            sys.Set("history", hist);
            root.Set("system", sys);

            int parkable = 0, review = 0, protectedCount = 0, optionalCount = 0, appCount = 0, backgroundCount = 0, gameCount = 0, unknownCount = 0;
            List<JObj> procs = new List<JObj>();
            List<ProcSample> reviewList = new List<ProcSample>();
            foreach (ProcSample x in scan.Processes)
            {
                procs.Add(ProcToJson(x));
                if (x.Recommendation == "park") parkable++;
                if (x.IsSuspicious) { review++; reviewList.Add(x); }
                if (x.Category == "protected") protectedCount++;
                else if (x.Category == "optional") optionalCount++;
                else if (x.Category == "app") appCount++;
                else if (x.Category == "background") backgroundCount++;
                else if (x.Category == "game") gameCount++;
                else if (x.Category == "unknown") unknownCount++;
            }
            reviewList.Sort(delegate(ProcSample a, ProcSample b)
            {
                int c = b.RiskScore.CompareTo(a.RiskScore);
                if (c != 0) return c;
                return b.MemoryBytes.CompareTo(a.MemoryBytes);
            });
            List<object> reviewJson = new List<object>();
            for (int i = 0; i < reviewList.Count && i < 6; i++) reviewJson.Add(ProcToJson(reviewList[i]));
            root.Set("processes", procs);
            root.Set("review", reviewJson);
            root.Set("summary", new JObj()
                .Set("total", scan.Processes.Count).Set("parkableProcesses", parkable).Set("review", review)
                .Set("protected", protectedCount).Set("optional", optionalCount).Set("apps", appCount)
                .Set("background", backgroundCount).Set("games", gameCount).Set("unknown", unknownCount)
                .Set("startupCount", audit.StartupCount).Set("taskCount", audit.TaskCount).Set("startupReview", audit.FlaggedCount));

            // Startup apps, scheduled tasks, and antivirus health.
            root.Set("security", SecurityToJson(audit));

            // Games.
            List<object> gamesJson = new List<object>();
            foreach (GameInfo g in scan.Games) gamesJson.Add(GameToJson(g, scan));
            root.Set("games", gamesJson);
            root.Set("selectedGameId", scan.SelectedGame != null ? scan.SelectedGame.Id : "");
            root.Set("activeGame", scan.ActiveGame != null ? GameToJson(scan.ActiveGame, scan) : null);

            // Plan.
            long planSum = 0;
            List<object> groups = new List<object>();
            foreach (PlanGroup g in scan.PlanGroups)
            {
                planSum += g.MemoryBytes;
                List<object> pj = new List<object>();
                foreach (PlanProcess pp in g.Processes)
                    pj.Add(new JObj().Set("pid", pp.Pid).Set("name", pp.Name).Set("memoryBytes", pp.MemoryBytes));
                groups.Add(new JObj().Set("appKey", g.AppKey).Set("name", g.AppName).Set("memoryBytes", g.MemoryBytes)
                    .Set("processCount", g.Processes.Count).Set("processes", pj));
            }
            long goal = scan.GoalBytes;
            long projected = Math.Min(total, avail + planSum);
            long shortfall = Math.Max(0, goal - projected);
            root.Set("plan", new JObj()
                .Set("gameId", scan.SelectedGame != null ? scan.SelectedGame.Id : "")
                .Set("groups", groups).Set("totalBytes", planSum).Set("projectedFreeBytes", projected)
                .Set("goalBytes", goal).Set("meetsGoal", projected >= goal).Set("shortfallBytes", shortfall));

            // Session.
            root.Set("session", _store.Config.Session != null ? SessionToJson(_store.Config.Session, scan) : null);

            // Settings.
            root.Set("settings", SettingsJson(scan));

            // Optimization profile and detected performance hardware.
            ProfileDef profile = Profiles.Get(_store.Config.ActiveProfile);
            root.Set("profile", PerformanceCenter.ProfileToJson(profile));
            root.Set("performance", PerformanceToJson(scan, profile));

            // Activity and file history.
            List<object> activity = new List<object>();
            lock (_store.SyncRoot)
            {
                for (int i = 0; i < _store.Config.Activity.Count && i < 12; i++)
                {
                    ActivityEvent e = _store.Config.Activity[i];
                    activity.Add(new JObj().Set("id", e.Id).Set("type", e.Type).Set("title", e.Title).Set("detail", e.Detail)
                        .Set("timestampMs", e.TimestampMs).Set("tone", e.Tone));
                }
            }
            root.Set("activity", activity);

            List<object> scans = new List<object>();
            lock (_store.SyncRoot)
            {
                for (int i = 0; i < _store.Config.ScanHistory.Count && i < 10; i++)
                {
                    ScanHistoryEntry h = _store.Config.ScanHistory[i];
                    scans.Add(ScanHistoryToJson(h));
                }
            }
            root.Set("scanHistory", scans);
            return root;
        }

        private static long ToMsUtc(DateTime dt)
        {
            if (dt.Kind == DateTimeKind.Unspecified) dt = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            else dt = dt.ToUniversalTime();
            return (long)(dt - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        private static JObj SecurityToJson(SecurityAudit audit)
        {
            JObj sec = new JObj();
            sec.Set("generatedAtMs", ToMsUtc(audit.GeneratedUtc));
            sec.Set("tasksAvailable", audit.TasksAvailable).Set("tasksError", audit.TasksError ?? "");
            List<object> products = new List<object>();
            foreach (SecurityProduct p in audit.Products)
            {
                products.Add(new JObj().Set("name", p.Name).Set("realTimeOn", p.RealTimeOn).Set("definitionsUpToDate", p.DefinitionsUpToDate)
                    .Set("isWindows", p.IsWindows).Set("productState", p.ProductState).Set("timestampMs", p.TimestampMs));
            }
            sec.Set("antivirusProducts", products);
            DefenderStatus d = audit.Defender;
            sec.Set("defender", new JObj()
                .Set("available", d.Available).Set("antivirusEnabled", d.AntivirusEnabled)
                .Set("realTimeProtectionEnabled", d.RealTimeProtectionEnabled).Set("tamperProtected", d.TamperProtected).Set("tamperKnown", d.TamperKnown)
                .Set("signatureAgeDays", d.SignatureAgeDays).Set("signatureLastUpdatedMs", d.SignatureLastUpdatedMs)
                .Set("signatureVersion", d.SignatureVersion ?? "").Set("runningMode", d.RunningMode ?? ""));
            List<object> entries = new List<object>();
            foreach (StartupEntry e in audit.Entries) entries.Add(StartupEntryToJson(e));
            sec.Set("entries", entries);
            sec.Set("summary", new JObj().Set("startupCount", audit.StartupCount).Set("taskCount", audit.TaskCount)
                .Set("flagged", audit.FlaggedCount).Set("disabled", audit.DisabledCount).Set("total", audit.Entries.Count));
            return sec;
        }

        private static JObj StartupEntryToJson(StartupEntry e)
        {
            return new JObj()
                .Set("id", e.Id).Set("name", e.Name).Set("kind", e.Kind)
                .Set("sourceLabel", e.SourceLabel).Set("sourceDetail", e.SourceDetail ?? "").Set("location", e.Location ?? "")
                .Set("command", e.Command ?? "").Set("exePath", e.ExePath ?? "").Set("exeName", e.ExeName ?? "")
                .Set("trigger", e.Trigger ?? "").Set("stateLabel", e.StateLabel ?? "")
                .Set("trustLabel", e.TrustLabel ?? "").Set("signatureState", e.SignatureState ?? "unknown")
                .Set("publisher", e.Publisher ?? "").Set("signer", e.Signer ?? "")
                .Set("enabled", e.Enabled).Set("isMicrosoft", e.IsMicrosoft).Set("hidden", e.Hidden)
                .Set("highestPrivileges", e.HighestPrivileges).Set("fileMissing", e.FileMissing)
                .Set("isSuspicious", e.IsSuspicious).Set("riskScore", e.RiskScore).Set("reason", e.Reason ?? "")
                .Set("signals", e.Signals).Set("reasons", e.Reasons)
                .Set("description", e.Description ?? "").Set("author", e.Author ?? "");
        }

        private JObj SettingsJson(EngineScan scan)
        {
            string mode = string.IsNullOrEmpty(_store.Config.FreeGoalMode) ? "auto" : _store.Config.FreeGoalMode;
            List<object> ignored = new List<object>();
            lock (_store.SyncRoot)
            {
                foreach (string n in _store.Config.IgnoredApps)
                {
                    OptionalAppDef def;
                    string label = Rules.OptionalApps.TryGetValue(n, out def) ? def.DisplayName : CleanLabel(n);
                    ignored.Add(new JObj().Set("name", n).Set("label", label));
                }
            }
            ProfileDef profile = Profiles.Get(_store.Config.ActiveProfile);
            return new JObj()
                .Set("freeGoalMode", mode).Set("goalBytes", scan.GoalBytes).Set("hideToTray", _store.Config.HideToTray)
                .Set("overlayEnabled", _store.Config.OverlayEnabled)
                .Set("ignoredApps", ignored).Set("hasKey", _scanner.HasApiKey()).Set("keyHint", _scanner.KeyHint())
                .Set("profileId", profile.Id).Set("profileName", profile.Name).Set("profileGoalPercent", profile.GoalPercent)
                .Set("xvirusEnabled", _store.Config.XvirusEnabled).Set("xvirusInstalled", _scanner.Xvirus.IsInstalled())
                .Set("xvirusSizeBytes", _scanner.Xvirus.SizeOnDisk()).Set("xvirusVersion", XvirusEngine.EngineVersion)
                .Set("dataDir", _store.DataDir);
        }

        private JObj PerformanceToJson(EngineScan scan, ProfileDef profile)
        {
            List<object> profiles = new List<object>();
            foreach (ProfileDef def in Profiles.All) profiles.Add(PerformanceCenter.ProfileToJson(def));
            return new JObj()
                .Set("hardware", _perf.HardwareToJson())
                .Set("gpuPref", PerformanceCenter.GpuPrefToJson(scan.SelectedGame))
                .Set("gameMode", new JObj().Set("on", GameModeStore.IsOn()))
                .Set("profiles", profiles)
                .Set("activeProfile", profile.Id);
        }

        private static string CleanLabel(string image)
        {
            if (string.IsNullOrEmpty(image)) return "App";
            string s = image.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? image.Substring(0, image.Length - 4) : image;
            if (s.Length == 0) return image;
            return Char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        private JObj GameToJson(GameInfo g, EngineScan scan)
        {
            bool selected = scan.SelectedGame != null && g.Id.Equals(scan.SelectedGame.Id, StringComparison.OrdinalIgnoreCase);
            string sourceLabel = g.Source == "steam" ? "Steam" : (g.Source == "epic" ? "Epic Games" : (g.Source == "battlenet" ? "Battle.net" : "Added by you"));
            return new JObj().Set("id", g.Id).Set("name", g.Name).Set("source", g.Source).Set("sourceLabel", sourceLabel)
                .Set("installDir", g.InstallDir ?? "").Set("exePath", g.ExePath ?? "").Set("launchKind", g.LaunchKind)
                .Set("launchTarget", g.LaunchTarget ?? "").Set("launchArgs", g.LaunchArgs ?? "").Set("workingDir", g.WorkingDir ?? "")
                .Set("running", g.Running).Set("selected", selected).Set("isCustom", g.IsCustom)
                .Set("artUrl", g.ArtUrl ?? "").Set("artAccent", g.ArtAccent ?? "");
        }

        private JObj SessionToJson(SessionState s, EngineScan scan)
        {
            List<object> parked = new List<object>();
            foreach (ParkedAppState a in s.Parked)
                parked.Add(new JObj().Set("appKey", a.AppKey).Set("name", a.Name).Set("memoryBytes", a.MemoryBytes)
                    .Set("processCount", a.ProcessCount).Set("exePath", a.ExePath));
            bool gameRunning = scan.ActiveGame != null && !string.IsNullOrEmpty(s.GameId) && scan.ActiveGame.Id.Equals(s.GameId, StringComparison.OrdinalIgnoreCase);
            return new JObj().Set("id", s.Id).Set("startedAtMs", s.StartedAtMs).Set("gameId", s.GameId ?? "")
                .Set("gameName", s.GameName ?? "").Set("gameSource", s.GameSource ?? "").Set("launchRequestedAtMs", s.LaunchRequestedAtMs)
                .Set("launched", s.LaunchRequestedAtMs > 0).Set("freedBytes", s.FreedBytes).Set("parked", parked)
                .Set("parkedCount", s.Parked.Count).Set("gameRunning", gameRunning);
        }

        private static JObj ScanHistoryToJson(ScanHistoryEntry h)
        {
            return new JObj().Set("id", h.Id).Set("name", h.Name).Set("path", h.Path).Set("sizeBytes", h.SizeBytes)
                .Set("scannedAtMs", h.ScannedAtMs).Set("verdict", h.Verdict).Set("verdictLabel", h.VerdictLabel)
                .Set("summary", h.Summary).Set("sha256", h.Sha256).Set("signer", h.Signer)
                .Set("vtMalicious", h.VtMalicious).Set("vtSuspicious", h.VtSuspicious).Set("vtTotal", h.VtTotal);
        }

        private JObj ProcToJson(ProcSample p)
        {
            string state = p.SignatureState;
            if (string.IsNullOrEmpty(p.Path)) state = "unknown";
            string trustLabel;
            if (state == "valid") trustLabel = "Verified";
            else if (state == "signed") trustLabel = "Signed";
            else if (state == "system") trustLabel = "Windows";
            else if (state == "invalid") trustLabel = "Invalid signature";
            else if (state == "unsigned") trustLabel = "Unsigned";
            else trustLabel = string.IsNullOrEmpty(p.Path) ? "Access limited" : "Unknown";
            return new JObj()
                .Set("pid", p.Pid).Set("parentPid", p.ParentPid).Set("parentName", p.ParentName ?? "")
                .Set("name", p.Name).Set("displayName", p.DisplayName).Set("appName", p.AppName).Set("appKey", p.AppKey)
                .Set("path", p.Path ?? "").Set("memoryBytes", p.MemoryBytes).Set("privateBytes", p.PrivateBytes)
                .Set("cpuPercent", p.CpuPercent).Set("startTicks", p.StartTicks).Set("startKnown", p.StartKnown)
                .Set("hasWindow", p.HasWindow)
                .Set("category", p.Category).Set("categoryLabel", p.CategoryLabel).Set("recommendation", p.Recommendation)
                .Set("reason", p.Reason).Set("reasons", p.Reasons).Set("signals", p.Signals)
                .Set("isProtected", p.IsProtected).Set("isGame", p.IsGame).Set("isOptional", p.IsOptional)
                .Set("isSuspicious", p.IsSuspicious).Set("alwaysKeep", p.AlwaysKeep)
                .Set("startsWithWindows", p.StartsWithWindows).Set("canPark", p.CanPark).Set("canEnd", p.CanEnd)
                .Set("signed", p.Signed).Set("signatureValid", p.SignatureValid).Set("signatureInvalid", p.SignatureInvalid)
                .Set("signatureState", state).Set("trustLabel", trustLabel).Set("signer", p.Signer)
                .Set("company", p.Company).Set("description", p.Description).Set("fileVersion", p.FileVersion)
                .Set("riskScore", p.RiskScore);
        }

        private void AddEvent(string type, string title, string detail, string tone)
        {
            lock (_store.SyncRoot)
            {
                ActivityEvent e = new ActivityEvent();
                e.Id = Guid.NewGuid().ToString("N");
                e.Type = type; e.Title = title; e.Detail = detail; e.Tone = tone; e.TimestampMs = ProcessEngine.NowMs();
                _store.Config.Activity.Insert(0, e);
                while (_store.Config.Activity.Count > 20) _store.Config.Activity.RemoveAt(_store.Config.Activity.Count - 1);
                _store.Save();
            }
        }

        private static string SizeText(long bytes)
        {
            if (bytes >= GB) return (bytes / (double)GB).ToString("0.0") + " GB";
            if (bytes >= MB) return (bytes / (double)MB).ToString("0") + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " KB";
            return bytes + " bytes";
        }

        // ============================================================== Games

        private JObj DetectGames(bool force)
        {
            lock (_actionLock)
            {
                _library.EnsureDetected(force);
                if (string.IsNullOrEmpty(_store.Config.SelectedGameId) || _library.Find(_store.Config.SelectedGameId) == null)
                {
                    List<GameInfo> games = _library.Snapshot();
                    if (games.Count > 0) _store.Config.SelectedGameId = games[0].Id;
                }
                return GetSnapshot();
            }
        }

        private JObj SelectGame(string gameId)
        {
            lock (_actionLock)
            {
                if (string.IsNullOrEmpty(gameId)) throw new ApiException("invalid_game", "Choose a game first.");
                GameInfo g = _library.Find(gameId);
                if (g == null) throw new ApiException("not_found", "That game is not in your library.");
                _store.Config.SelectedGameId = g.Id;
                _store.Save();
                return GetSnapshot();
            }
        }

        private JObj AddGame(string path)
        {
            lock (_actionLock)
            {
                bool added; string message;
                GameInfo g = _library.AddCustom(path, out added, out message);
                if (added)
                {
                    _store.Config.SelectedGameId = g.Id;
                    _store.Save();
                    AddEvent("game", "Added " + g.Name + " to your library", "Headroom will protect its processes and plan what to park.", "good");
                }
                JObj snapshot = GetSnapshot();
                return new JObj().Set("added", added).Set("message", message).Set("game", new JObj().Set("id", g.Id).Set("name", g.Name)).Set("snapshot", snapshot);
            }
        }

        private JObj RemoveGame(string gameId)
        {
            lock (_actionLock)
            {
                GameInfo g = _library.Find(gameId);
                string name = g != null ? g.Name : "Game";
                if (_store.Config.Session != null && !string.IsNullOrEmpty(_store.Config.Session.GameId) && _store.Config.Session.GameId.Equals(gameId, StringComparison.OrdinalIgnoreCase))
                    throw new ApiException("game_in_session", "This game is part of your current session. End the session before you remove it.");
                _library.RemoveCustom(gameId);
                if (_store.Config.SelectedGameId.Equals(gameId, StringComparison.OrdinalIgnoreCase)) _store.Config.SelectedGameId = "";
                _store.Save();
                AddEvent("game", "Removed " + name, "The game was removed from your library.", "info");
                return GetSnapshot();
            }
        }

        // ============================================================== Sessions and parking

        private sealed class ParkOutcome
        {
            public int ParkedApps;
            public int ParkedProcesses;
            public long FreedBytes;
            public List<string> Failed = new List<string>();
            public List<string> ParkedNames = new List<string>();
        }

        private static int CountRemainingProcesses(PlanGroup g)
        {
            string name = "";
            try
            {
                string path = string.IsNullOrEmpty(g.ExePath) ? (g.Processes.Count > 0 ? g.Processes[0].Path : "") : g.ExePath;
                name = Path.GetFileNameWithoutExtension(path ?? "");
            }
            catch { }
            if (string.IsNullOrEmpty(name))
            {
                name = g.AppKey ?? "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            }
            if (string.IsNullOrEmpty(name)) return 0;
            try
            {
                Process[] rest = Process.GetProcessesByName(name);
                int count = rest.Length;
                foreach (Process rp in rest) { try { rp.Dispose(); } catch { } }
                return count;
            }
            catch { return 0; }
        }

        private static bool PlanProcessMatches(PlanProcess pp, Process proc)
        {
            try
            {
                if (proc == null || pp.Pid != proc.Id) return false;
                string n = (proc.ProcessName ?? "").ToLowerInvariant();
                if (!n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && n.IndexOf('.') < 0) n += ".exe";
                if (!n.Equals(pp.Name, StringComparison.OrdinalIgnoreCase)) return false;
                if (pp.StartKnown)
                {
                    try
                    {
                        long ticks = proc.StartTime.ToUniversalTime().Ticks;
                        if (Math.Abs(ticks - pp.StartTicks) > TimeSpan.FromSeconds(2).Ticks) return false;
                    }
                    catch { }
                }
                return true;
            }
            catch { return false; }
        }

        private ParkOutcome ParkGroups(List<PlanGroup> groups, SessionState session)
        {
            ParkOutcome outcome = new ParkOutcome();
            foreach (PlanGroup g in groups)
            {
                if (session.Parked.Any(delegate(ParkedAppState a) { return a.AppKey.Equals(g.AppKey, StringComparison.OrdinalIgnoreCase); })) continue;
                int killed = 0;
                long killedBytes = 0;
                string lastError = "";
                foreach (PlanProcess pp in g.Processes)
                {
                    try
                    {
                        Process proc = Process.GetProcessById(pp.Pid);
                        if (!PlanProcessMatches(pp, proc)) { continue; }
                        try
                        {
                            proc.Kill();
                            bool exited = false;
                            try { exited = proc.WaitForExit(1500); } catch { exited = true; }
                            if (exited) { killed++; killedBytes += pp.MemoryBytes; }
                            else lastError = "a process did not close in time";
                        }
                        catch (Exception ex)
                        {
                            lastError = ex.Message;
                        }
                    }
                    catch (ArgumentException) { /* Already ended by itself or by its parent. */ }
                    catch (Exception ex) { lastError = ex.Message; }
                }
                if (killed > 0)
                {
                    ParkedAppState a = new ParkedAppState();
                    a.AppKey = g.AppKey; a.Name = g.AppName; a.ExePath = g.ExePath ?? ""; a.Args = g.Args ?? "";
                    a.WorkingDir = g.WorkingDir ?? ""; a.MemoryBytes = killedBytes; a.ProcessCount = killed;
                    session.Parked.Add(a);
                    session.FreedBytes += killedBytes;
                    outcome.ParkedApps++;
                    outcome.ParkedProcesses += killed;
                    outcome.FreedBytes += killedBytes;
                    outcome.ParkedNames.Add(g.AppName);
                    int remaining = CountRemainingProcesses(g);
                    if (remaining > 0)
                        outcome.Failed.Add(g.AppName + ": " + remaining + (remaining == 1 ? " process is" : " processes are") + " still running. Restore skips it while it stays open.");
                }
                else if (!string.IsNullOrEmpty(lastError))
                {
                    outcome.Failed.Add(g.AppName + ": Windows denied access.");
                }
            }
            return outcome;
        }

        private SessionState NewSession(GameInfo game)
        {
            SessionState s = new SessionState();
            s.Id = Guid.NewGuid().ToString("N");
            s.StartedAtMs = ProcessEngine.NowMs();
            if (game != null) { s.GameId = game.Id; s.GameName = game.Name; s.GameSource = game.Source; }
            return s;
        }

        private GameInfo FindSessionGame(SessionState s)
        {
            if (s == null || string.IsNullOrEmpty(s.GameId)) return null;
            return _library.Find(s.GameId);
        }

        private JObj SessionApply(string gameId, bool launch, List<string> appKeys, bool keysProvided)
        {
            lock (_actionLock)
            {
                if (_store.Config.Session != null)
                    throw new ApiException("session_active", "You already have a session. Restore your parked apps before you start a new one.");
                GameInfo game = _library.Find(gameId);
                if (game == null) throw new ApiException("no_game", "Choose a game for this session first.");
                EngineScan scan = _engine.Scan(game.Id, false);
                List<PlanGroup> groups = new List<PlanGroup>();
                if (keysProvided)
                {
                    HashSet<string> wanted = new HashSet<string>(appKeys ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
                    foreach (PlanGroup g in scan.PlanGroups) { if (wanted.Contains(g.AppKey)) groups.Add(g); }
                }
                else
                {
                    groups.AddRange(scan.PlanGroups);
                }
                SessionState session = NewSession(game);
                ParkOutcome outcome = ParkGroups(groups, session);
                if (session.Parked.Count == 0 && !launch)
                {
                    throw new ApiException("nothing_parked", outcome.Failed.Count > 0 ? outcome.Failed[0] : "There was nothing to park. Those apps may have already closed.");
                }
                string launchError = "";
                bool launched = false;
                ProfileDef profile = Profiles.Get(_store.Config.ActiveProfile);
                if (launch)
                {
                    _perf.ApplyProfile(profile, game);
                    string err;
                    string started = GameLibrary.Launch(game, out err);
                    launchError = err ?? "";
                    if (launchError == "" && started != "")
                    {
                        session.LaunchRequestedAtMs = ProcessEngine.NowMs();
                        launched = true;
                        QueuePreLaunchClean(profile);
                        if (profile.BoostGame) QueueBoostGame(game);
                    }
                    else if (launchError == "")
                    {
                        launchError = "Windows could not start the game.";
                    }
                }
                _store.Config.Session = session;
                _store.Config.SelectedGameId = game.Id;
                if (!_store.Save())
                    throw new ApiException("save_failed", "Apps may have been parked, but Headroom could not save the session. Restore them from the session card now and keep Headroom open.");
                if (outcome.ParkedApps > 0)
                    AddEvent("park", "Parked " + outcome.ParkedApps + (outcome.ParkedApps == 1 ? " app" : " apps") + " for " + game.Name,
                        "Freed about " + SizeText(outcome.FreedBytes) + ". " + (outcome.Failed.Count > 0 ? "Some processes stayed open. " : "") + (launched ? game.Name + " is starting." : (launch ? "The game did not start yet." : "Restore them when you are done.")),
                        outcome.Failed.Count > 0 ? "warn" : (launchError == "" ? "good" : "warn"));
                else
                    AddEvent("park", "Session ready for " + game.Name, "Nothing needed to be parked. Your RAM was already clear.", "info");

                JObj sj = SessionToJson(session, scan);
                return new JObj().Set("session", sj).Set("parkedCount", outcome.ParkedApps).Set("parkedProcesses", outcome.ParkedProcesses)
                    .Set("freedBytes", outcome.FreedBytes).Set("launchError", launchError).Set("launched", launched)
                    .Set("cleanedBytes", 0).Set("profileName", profile.Name)
                    .Set("failed", outcome.Failed);
            }
        }

        private JObj SessionPark(List<string> appKeys, string gameId)
        {
            lock (_actionLock)
            {
                if (appKeys == null || appKeys.Count == 0) throw new ApiException("no_apps", "Choose an app to park.");
                if (appKeys.Count > 20) throw new ApiException("too_many", "Park up to 20 apps at a time.");
                SessionState existing = _store.Config.Session;
                string targetGameId = existing != null && !string.IsNullOrEmpty(existing.GameId) ? existing.GameId : (string.IsNullOrEmpty(gameId) ? SelectedId() : gameId);
                EngineScan scan = _engine.Scan(targetGameId, false);
                HashSet<string> wanted = new HashSet<string>(appKeys, StringComparer.OrdinalIgnoreCase);
                List<PlanGroup> groups = new List<PlanGroup>();
                foreach (PlanGroup g in scan.PlanGroups) { if (wanted.Contains(g.AppKey)) groups.Add(g); }
                if (groups.Count == 0)
                    throw new ApiException("not_parkable", "That app is not running, or it cannot be parked right now.");
                GameInfo game = existing != null ? FindSessionGame(existing) : _library.Find(targetGameId);
                SessionState session = existing ?? NewSession(game);
                ParkOutcome outcome = ParkGroups(groups, session);
                if (outcome.ParkedApps == 0)
                    throw new ApiException("park_failed", outcome.Failed.Count > 0 ? outcome.Failed[0] : "Those apps already closed. Nothing was parked.");
                _store.Config.Session = session;
                if (!_store.Save())
                    throw new ApiException("save_failed", "The app may have been parked, but Headroom could not save the session. Restore it from Overview now and keep Headroom open.");
                string names = string.Join(", ", outcome.ParkedNames.ToArray());
                AddEvent("park", "Parked " + names, "Freed about " + SizeText(outcome.FreedBytes) + ". " + (outcome.Failed.Count > 0 ? "Some processes stayed open. " : "") + "Restore it from your session when you are done.", outcome.Failed.Count > 0 ? "warn" : "good");
                JObj sj = SessionToJson(session, scan);
                return new JObj().Set("session", sj).Set("parkedCount", outcome.ParkedApps).Set("parkedProcesses", outcome.ParkedProcesses)
                    .Set("freedBytes", outcome.FreedBytes).Set("failed", outcome.Failed);
            }
        }

        private JObj SessionLaunchGame(string gameId)
        {
            lock (_actionLock)
            {
                SessionState session = _store.Config.Session;
                if (session == null) throw new ApiException("no_session", "Start a session before you launch a game.");
                string id = string.IsNullOrEmpty(gameId) ? session.GameId : gameId;
                GameInfo game = _library.Find(id);
                if (game == null) throw new ApiException("no_game", "Choose a game first.");
                ProfileDef profile = Profiles.Get(_store.Config.ActiveProfile);
                _perf.ApplyProfile(profile, game);
                string err = "";
                GameLibrary.Launch(game, out err);
                bool launched = err == "";
                if (launched)
                {
                    QueuePreLaunchClean(profile);
                    if (profile.BoostGame) QueueBoostGame(game);
                    session.GameId = game.Id; session.GameName = game.Name; session.GameSource = game.Source;
                    session.LaunchRequestedAtMs = ProcessEngine.NowMs();
                    _store.Config.SelectedGameId = game.Id;
                    _store.Save();
                    AddEvent("launch", "Started " + game.Name, "Your parked apps will wait until you finish.", "good");
                }
                EngineScan scan = _engine.Scan(game.Id, false);
                return new JObj().Set("launched", launched).Set("launchError", err ?? "").Set("cleanedBytes", 0).Set("session", SessionToJson(session, scan));
            }
        }

        private bool IsExecutableRunning(string exePath)
        {
            try
            {
                string baseName = Path.GetFileNameWithoutExtension(exePath);
                Process[] procs = Process.GetProcessesByName(baseName);
                foreach (Process p in procs)
                {
                    try
                    {
                        string path = p.MainModule.FileName;
                        if (path.Equals(exePath, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            return false;
        }

        private string ReopenApp(ParkedAppState app, out bool skipped)
        {
            skipped = false;
            if (string.IsNullOrEmpty(app.ExePath) || !File.Exists(app.ExePath)) return "The app file could not be found.";
            if (IsExecutableRunning(app.ExePath)) { skipped = true; return ""; }
            string dir = app.WorkingDir;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) { try { dir = Path.GetDirectoryName(app.ExePath) ?? ""; } catch { dir = ""; } }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = app.ExePath;
                psi.Arguments = app.Args ?? "";
                psi.WorkingDirectory = dir;
                psi.UseShellExecute = false;
                Process.Start(psi);
                return "";
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrEmpty(app.Args))
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = app.ExePath; psi.Arguments = ""; psi.WorkingDirectory = dir; psi.UseShellExecute = false;
                        Process.Start(psi);
                        return "";
                    }
                    catch (Exception ex2) { return ex2.Message; }
                }
                return ex.Message;
            }
        }

        private JObj SessionEnd(bool restore)
        {
            lock (_actionLock)
            {
                SessionState session = _store.Config.Session;
                if (session == null) return new JObj().Set("restored", 0).Set("skipped", 0).Set("failed", new List<object>()).Set("ended", true);
                int restored = 0, skipped = 0;
                List<object> failed = new List<object>();
                if (restore)
                {
                    HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (ParkedAppState app in session.Parked)
                    {
                        if (!string.IsNullOrEmpty(app.ExePath) && !seenPaths.Add(app.ExePath)) continue;
                        bool sk;
                        string err = ReopenApp(app, out sk);
                        if (err == "") { if (sk) skipped++; else restored++; }
                        else failed.Add(new JObj().Set("name", app.Name).Set("reason", err));
                    }
                }
                int parkedCount = session.Parked.Count;
                string gameName = session.GameName ?? "";
                _store.Config.Session = null;
                _store.Save();
                if (restore && parkedCount > 0)
                    AddEvent("restore", "Restored " + restored + (restored == 1 ? " app" : " apps"),
                        failed.Count > 0 ? failed.Count + " could not reopen. Open " + (failed.Count == 1 ? "it" : "them") + " from the Start menu." : "Session ended. Your apps are back.", failed.Count > 0 ? "warn" : "good");
                else
                    AddEvent("end", "Session ended" + (gameName == "" ? "" : " for " + gameName), "Parked apps will not reopen automatically.", "info");
                return new JObj().Set("restored", restored).Set("skipped", skipped).Set("failed", failed).Set("ended", true);
            }
        }

        // ============================================================== Process actions

        private JObj ProcessEnd(int pid, string name, long startTicks)
        {
            lock (_actionLock)
            {
                EngineScan scan = _engine.Scan(SelectedId(), false);
                ProcSample p = scan.Processes.FirstOrDefault(delegate(ProcSample x) { return x.Pid == pid; });
                if (p == null) throw new ApiException("gone", "That process already ended.");
                if (!string.IsNullOrEmpty(name) && !p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    throw new ApiException("changed", "The process changed. Refresh the list and try again.");
                if (startTicks > 0 && p.StartKnown && Math.Abs(p.StartTicks - startTicks) > TimeSpan.FromSeconds(2).Ticks)
                    throw new ApiException("changed", "That process ID now belongs to a different process. Refresh the list.");
                if (p.IsProtected || p.IsGame || p.Pid <= 4 || p.Name.Equals("headroom.exe", StringComparison.OrdinalIgnoreCase) || !p.CanEnd)
                    throw new ApiException("protected", "Headroom will not close this process. " + p.Reason);
                Process proc;
                try { proc = Process.GetProcessById(pid); }
                catch (ArgumentException) { throw new ApiException("gone", "That process already ended."); }
                if (!ProcessEngine.SameInstance(p, proc))
                    throw new ApiException("changed", "That process changed. Refresh the list and try again.");
                try
                {
                    proc.Kill();
                    try { proc.WaitForExit(1200); } catch { }
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    if (ex.NativeErrorCode == 5)
                        throw new ApiException("access_denied", "Windows denied access. This process may be running as administrator.");
                    throw new ApiException("kill_failed", "Windows could not close that process: " + ex.Message);
                }
                catch (Exception ex)
                {
                    throw new ApiException("kill_failed", "Windows could not close that process: " + ex.Message);
                }
                finally { try { proc.Dispose(); } catch { } }
                AddEvent("end", "Ended " + p.DisplayName, "Freed about " + SizeText(p.MemoryBytes) + ". It will not reopen automatically.", "info");
                return new JObj().Set("success", true).Set("freedBytes", p.MemoryBytes).Set("message", p.DisplayName + " ended.");
            }
        }

        private JObj ProcessDetails(int pid, long startTicks)
        {
            lock (_actionLock)
            {
                EngineScan scan = _engine.Scan(SelectedId(), false);
                ProcSample p = scan.Processes.FirstOrDefault(delegate(ProcSample x) { return x.Pid == pid; });
                bool matches = p != null;
                if (matches && startTicks > 0 && p.StartKnown && Math.Abs(p.StartTicks - startTicks) > TimeSpan.FromSeconds(2).Ticks) matches = false;
                if (!matches) return new JObj().Set("found", false);

                string sigLong = "Not checked";
                string state = string.IsNullOrEmpty(p.Path) ? "unknown" : p.SignatureState;
                bool sigValid = p.SignatureValid, sigInvalid = p.SignatureInvalid;
                string signer = p.Signer ?? "";
                if (!string.IsNullOrEmpty(p.Path) && File.Exists(p.Path))
                {
                    StaticCache st = _engine.FindStatic(p.Path);
                    if (st != null && st.Sig != null)
                    {
                        try { SignatureInspector.EnsureDeep(st.Sig, p.Path, true); } catch { }
                        state = SignatureInspector.TrustState(st.Sig);
                        sigValid = st.Sig.TrustVerified; sigInvalid = st.Sig.Invalid; signer = st.Sig.Signer ?? "";
                        if (sigValid) sigLong = "Valid signature" + (string.IsNullOrEmpty(signer) ? " (verified by Windows)" : " from " + signer);
                        else if (sigInvalid) sigLong = "Invalid signature. The file may have been changed after it was signed.";
                        else if (st.Sig.HasCertificate) sigLong = "Signed, but Windows could not verify the signature.";
                        else sigLong = "Not signed. Headroom cannot confirm who made this file.";
                    }
                }
                else if (string.IsNullOrEmpty(p.Path))
                {
                    sigLong = "Windows does not let Headroom read this file's signature.";
                }

                JObj j = ProcToJson(p);
                j.Set("found", true);
                j.Set("commandLine", p.CommandLine ?? "");
                j.Set("startTimeMs", p.StartKnown ? (long)(new DateTime(p.StartTicks, DateTimeKind.Utc) - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds : 0);
                j.Set("signatureState", state);
                j.Set("signatureValid", sigValid);
                j.Set("signatureInvalid", sigInvalid);
                j.Set("signer", signer);
                j.Set("signatureMessage", sigLong);
                string trustLabel = state == "valid" ? "Verified" : state == "signed" ? "Signed" : state == "system" ? "Windows" : state == "invalid" ? "Invalid signature" : state == "unsigned" ? "Unsigned" : (string.IsNullOrEmpty(p.Path) ? "Access limited" : "Unknown");
                j.Set("trustLabel", trustLabel);
                return j;
            }
        }

        private JObj SetAlwaysKeep(string name, bool keep)
        {
            lock (_actionLock)
            {
                name = (name ?? "").Trim().ToLowerInvariant();
                if (!Regex.IsMatch(name, @"^[a-z0-9._ +\-]{1,76}\.exe$") && !Regex.IsMatch(name, @"^[a-z0-9._ +\-]{1,80}$"))
                    throw new ApiException("invalid_name", "That process name is not valid.");
                bool changed = false;
                lock (_store.SyncRoot)
                {
                    if (keep)
                    {
                        if (!_store.Config.IgnoredApps.Any(delegate(string n) { return n.Equals(name, StringComparison.OrdinalIgnoreCase); }))
                        {
                            _store.Config.IgnoredApps.Add(name); changed = true;
                        }
                    }
                    else
                    {
                        int removed = _store.Config.IgnoredApps.RemoveAll(delegate(string n) { return n.Equals(name, StringComparison.OrdinalIgnoreCase); });
                        changed = removed > 0;
                    }
                }
                if (changed)
                {
                    _store.Save();
                    string label = CleanLabel(name);
                    OptionalAppDef def;
                    if (Rules.OptionalApps.TryGetValue(name, out def)) label = def.DisplayName;
                    if (keep) AddEvent("settings", "Always keep " + label, "Headroom will not suggest parking it.", "info");
                    else AddEvent("settings", label + " can be parked again", "Removed from your Always keep list.", "info");
                }
                return GetSnapshot();
            }
        }

        private JObj OpenLocation(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ApiException("invalid_path", "There is no file location for this process.");
            try
            {
                string target = path;
                if (!File.Exists(target) && !Directory.Exists(target))
                {
                    string parent = Path.GetDirectoryName(target) ?? "";
                    if (!Directory.Exists(parent)) throw new ApiException("not_found", "That folder no longer exists.");
                    target = parent;
                }
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "explorer.exe";
                psi.Arguments = "/select,\"" + target + "\"";
                psi.UseShellExecute = false;
                Process.Start(psi);
                return new JObj().Set("opened", true);
            }
            catch (ApiException) { throw; }
            catch (Exception ex) { throw new ApiException("open_failed", "Windows could not open that folder: " + ex.Message); }
        }

        // ============================================================== Settings

        private JObj UpdateSettings(Dictionary<string, object> p)
        {
            lock (_actionLock)
            {
                bool changed = false;
                if (p.ContainsKey("freeGoalMode"))
                {
                    string mode = JsonUtil.Str(p, "freeGoalMode", "auto").Trim().ToLowerInvariant();
                    if (mode != "auto")
                    {
                        int gb;
                        if (!int.TryParse(mode, out gb) || gb < 1 || gb > 128)
                            throw new ApiException("invalid_goal", "Choose Auto or a RAM goal between 1 and 128 GB.");
                        mode = gb.ToString();
                    }
                    if (!_store.Config.FreeGoalMode.Equals(mode, StringComparison.OrdinalIgnoreCase)) { _store.Config.FreeGoalMode = mode; changed = true; }
                }
                if (p.ContainsKey("hideToTray"))
                {
                    bool hide = JsonUtil.Bool(p, "hideToTray", true);
                    if (_store.Config.HideToTray != hide) { _store.Config.HideToTray = hide; changed = true; }
                }
                if (p.ContainsKey("xvirusEnabled"))
                {
                    bool enabled = JsonUtil.Bool(p, "xvirusEnabled", true);
                    if (_store.Config.XvirusEnabled != enabled) { _store.Config.XvirusEnabled = enabled; changed = true; }
                }
                if (p.ContainsKey("overlayEnabled"))
                {
                    bool overlay = JsonUtil.Bool(p, "overlayEnabled", true);
                    if (_store.Config.OverlayEnabled != overlay) { _store.Config.OverlayEnabled = overlay; changed = true; }
                }
                if (changed) _store.Save();
                return GetSnapshot();
            }
        }

        private JObj SaveKey(string apiKey)
        {
            lock (_actionLock)
            {
                _scanner.SaveKey(apiKey);
                AddEvent("settings", "VirusTotal key saved", "Cloud reputation checks are now on. The key is stored encrypted for your Windows account.", "good");
                return GetSnapshot();
            }
        }

        private JObj ClearKey()
        {
            lock (_actionLock)
            {
                _scanner.ClearKey();
                AddEvent("settings", "VirusTotal key removed", "File scans now use only local checks.", "info");
                return GetSnapshot();
            }
        }

        // ============================================================== Profiles and optimization

        private JObj SetProfile(string profileId)
        {
            lock (_actionLock)
            {
                ProfileDef def = Profiles.Get(profileId);
                bool changed = !_store.Config.ActiveProfile.Equals(def.Id, StringComparison.OrdinalIgnoreCase);
                _store.Config.ActiveProfile = def.Id;
                _store.Save();
                EngineScan scan = _engine.Scan(SelectedId(), false);
                _perf.ApplyProfile(def, scan.SelectedGame);
                if (changed) AddEvent("profile", "Switched to " + def.Name + " profile", def.Tagline, "good");
                return GetSnapshot();
            }
        }

        private JObj OptimizeNow()
        {
            lock (_actionLock)
            {
                ProfileDef def = Profiles.Get(_store.Config.ActiveProfile);
                GameInfo syncGame = _library.Find(SelectedId());
                ProfileApplyResult r = _perf.Optimize(def, syncGame);
                AddEvent("optimize", "Optimized for " + def.Name, r.Summary, "good");
                JObj snap = GetSnapshot();
                return new JObj().Set("summary", PerformanceCenter.ApplyResultToJson(r)).Set("snapshot", snap);
            }
        }

        private JObj CleanTempNow()
        {
            lock (_actionLock)
            {
                ProfileDef def = Profiles.Get(_store.Config.ActiveProfile);
                TempCleanSummary c = _perf.CleanTemp(def.TempAgeHours, 7000);
                string detail = CleanDetail(c, def);
                AddEvent("clean", "Cleaned temp files", detail, c.FreedBytes > 0 ? "good" : "info");
                JObj summary = new JObj().Set("freedBytes", c.FreedBytes).Set("removed", c.Removed).Set("skipped", c.Skipped).Set("ageHours", c.AgeHours).Set("detail", detail);
                return new JObj().Set("summary", summary).Set("snapshot", GetSnapshot());
            }
        }

        private JObj TempScanNow()
        {
            ProfileDef def = Profiles.Get(_store.Config.ActiveProfile);
            TempScanResult scan = _perf.ScanTemp(def.TempAgeHours, true);
            return PerformanceCenter.TempScanToJson(scan);
        }

        private JObj SetGpuPref(bool high)
        {
            lock (_actionLock)
            {
                EngineScan scan = _engine.Scan(SelectedId(), false);
                GameInfo game = scan.SelectedGame;
                if (game == null) throw new ApiException("no_game", "Choose a game first.");
                if (PerformanceCenter.GameExePaths(game).Count == 0)
                    throw new ApiException("no_exe", "This game starts from a launcher link, so Windows cannot pin it to a GPU here.");
                bool ok = PerformanceCenter.SetGameGpuPreference(game, high ? "high" : "default");
                if (!ok) throw new ApiException("gpu_pref_failed", "Windows did not accept the graphics preference.");
                HardwareInfo hw = _perf.Hardware;
                string gpuName = string.IsNullOrEmpty(hw.GameGpuName) ? "the high-performance GPU" : hw.GameGpuName;
                AddEvent("gpu", high ? game.Name + " uses " + gpuName : game.Name + " uses the Windows default GPU",
                    high ? "Saved in Windows Graphics Settings for this app." : "Removed the high-performance preference for this app.", "good");
                return GetSnapshot();
            }
        }

        private JObj RemoveXvirusEngine()
        {
            lock (_actionLock)
            {
                _scanner.Xvirus.Remove();
                AddEvent("settings", "Xvirus engine removed", "The engine files were deleted from your Headroom data folder. The next scan downloads them again.", "info");
                return GetSnapshot();
            }
        }

        // ============================================================== File scanner

        private JObj StartFileScan(string path, string scanId)
        {
            string id = _scanner.StartScan(path, scanId);
            return new JObj().Set("scanId", id);
        }

        private JObj StartUpload(string scanId, string path, string sha256)
        {
            _scanner.StartUpload(scanId, path, sha256);
            return new JObj().Set("started", true);
        }
    }
}

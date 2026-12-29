using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Headroom
{
    internal sealed class OptionalAppDef
    {
        public string DisplayName;
        public string PublisherKeyword;
        public OptionalAppDef(string displayName, string publisherKeyword)
        {
            DisplayName = displayName;
            PublisherKeyword = publisherKeyword;
        }
    }

    /// <summary>Static safety and classification knowledge. Names are lower-case image names.</summary>
    internal static class Rules
    {
        public static readonly Dictionary<string, OptionalAppDef> OptionalApps = BuildOptionalApps();
        public static readonly Dictionary<string, string> ProtectedNames = BuildProtectedNames();
        public static readonly HashSet<string> StrictSystemNames = BuildStrictSystemNames();
        public static readonly HashSet<string> ScriptTools = BuildScriptTools();
        public static readonly Dictionary<string, string> FriendlyNames = BuildFriendlyNames();

        private static Dictionary<string, OptionalAppDef> BuildOptionalApps()
        {
            Dictionary<string, OptionalAppDef> d = new Dictionary<string, OptionalAppDef>(StringComparer.OrdinalIgnoreCase);
            Action<string, string, string> add = delegate(string image, string name, string publisher)
            {
                d[image] = new OptionalAppDef(name, publisher);
            };
            add("chrome.exe", "Google Chrome", "google");
            add("msedge.exe", "Microsoft Edge", "microsoft");
            add("firefox.exe", "Mozilla Firefox", "mozilla");
            add("brave.exe", "Brave", "brave");
            add("opera.exe", "Opera", "opera");
            add("vivaldi.exe", "Vivaldi", "vivaldi");
            add("discord.exe", "Discord", "discord");
            add("slack.exe", "Slack", "slack");
            add("ms-teams.exe", "Microsoft Teams", "microsoft");
            add("teams.exe", "Microsoft Teams Classic", "microsoft");
            add("skype.exe", "Skype", "skype");
            add("zoom.exe", "Zoom Workplace", "zoom");
            add("telegram.exe", "Telegram", "telegram");
            add("whatsapp.exe", "WhatsApp", "whatsapp");
            add("signal.exe", "Signal", "signal");
            add("spotify.exe", "Spotify", "spotify");
            add("onedrive.exe", "Microsoft OneDrive", "microsoft");
            add("dropbox.exe", "Dropbox", "dropbox");
            add("googledrivefs.exe", "Google Drive", "google");
            add("creative cloud.exe", "Adobe Creative Cloud", "adobe");
            add("ccxprocess.exe", "Adobe CCXProcess", "adobe");
            add("adobeipcbroker.exe", "Adobe IPC Broker", "adobe");
            add("acrobat.exe", "Adobe Acrobat", "adobe");
            add("acrord32.exe", "Adobe Acrobat Reader", "adobe");
            add("coresync.exe", "Adobe CoreSync", "adobe");
            return d;
        }

        private static void Protect(Dictionary<string, string> d, string kind, params string[] names)
        {
            foreach (string n in names) d[n.ToLowerInvariant()] = kind;
        }

        private static Dictionary<string, string> BuildProtectedNames()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // Core Windows processes.
            Protect(d, "system",
                "system", "system idle process", "registry", "memory compression", "secure system",
                "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe",
                "lsaiso.exe", "lsm.exe", "svchost.exe", "fontdrvhost.exe", "dwm.exe", "explorer.exe",
                "spoolsv.exe", "taskhostw.exe", "taskhost.exe", "sihost.exe", "ctfmon.exe", "conhost.exe",
                "dllhost.exe", "runtimebroker.exe", "shellexperiencehost.exe", "startmenuexperiencehost.exe",
                "searchhost.exe", "searchapp.exe", "searchindexer.exe", "searchelitehost.exe", "textinputhost.exe",
                "applicationframehost.exe", "lockapp.exe", "logonui.exe", "userinit.exe", "taskmgr.exe",
                "msiexec.exe", "tiworker.exe", "trustedinstaller.exe", "wuauclt.exe", "usoclient.exe",
                "mousocoreworker.exe", "compattelrunner.exe", "devicecensus.exe", "backgroundtaskhost.exe",
                "systemsettings.exe", "smartscreen.exe", "msdtc.exe", "wlanext.exe", "wudfhost.exe",
                "searchprotocolhost.exe", "searchfilterhost.exe", "wmiprvse.exe", "winmgmt.exe", "msmpeng.exe",
                "nissrv.exe", "mpdefendercoreservice.exe", "securityhealthservice.exe", "securityhealthsystray.exe",
                "securityhealthhost.exe", "mpcmdrun.exe", "sppsvc.exe", "vssvc.exe", "dcomlaunch.exe", "sppc.dll",
                "printisolationhost.exe", "inputmethodhost.exe", "chsime.exe", "chsime.exe", "imebroker.exe",
                "gamebar.exe", "gamebarftserver.exe", "xboxgamebarwidgets.exe", "gamebarpresencewriter.exe",
                "xboxpcapp.exe", "gamingapp.exe", "xboxpctcservice.exe", "xgamehelper.exe");
            // Security products.
            Protect(d, "security",
                "avp.exe", "avpui.exe", "avgui.exe", "avastui.exe", "avastsvc.exe", "ekrn.exe", "egui.exe",
                "cb.exe", "cbdefense.exe", "repmgr.exe", "csagent.exe", "csfalconservice.exe", "falcon.exe",
                "mbam.exe", "mbamservice.exe", "malwarebytes.exe", "bdagent.exe", "vsserv.exe", "bdservicehost.exe",
                "psuamain.exe", "sophoshealth.exe", "savservice.exe", "wrsa.exe", "wrsvc.exe", "mcshield.exe",
                "mcafee.exe", "mcuicnt.exe", "nortonsecurity.exe", "ns.exe", "nis.exe", "nss.exe",
                "sentinelservice.exe", "sentinelagent.exe", "taniumclient.exe", "elastic-endpoint.exe",
                "cyserver.exe", "cyveraservice.exe", "esetservice.exe", "egui.exe", "kavfs.exe", "klnagent.exe",
                "webrootsecureanywhere.exe", "wsc_proxy.exe", "zhuandongsvc.exe", "hrsword.exe", "360tray.exe",
                "360rp.exe", "zhudongfangyu.exe", "qqpctray.exe", "qqpcrtp.exe", "hipstray.exe", "ksafe.exe");
            // Game launchers, stores, overlays and anti-cheat.
            Protect(d, "launcher",
                "steam.exe", "steamservice.exe", "steamwebhelper.exe", "gameoverlayui.exe", "steamerrorreporter.exe",
                "epicgameslauncher.exe", "epicwebhelper.exe", "eosoverlayrenderer.exe", "eosoverlayrenderer-win64-shipping.exe",
                "riotclientservices.exe", "riotclientux.exe", "riotclientuxrender.exe", "riotclientcrashhandler.exe",
                "leagueclient.exe", "leagueclientux.exe", "leagueclientuxrender.exe", "valorant.exe", "valorant-win64-shipping.exe",
                "vgtray.exe", "riotvanguard.exe", "vgc.exe", "vgm.exe",
                "battlenet.exe", "battle.net.exe", "agent.exe", "agenthelper.exe", "blizzardbrowser.exe", "battle.net helper.exe", "battle.net launcher.exe",
                "galaxyclient.exe", "galaxyclientcore.exe", "galaxyservers.exe", "galaxycommunication.exe",
                "eadesktop.exe", "eabackgroundservice.exe", "eadesktophelper.exe", "origin.exe", "link2ea.exe",
                "ubisoftconnect.exe", "upc.exe", "uplaywebcore.exe", "ubisoftgamelauncher.exe", "ubisoftconnectlauncher.exe",
                "rockstargameslauncher.exe", "rockstar games launcher.exe", "socialclubhelper.exe", "rockstarservice.exe",
                "easyanticheat.exe", "easyanticheat_eos.exe", "eaclauncher.exe", "start_protected_game.exe",
                "beservice.exe", "battleye.exe", "belauncher.exe", "bxservice.exe", "battleyelauncher.exe",
                "faceit.exe", "faceitclient.exe", "esea.exe", "eseaclient.exe", "gameguard.exe", "xigncode.exe",
                "xmag.xem", "nprotect.exe", "punkbuster.exe", "pbsvc.exe", "pbagent.exe", "fairfight.exe",
                "wargaminggamecenter.exe", "wgc.exe", "paradoxlauncher.exe", "goggalaxy.exe", "playnite.desktopapp.exe",
                "playnite.fullscreenapp.exe", "itch.exe", "itchio.exe", "humbleapp.exe", "amazon games.exe",
                "amazon games services.exe", "curseforge.exe", "overwolf.exe", "outplayed.exe", "faceitac.exe");
            // Display, audio, input and vendor helpers.
            Protect(d, "hardware",
                "audiodg.exe", "igfxem.exe", "igfxtray.exe", "igfxdevmonitor.exe", "hkcmd.exe", "rtkaudioservice64.exe",
                "rtkauaudioservice64.exe", "ravbg64.exe", "ravbg64v3.exe", "rtkngui64.exe", "wavesaudioservice.exe",
                "maxxaudio service.exe", "maxxaudioservice.exe", "nahimic.service.exe", "nahimicsvc64.exe", "nahimicservice.exe",
                "nvcontainer.exe", "nvdisplay.container.exe", "nvsphelper64.exe", "nvidia share.exe", "nvidia web helper.exe",
                "nvidia geforce experience.exe", "nvngx_update.exe", "nvcplui.exe", "nvtoppsd.exe", "nvidia app.exe",
                "radeonsoftware.exe", "amdrsserv.exe", "amdrssrcagent.exe", "amdow.exe", "atiesrxx.exe", "cncmd.exe",
                "amdnoiseupression.exe", "amdfendrsr.exe", "amdsoftware.exe", "amdrps.exe",
                "razer synapse.exe", "razer synapse 3.exe", "razer synapse service.exe", "razer central.exe", "razercentral.exe",
                "razerchromaservice.exe", "rzrhelper.exe",
                "lghub.exe", "lghub_agent.exe", "lghub_updater.exe", "logioptionsplus.exe", "logioptionsplus_agent.exe",
                "logioverlay.exe", "icue.exe", "icue3.exe", "corsairservice.exe", "corsair.exe", "cue3launcher.exe",
                "armourycrate.exe", "armourycrate.service.exe", "armoury crate service.exe", "aura service.exe", "lightingservice.exe",
                "steelseriesgg.exe", "steelseries engine 3.exe", "voicemod.exe", "voicemodservice.exe", "wavelink.exe",
                "asus_framework.exe", "asusoptimizedservice.exe", "msi centerservice.exe", "mysticklight.exe",
                "fancontrol.exe", "msiafterburner.exe", "rivatuner.exe", "rtss.exe", "rtsshooksloader.exe",
                "presentmon.exe", "gamepp.exe", "gigabyteinformation.exe", "gcc.exe");
            // Headroom and the shared WebView2 runtime.
            Protect(d, "self", "headroom.exe");
            Protect(d, "runtime", "msedgewebview2.exe");
            return d;
        }

        private static HashSet<string> BuildStrictSystemNames()
        {
            return new HashSet<string>(new string[] {
                "svchost.exe", "lsass.exe", "csrss.exe", "winlogon.exe", "services.exe", "smss.exe",
                "wininit.exe", "spoolsv.exe", "taskhostw.exe", "dwm.exe", "fontdrvhost.exe", "lsm.exe",
                "lsaiso.exe", "sihost.exe", "ctfmon.exe", "conhost.exe", "explorer.exe"
            }, StringComparer.OrdinalIgnoreCase);
        }

        private static HashSet<string> BuildScriptTools()
        {
            return new HashSet<string>(new string[] {
                "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe", "mshta.exe", "cmd.exe",
                "rundll32.exe", "regsvr32.exe", "certutil.exe", "bitsadmin.exe", "installutil.exe", "msbuild.exe",
                "regasm.exe", "regsvcs.exe", "forfiles.exe"
            }, StringComparer.OrdinalIgnoreCase);
        }

        private static Dictionary<string, string> BuildFriendlyNames()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            d["svchost.exe"] = "Windows Service Host";
            d["explorer.exe"] = "Windows Explorer";
            d["dwm.exe"] = "Desktop Window Manager";
            d["conhost.exe"] = "Console Window Host";
            d["csrss.exe"] = "Client Server Runtime";
            d["winlogon.exe"] = "Windows Logon";
            d["lsass.exe"] = "Local Security Authority";
            d["services.exe"] = "Service Control Manager";
            d["taskhostw.exe"] = "Task Host";
            d["runtimebroker.exe"] = "Runtime Broker";
            d["searchhost.exe"] = "Windows Search";
            d["searchindexer.exe"] = "Windows Indexer";
            d["smss.exe"] = "Session Manager";
            d["wininit.exe"] = "Windows Start-up";
            d["spoolsv.exe"] = "Print Spooler";
            d["sihost.exe"] = "Shell Infrastructure Host";
            d["ctfmon.exe"] = "CTF Loader";
            d["dllhost.exe"] = "COM Surrogate";
            d["audiodg.exe"] = "Windows Audio Device Graph";
            d["registry"] = "Registry";
            d["memory compression"] = "Memory Compression";
            d["system"] = "System";
            d["system idle process"] = "System Idle Process";
            d["msmpeng.exe"] = "Microsoft Defender Antivirus";
            d["nissrv.exe"] = "Microsoft Defender Service";
            d["securityhealthsystray.exe"] = "Windows Security Tray";
            d["securityhealthservice.exe"] = "Windows Security Service";
            d["steamwebhelper.exe"] = "Steam Web Helper";
            d["gameoverlayui.exe"] = "Steam Overlay";
            d["applicationframehost.exe"] = "Application Frame Host";
            d["shellexperiencehost.exe"] = "Windows Shell Experience";
            d["startmenuexperiencehost.exe"] = "Windows Start Menu";
            d["textinputhost.exe"] = "Windows Input Experience";
            return d;
        }

        public static bool IsUnderDirectory(string path, string dir)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(dir)) return false;
            try
            {
                string p = Path.GetFullPath(path).TrimEnd('\\');
                string d = Path.GetFullPath(dir).TrimEnd('\\');
                if (p.Equals(d, StringComparison.OrdinalIgnoreCase)) return true;
                return p.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static string WindowsDir()
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        }

        public static bool IsUnderSystemDir(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string win = WindowsDir();
            return IsUnderDirectory(path, Path.Combine(win, "System32")) || IsUnderDirectory(path, Path.Combine(win, "SysWOW64"));
        }

        public static bool IsUnderWindows(string path)
        {
            return IsUnderDirectory(path, WindowsDir());
        }

        public static bool IsUnderProgramFiles(string path)
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            return IsUnderDirectory(path, pf) || IsUnderDirectory(path, pf86);
        }

        public static bool IsUserWritableLocation(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (IsUnderWindows(path) || IsUnderProgramFiles(path)) return false;
            return true;
        }

        public static bool IsRiskFolder(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string p = path.ToLowerInvariant();
            if (p.StartsWith(Path.GetTempPath().TrimEnd('\\').ToLowerInvariant())) return true;
            if (p.IndexOf("\\windows\\temp\\", StringComparison.Ordinal) >= 0) return true;
            if (p.IndexOf("\\downloads\\", StringComparison.Ordinal) >= 0) return true;
            if (p.IndexOf("\\inetcache\\", StringComparison.Ordinal) >= 0) return true;
            if (p.IndexOf("\\users\\public\\", StringComparison.Ordinal) >= 0) return true;
            if (p.IndexOf("\\appdata\\local\\temp\\", StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        public static bool IsDownloadsFolder(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            return path.IndexOf("\\downloads\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsLauncherOrGamePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string p = path.ToLowerInvariant();
            string[] markers = new string[] {
                "\\steamapps\\common\\", "\\epic games\\", "\\riot games\\", "\\battle.net\\", "\\gog games\\",
                "\\gog galaxy\\games\\", "\\xboxgames\\", "\\ubisoft game launcher\\games\\", "\\ea games\\",
                "\\electronic arts\\", "\\amazon games\\", "\\itch\\apps\\", "\\rockstar games\\"
            };
            foreach (string m in markers) { if (p.IndexOf(m, StringComparison.Ordinal) >= 0) return true; }
            return false;
        }

        public static readonly Regex HiddenOrEncoded = new Regex(
            @"(?i)(?:\s[-/](?:e|en|enc|encodedcommand|ec)\s+[A-Za-z0-9+/=]{12,}|\s[-/](?:w|win|windowstyle)\s+hidden\b|frombase64string|downloadstring|invoke-expression|\biex\s*\(|\bcertutil(?:\.exe)?\b[^\r\n]*(?:-decode|-decodehex|-urlcache))",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static readonly Regex LivingOffLand = new Regex(
            @"(?i)(?:\bmshta(?:\.exe)?\s+https?://|\bregsvr32(?:\.exe)?\b[^\r\n]*(?:/i:https?://|scrobj\.dll)|\brundll32(?:\.exe)?\s+javascript:|\bbitsadmin(?:\.exe)?\b[^\r\n]*/transfer|\bwscript(?:\.exe)?\s+//e:jscript|\bmsbuild(?:\.exe)?\b[^\r\n]*\.proj)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
    }
}

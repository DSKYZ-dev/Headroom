using System;
using System.Collections.Generic;

namespace Headroom
{
    /// <summary>One optimization profile. Values are applied by ProcessEngine, PerformanceCenter, and the tray menu.</summary>
    internal sealed class ProfileDef
    {
        public string Id = "standard";
        public string Name = "Standard";
        public string Tagline = "";
        public string Icon = "monitor";
        public int GoalPercent = 25;
        public bool GpuHighPerf = false;
        public bool GameMode = false;
        public bool BoostGame = false;
        public bool KeepWorkApps = false;
        public int TempAgeHours = 72;
        public bool AutoCleanBeforePlay = false;
        public string TempCleanLabel = "Safe clean";
    }

    internal static class Profiles
    {
        public const string StandardId = "standard";
        public const string GamingId = "gaming";
        public const string DevelopingId = "developing";

        public static readonly ProfileDef Standard = new ProfileDef
        {
            Id = StandardId,
            Name = "Standard",
            Tagline = "Balanced for everyday work and play.",
            Icon = "monitor",
            GoalPercent = 25,
            GpuHighPerf = false,
            GameMode = false,
            BoostGame = false,
            KeepWorkApps = false,
            TempAgeHours = 72,
            AutoCleanBeforePlay = false,
            TempCleanLabel = "Safe clean (older than 3 days)"
        };

        public static readonly ProfileDef Gaming = new ProfileDef
        {
            Id = GamingId,
            Name = "Gaming",
            Tagline = "Frees more RAM and sends your game to the fastest GPU.",
            Icon = "gamepad",
            GoalPercent = 40,
            GpuHighPerf = true,
            GameMode = true,
            BoostGame = true,
            KeepWorkApps = false,
            TempAgeHours = 1,
            AutoCleanBeforePlay = true,
            TempCleanLabel = "Deep clean (older than 1 hour)"
        };

        public static readonly ProfileDef Developing = new ProfileDef
        {
            Id = DevelopingId,
            Name = "Developing",
            Tagline = "Keeps browsers and chat open so docs and teammates stay close.",
            Icon = "code",
            GoalPercent = 25,
            GpuHighPerf = false,
            GameMode = false,
            BoostGame = false,
            KeepWorkApps = true,
            TempAgeHours = 24,
            AutoCleanBeforePlay = false,
            TempCleanLabel = "Safe clean (older than 1 day)"
        };

        public static readonly ProfileDef[] All = new ProfileDef[] { Standard, Gaming, Developing };

        /// <summary>Apps a Developing user normally needs open: browsers, chat, and call tools.</summary>
        private static readonly HashSet<string> WorkApps = new HashSet<string>(new string[] {
            "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "vivaldi.exe",
            "discord.exe", "slack.exe", "ms-teams.exe", "teams.exe", "skype.exe", "zoom.exe",
            "telegram.exe", "whatsapp.exe", "signal.exe"
        }, StringComparer.OrdinalIgnoreCase);

        public static string Normalize(string id)
        {
            string v = (id ?? "").Trim().ToLowerInvariant();
            if (v == GamingId) return GamingId;
            if (v == DevelopingId) return DevelopingId;
            return StandardId;
        }

        public static ProfileDef Get(string id)
        {
            string v = Normalize(id);
            if (v == GamingId) return Gaming;
            if (v == DevelopingId) return Developing;
            return Standard;
        }

        public static bool KeepsApp(string profileId, string appKey)
        {
            if (string.IsNullOrEmpty(appKey)) return false;
            return Get(profileId).KeepWorkApps && WorkApps.Contains(appKey);
        }
    }
}

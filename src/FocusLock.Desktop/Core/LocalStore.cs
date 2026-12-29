using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace FocusLock.Desktop.Core
{
    public static class LocalStore
    {
        private static readonly object SyncLock = new object();
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        public static readonly string AppDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FocusLock"
        );
        public static readonly string StateFilePath = Path.Combine(AppDataDir, "state.json");
        public static readonly string WatchdogStatePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "FocusLock",
            "watchdog_guard.json"
        );

        public static AppStateData Current { get; private set; } = new AppStateData();

        public static void Load()
        {
            lock (SyncLock)
            {
                try
                {
                    Directory.CreateDirectory(AppDataDir);
                    if (File.Exists(StateFilePath))
                    {
                        var text = File.ReadAllText(StateFilePath);
                        var loaded = Json.Deserialize<AppStateData>(text);
                        if (loaded != null) Current = loaded;
                    }
                    else
                    {
                        SeedDefaults(Current);
                    }
                }
                catch
                {
                    Current = new AppStateData();
                    SeedDefaults(Current);
                }

                EnsureNonNullCollections(Current);
                RolloverUsageDateIfNeeded();
                EnforceMonotonicProExpiry();
                Save();
            }
        }

        private static void SeedDefaults(AppStateData s)
        {
            s.AppRules = new List<AppRule>
            {
                new AppRule { ProcessName = "discord", DisplayName = "Discord", Category = "DISTRACTING", BlockedInFocus = true },
                new AppRule { ProcessName = "steam", DisplayName = "Steam", Category = "DISTRACTING", BlockedInFocus = true },
                new AppRule { ProcessName = "epicgameslauncher", DisplayName = "Epic Games", Category = "DISTRACTING", BlockedInFocus = true },
                new AppRule { ProcessName = "telegram", DisplayName = "Telegram", Category = "DISTRACTING", BlockedInFocus = true },
                new AppRule { ProcessName = "whatsapp", DisplayName = "WhatsApp", Category = "DISTRACTING", BlockedInFocus = true },
                new AppRule { ProcessName = "spotify", DisplayName = "Spotify", Category = "NEUTRAL", BlockedInFocus = false }
            };
            s.WebsiteRules = new List<WebsiteRule>
            {
                new WebsiteRule { Pattern = "instagram.com", IsKeyword = false, Enabled = true },
                new WebsiteRule { Pattern = "facebook.com", IsKeyword = false, Enabled = true },
                new WebsiteRule { Pattern = "reddit.com", IsKeyword = false, Enabled = true },
                new WebsiteRule { Pattern = "x.com", IsKeyword = false, Enabled = true },
                new WebsiteRule { Pattern = "netflix.com", IsKeyword = false, Enabled = true }
            };
            s.Schedules = new List<ScheduleItem>
            {
                new ScheduleItem
                {
                    Id = 1,
                    Name = "Morning Deep Study",
                    StartMinutesOfDay = 8 * 60,
                    EndMinutesOfDay = 10 * 60,
                    DaysMask = ScheduleMath.MaskEveryDay,
                    IsEnabled = false,
                    IsStrict = false,
                    AlarmReminderEnabled = true,
                    AlarmThemeKey = "KEEP_GOING",
                    AlarmMusicKey = "ROCKY_PULSE",
                    BlockedProcesses = new List<string> { "discord", "steam", "telegram" }
                }
            };
        }

        private static void EnsureNonNullCollections(AppStateData s)
        {
            if (s.AppRules == null) s.AppRules = new List<AppRule>();
            if (s.WebsiteRules == null) s.WebsiteRules = new List<WebsiteRule>();
            if (s.BrowserStudySites == null) s.BrowserStudySites = new List<string>();
            if (s.Schedules == null) s.Schedules = new List<ScheduleItem>();
            if (s.YouTubeStudy == null) s.YouTubeStudy = new YouTubeStudyConfig();
            if (s.ShortForm == null) s.ShortForm = new ShortFormConfig();
            if (s.Sessions == null) s.Sessions = new List<FocusSessionRecord>();
            if (s.TodayProcessUsageMs == null) s.TodayProcessUsageMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            if (s.TodayProcessLaunches == null) s.TodayProcessLaunches = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (s.SkippedScheduleKeys == null) s.SkippedScheduleKeys = new List<string>();
            if (s.ScheduleSnoozeCounts == null) s.ScheduleSnoozeCounts = new Dictionary<string, int>();
            if (s.FiredAlarmTokens == null) s.FiredAlarmTokens = new List<string>();
        }

        public static void RolloverUsageDateIfNeeded()
        {
            string today = ScheduleMath.TodayKey();
            if (Current.UsageDateKey != today)
            {
                Current.UsageDateKey = today;
                Current.TodayProcessUsageMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                Current.TodayProcessLaunches = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                Current.TodayBlockedAttempts = 0;
            }
        }

        public static void EnforceMonotonicProExpiry()
        {
            long now = ScheduleMath.NowUnixMs();
            if (now > Current.MonotonicHighWaterMs) Current.MonotonicHighWaterMs = now;
            if (Current.IsProUnlocked && Current.ProDurationDays > 0 && Current.ProUnlockedAtMs > 0)
            {
                long expiresAt = Current.ProUnlockedAtMs + Current.ProDurationDays * 86_400_000L;
                if (Current.MonotonicHighWaterMs > expiresAt)
                {
                    Current.IsProUnlocked = false;
                    Current.ProPlanType = "FREE";
                    Current.ProCouponCode = "";
                    Current.ProUnlockedAtMs = 0;
                    Current.ProDurationDays = 0;
                }
            }
        }

        public static void Save()
        {
            lock (SyncLock)
            {
                try
                {
                    Directory.CreateDirectory(AppDataDir);
                    string tmp = StateFilePath + ".tmp";
                    File.WriteAllText(tmp, Json.Serialize(Current));
                    if (File.Exists(StateFilePath)) File.Delete(StateFilePath);
                    File.Move(tmp, StateFilePath);
                }
                catch { }
            }
        }

        public static void WriteWatchdogGuard(bool strictActive, string exePath)
        {
            try
            {
                string dir = Path.GetDirectoryName(WatchdogStatePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var payload = new Dictionary<string, object>
                {
                    { "strictActive", strictActive },
                    { "uninstallProtection", Current.UninstallProtectionEnabled },
                    { "desktopExePath", exePath ?? "" },
                    { "updatedAtMs", ScheduleMath.NowUnixMs() }
                };
                File.WriteAllText(WatchdogStatePath, Json.Serialize(payload));
            }
            catch { }
        }
    }
}

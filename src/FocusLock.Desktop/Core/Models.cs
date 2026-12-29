using System;
using System.Collections.Generic;

namespace FocusLock.Desktop.Core
{
    public static class FocusModeConst
    {
        public const string Countdown = "COUNTDOWN";
        public const string Stopwatch = "STOPWATCH";
        public const string Pomodoro = "POMODORO";
    }

    public enum TimerPhase { Idle, Focus, ShortBreak, LongBreak }

    public enum AdminAccessRole { None, Owner, SubAdmin, SubAdminSuspended }

    public class AppRule
    {
        public string ProcessName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Category { get; set; } = "DISTRACTING"; // DISTRACTING, NEUTRAL, PRODUCTIVE
        public bool BlockedAlways { get; set; }
        public bool BlockedInFocus { get; set; } = true;
        public int DailyLimitMinutes { get; set; }
        public int DailyLaunchLimit { get; set; }
        public bool StrictLimit { get; set; }
    }

    public class WebsiteRule
    {
        public string Pattern { get; set; } = "";
        public bool IsKeyword { get; set; }
        public bool Enabled { get; set; } = true;
    }

    public class ScheduleItem
    {
        public long Id { get; set; }
        public string Name { get; set; } = "Study Schedule";
        public int StartMinutesOfDay { get; set; } = 10 * 60;
        public int EndMinutesOfDay { get; set; } = 12 * 60;
        public int DaysMask { get; set; } = 127; // Bit 0 = Mon ... Bit 6 = Sun
        public bool IsEnabled { get; set; } = true;
        public bool IsStrict { get; set; }
        public bool BlockReelsShorts { get; set; } = true;
        public bool YoutubeStudyMode { get; set; }
        public string TagName { get; set; } = "Study";
        public int BreakMinutes { get; set; } = 10;
        public int BreakCount { get; set; } = 3;
        public bool AlarmReminderEnabled { get; set; } = true;
        public string AlarmThemeKey { get; set; } = "KEEP_GOING";
        public string AlarmMusicKey { get; set; } = "ROCKY_PULSE";
        public List<string> BlockedProcesses { get; set; } = new List<string>();
    }

    public class YouTubeStudyConfig
    {
        public bool Enabled { get; set; }
        public bool AlwaysOn { get; set; }
        public bool StrictStudyOnly { get; set; } = true;
        public bool BlockHomeFeed { get; set; }
        public List<string> BlockedCategories { get; set; } = new List<string>
        {
            "GAMING", "ENTERTAINMENT", "MOVIES_ANIME", "MUSIC", "SPORTS", "NEWS_GOSSIP"
        };
        public List<string> AllowedKeywords { get; set; } = new List<string>
        {
            "Physics Wallah", "Mohit Tyagi", "MathonGo", "Eduniti", "Khan Academy", "3Blue1Brown", "NCERT", "JEE"
        };
        public List<string> BlockedKeywords { get; set; } = new List<string>();
    }

    public class ShortFormConfig
    {
        public bool BlockYouTubeShorts { get; set; } = true;
        public bool BlockInstagramReels { get; set; } = true;
        public bool BlockFacebookReels { get; set; } = true;
        public bool BlockTikTok { get; set; } = true;
    }

    public class FocusSessionRecord
    {
        public string DateKey { get; set; } = "";
        public string Label { get; set; } = "Study";
        public string Mode { get; set; } = FocusModeConst.Countdown;
        public int DurationSeconds { get; set; }
        public long StartedAtMs { get; set; }
        public long EndedAtMs { get; set; }
    }

    public class PlannedSessionSelection
    {
        public string Mode { get; set; } = FocusModeConst.Countdown;
        public int PlannedIntervalMinutes { get; set; }
        public int TimerDurationMinutes { get; set; }
        public int PomodoroWorkMinutes { get; set; } = 25;
        public int PomodoroBreakMinutes { get; set; } = 5;
        public int PomodoroReps { get; set; } = 1;
    }

    public class ActiveTimerState
    {
        public bool IsActive { get; set; }
        public bool IsRunning { get; set; }
        public string Mode { get; set; } = FocusModeConst.Countdown;
        public TimerPhase Phase { get; set; } = TimerPhase.Idle;
        public string Label { get; set; } = "Study";
        public long PlannedDurationMs { get; set; }
        public long MinStrictDurationMs { get; set; }
        public long ElapsedMs { get; set; }
        public long RemainingMs { get; set; }
        public bool StrictMode { get; set; }
        public bool UltraFocus { get; set; }
        public bool SessionYoutubeStudyMode { get; set; }
        public List<string> SessionBlockedProcesses { get; set; } = new List<string>();
        public int PomodoroCycle { get; set; } = 1;
        public int PomodoroTotalCycles { get; set; } = 4;
        public int WorkMinutes { get; set; } = 25;
        public int ShortBreakMinutes { get; set; } = 5;
        public string AmbientSoundKey { get; set; } = "NONE";
        public bool IsMuted { get; set; }

        public bool IsBreakActive => IsActive && (Phase == TimerPhase.ShortBreak || Phase == TimerPhase.LongBreak);
        public bool IsFocusBlockingActive => IsActive && Phase == TimerPhase.Focus;

        public bool IsStrictQuitLocked
        {
            get
            {
                if (!IsActive || !StrictMode) return false;
                if (Mode == FocusModeConst.Stopwatch)
                    return MinStrictDurationMs > 0 && ElapsedMs < MinStrictDurationMs;
                if (Mode == FocusModeConst.Pomodoro)
                    return (PomodoroCycle < PomodoroTotalCycles) || IsBreakActive || RemainingMs > 0;
                return IsBreakActive || RemainingMs > 0;
            }
        }

        public long StrictLockRemainingMs
        {
            get
            {
                if (!IsStrictQuitLocked) return 0;
                if (Mode == FocusModeConst.Stopwatch)
                    return Math.Max(0, MinStrictDurationMs - ElapsedMs);
                return Math.Max(0, RemainingMs);
            }
        }
    }

    public class BrowserInstallStatus
    {
        public string BrowserName { get; set; } = "";
        public string Engine { get; set; } = "Chromium"; // Chromium or Firefox
        public bool IsInstalledOnPc { get; set; }
        public bool PolicyApplied { get; set; }
        public bool ExtensionLiveConnected { get; set; }
        public string Detail { get; set; } = "";
    }

    public class AlarmThemePreset
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public string Quote { get; set; }
        public string TopHex { get; set; }
        public string MidHex { get; set; }
        public string BotHex { get; set; }

        public static readonly List<AlarmThemePreset> All = new List<AlarmThemePreset>
        {
            new AlarmThemePreset { Key = "KEEP_GOING", Title = "Running Track", Quote = "Keep going,\nyou know\nyou're gonna make it.", TopHex = "#B3532B", MidHex = "#9E4420", BotHex = "#6B2A12" },
            new AlarmThemePreset { Key = "NO_TOMORROW", Title = "No Tomorrow", Quote = "There is no tomorrow", TopHex = "#465261", MidHex = "#2D3642", BotHex = "#14181F" },
            new AlarmThemePreset { Key = "BRO_STUDY", Title = "Bro Go Study", Quote = "Bro, go study!!", TopHex = "#3A5A80", MidHex = "#28425E", BotHex = "#152230" },
            new AlarmThemePreset { Key = "PROVE_WRONG", Title = "Prove Them Wrong", Quote = "TIME TO PROVE\nTHEM WRONG", TopHex = "#5B4C96", MidHex = "#8C537A", BotHex = "#1E132B" },
            new AlarmThemePreset { Key = "STUDY_HARD", Title = "Cozy Desk", Quote = "Study hard, so you don't have\nto worry about results.", TopHex = "#2B221C", MidHex = "#4A3122", BotHex = "#120E0B" },
            new AlarmThemePreset { Key = "ALWAYS_WIN", Title = "I Always Win", Quote = "\"I Always Win\"", TopHex = "#36393D", MidHex = "#232528", BotHex = "#101113" },
            new AlarmThemePreset { Key = "EYES_ON_PRIZE", Title = "Emerald Aurora", Quote = "Your dream goal\nwon't wait.\nLock in.", TopHex = "#0A241E", MidHex = "#135E3A", BotHex = "#06100B" },
            new AlarmThemePreset { Key = "SILENT_GRIND", Title = "Midnight Stars", Quote = "Work in silence.\nLet your results\nmake the noise.", TopHex = "#081428", MidHex = "#132C4A", BotHex = "#040911" },
            new AlarmThemePreset { Key = "ONE_MORE_HOUR", Title = "Golden Sunrise", Quote = "One focused hour\nbeats ten distracted ones.", TopHex = "#4A2511", MidHex = "#8F4918", BotHex = "#1C0E06" },
            new AlarmThemePreset { Key = "NO_EXCUSES", Title = "Crimson Discipline", Quote = "DISCIPLINE\nOVER MOOD.\nEVERY DAY.", TopHex = "#4A1016", MidHex = "#7A1922", BotHex = "#180507" }
        };

        public static AlarmThemePreset FromKey(string key)
        {
            foreach (var p in All) if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) return p;
            return All[0];
        }
    }

    public class AppStateData
    {
        public bool FirstStartupExtensionsInstalled { get; set; }
        public int DailyFocusGoalMinutes { get; set; } = 120;
        public string SelectedTagName { get; set; } = "Study";
        public string AmbientSoundKey { get; set; } = "NONE";
        public bool UltraStrictDefault { get; set; }
        public bool UltraBlockNotifications { get; set; }
        public bool UltraBlockDesktopEscape { get; set; }
        public bool UninstallProtectionEnabled { get; set; }
        public bool BlockAdultSites { get; set; } = true;
        public bool BrowserStudyModeEnabled { get; set; }
        public long TimedStrictLockUntilMs { get; set; }
        public bool IsProUnlocked { get; set; }
        public string ProPlanType { get; set; } = "FREE";
        public string ProCouponCode { get; set; } = "";
        public long ProUnlockedAtMs { get; set; }
        public int ProDurationDays { get; set; }
        public long MonotonicHighWaterMs { get; set; }

        // Firebase Google Auth (persisted refresh token for seamless sign-in)
        public string CloudUid { get; set; } = "";
        public string CloudEmail { get; set; } = "";
        public string CloudDisplayName { get; set; } = "";
        public string FirebaseIdToken { get; set; } = "";
        public string FirebaseRefreshToken { get; set; } = "";

        public List<AppRule> AppRules { get; set; } = new List<AppRule>();
        public List<WebsiteRule> WebsiteRules { get; set; } = new List<WebsiteRule>();
        public List<string> BrowserStudySites { get; set; } = new List<string>
        {
            "ncert.nic.in", "khanacademy.org", "wikipedia.org", "stackoverflow.com", "github.com", "pw.live", "docs.microsoft.com"
        };
        public List<ScheduleItem> Schedules { get; set; } = new List<ScheduleItem>();
        public YouTubeStudyConfig YouTubeStudy { get; set; } = new YouTubeStudyConfig();
        public ShortFormConfig ShortForm { get; set; } = new ShortFormConfig();
        public List<FocusSessionRecord> Sessions { get; set; } = new List<FocusSessionRecord>();

        // Usage & daily counters keyed by yyyy-MM-dd
        public string UsageDateKey { get; set; } = "";
        public Dictionary<string, long> TodayProcessUsageMs { get; set; } = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> TodayProcessLaunches { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public int TodayBlockedAttempts { get; set; }
        public List<string> SkippedScheduleKeys { get; set; } = new List<string>();
        public Dictionary<string, int> ScheduleSnoozeCounts { get; set; } = new Dictionary<string, int>();
        public List<string> FiredAlarmTokens { get; set; } = new List<string>();
        public long PendingSnoozeScheduleId { get; set; } = -1;
        public long PendingSnoozeTriggerMs { get; set; }
    }

    public class CouponRecord
    {
        public string Code { get; set; } = "";
        public bool Active { get; set; }
        public bool Used { get; set; }
        public string PlanType { get; set; } = "MONTHLY";
        public int DurationDays { get; set; } = 30;
        public string Note { get; set; } = "";
        public string CreatedBy { get; set; } = "";
        public string UsedByEmail { get; set; } = "";
        public long CreatedAtMs { get; set; }
    }

    public class AdminInviteRecord
    {
        public string Code { get; set; } = "";
        public bool Active { get; set; }
        public bool Used { get; set; }
        public int InitialCredits { get; set; } = 5;
        public string Note { get; set; } = "";
        public string UsedByEmail { get; set; } = "";
    }

    public class SubAdminRecord
    {
        public string Uid { get; set; } = "";
        public string Email { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public bool Active { get; set; }
        public int Credits { get; set; }
        public int CouponsCreatedCount { get; set; }
    }
}

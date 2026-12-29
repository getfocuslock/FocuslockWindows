using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FocusLock.Desktop.Core
{
    public static class DesktopBlockerEngine
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("kernel32.dll")]
        private static extern uint SetThreadExecutionState(uint esFlags);

        private const int SW_MINIMIZE = 6;
        private const uint ES_DISPLAY_REQUIRED = 0x00000002;
        private const uint ES_SYSTEM_REQUIRED = 0x00000001;
        private const uint ES_CONTINUOUS = 0x80000000;

        public static ActiveTimerState Timer { get; private set; } = new ActiveTimerState();

        private static CancellationTokenSource _cts;
        private static readonly Dictionary<string, long> SnoozedUntilMs = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static long _lastBlockPopupMs;
        private static string _lastForegroundProc = "";
        private static long _lastTickMs;
        private static long _sessionWallStartMs;
        private static int _totalPomodoroFocusedSec;
        private static long _lastUsageSaveMs;

        public static bool IsAlarmPopupOpen { get; set; }

        public static event Action TimerStateChanged;
        public static event Action<string, string, string, bool> AppBlockedRequested; // proc, displayName, reason, allowSnooze
        public static event Action<ScheduleItem, int> ScheduleAlarmTriggered;
        public static event Action<string, int> SessionCompleted; // label, totalMinutes

        private static readonly HashSet<string> EssentialSystemProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "focuslock", "explorer", "shellexperiencehost", "searchhost", "startmenuexperiencehost",
            "dwm", "csrss", "winlogon", "lockapp", "applicationframehost", "sihost", "ctfmon", "idle", "system"
        };

        private static readonly HashSet<string> BrowserProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "chrome", "msedge", "brave", "firefox", "opera", "vivaldi", "iexplore"
        };

        private static readonly HashSet<string> StrictTamperProcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "taskmgr", "regedit", "mmc", "procexp", "procexp64", "processhacker"
        };

        public static void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            _lastTickMs = ScheduleMath.NowUnixMs();

            LocalExtensionBridge.BuildPolicyProvider = BuildExtensionPolicy;
            LocalExtensionBridge.Start();

            Task.Run(() => EngineLoop(_cts.Token));
        }

        public static void Stop()
        {
            try { _cts?.Cancel(); } catch { }
            _cts = null;
            AudioSynthEngine.StopAmbient();
            AudioSynthEngine.StopAlarm();
            LocalExtensionBridge.Stop();
            try { SetThreadExecutionState(ES_CONTINUOUS); } catch { }
        }

        public static void WakeDisplayForAlarm()
        {
            try { SetThreadExecutionState(ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED); } catch { }
        }

        public static List<ScheduleItem> GetEffectiveActiveSchedules(DateTime? nowOpt = null)
        {
            var now = nowOpt ?? DateTime.Now;
            string today = now.ToString("yyyy-MM-dd");
            var skipped = LocalStore.Current.SkippedScheduleKeys;
            return LocalStore.Current.Schedules
                .Where(s => ScheduleMath.IsScheduleActiveNow(s, now) && !skipped.Contains($"{today}:{s.Id}"))
                .ToList();
        }

        public static bool IsStrictModeActiveNow()
        {
            if (Timer.IsStrictQuitLocked) return true;
            if (LocalStore.Current.TimedStrictLockUntilMs > ScheduleMath.NowUnixMs()) return true;
            return GetEffectiveActiveSchedules().Any(s => s.IsStrict);
        }

        public static bool IsYouTubeStudyModeActiveNow()
        {
            var activeSchedules = GetEffectiveActiveSchedules();
            if (activeSchedules.Any(s => s.YoutubeStudyMode)) return true;
            if (Timer.IsFocusBlockingActive && Timer.SessionYoutubeStudyMode) return true;
            var yt = LocalStore.Current.YouTubeStudy;
            if (!yt.Enabled) return false;
            return yt.AlwaysOn || Timer.IsFocusBlockingActive || LocalStore.Current.TimedStrictLockUntilMs > ScheduleMath.NowUnixMs();
        }

        public static void GrantFiveMinuteSnooze(string procName)
        {
            if (IsStrictModeActiveNow()) return;
            SnoozedUntilMs[procName] = ScheduleMath.NowUnixMs() + 5 * 60_000L;
        }

        public static void StartFocusSession(
            string mode,
            string label,
            int durationMinutes,
            int minStrictDurationMinutes = 0,
            int shortBreakMinutes = 5,
            int totalCycles = 4,
            bool strictMode = false,
            bool ultraFocus = false,
            bool sessionYoutubeStudyMode = false,
            List<string> sessionBlockedProcesses = null,
            string ambientSoundKey = "NONE")
        {
            int safeDur = Math.Max(1, Math.Min(720, durationMinutes));
            int safeBreak = Math.Max(1, Math.Min(60, shortBreakMinutes));
            int safeCycles = Math.Max(1, Math.Min(48, totalCycles));
            long plannedMs = mode == FocusModeConst.Stopwatch ? 0L : safeDur * 60_000L;
            long minStrictMs = (strictMode && minStrictDurationMinutes > 0) ? minStrictDurationMinutes * 60_000L : 0L;

            _sessionWallStartMs = ScheduleMath.NowUnixMs();
            _totalPomodoroFocusedSec = 0;

            Timer = new ActiveTimerState
            {
                IsActive = true,
                IsRunning = true,
                Mode = mode,
                Phase = TimerPhase.Focus,
                Label = string.IsNullOrWhiteSpace(label) ? "Study" : label.Trim(),
                PlannedDurationMs = plannedMs,
                MinStrictDurationMs = minStrictMs,
                ElapsedMs = 0,
                RemainingMs = plannedMs,
                StrictMode = strictMode,
                UltraFocus = ultraFocus,
                SessionYoutubeStudyMode = sessionYoutubeStudyMode,
                SessionBlockedProcesses = sessionBlockedProcesses ?? new List<string>(),
                PomodoroCycle = 1,
                PomodoroTotalCycles = safeCycles,
                WorkMinutes = safeDur,
                ShortBreakMinutes = safeBreak,
                AmbientSoundKey = ambientSoundKey ?? "NONE",
                IsMuted = false
            };

            AudioSynthEngine.PlayChime();
            AudioSynthEngine.StartAmbient(Timer.AmbientSoundKey, Timer.IsMuted);
            LocalStore.WriteWatchdogGuard(IsStrictModeActiveNow(), Process.GetCurrentProcess().MainModule.FileName);
            TimerStateChanged?.Invoke();
        }

        public static void StartPlannedScheduleSession(ScheduleItem schedule, PlannedSessionSelection sel)
        {
            int plannedMin = Math.Max(5, Math.Min(720, sel.PlannedIntervalMinutes));
            bool strict = schedule.IsStrict;
            string label = string.IsNullOrWhiteSpace(schedule.TagName) ? schedule.Name : schedule.TagName;
            string ambient = LocalStore.Current.AmbientSoundKey;

            if (sel.Mode == FocusModeConst.Pomodoro)
            {
                int w = Math.Max(10, Math.Min(90, sel.PomodoroWorkMinutes));
                int b = Math.Max(1, Math.Min(30, sel.PomodoroBreakMinutes));
                int minReps = ScheduleMath.MinPomodoroRepsForInterval(plannedMin, w, b);
                int reps = Math.Max(minReps, Math.Min(48, sel.PomodoroReps));
                StartFocusSession(
                    mode: FocusModeConst.Pomodoro,
                    label: label,
                    durationMinutes: w,
                    minStrictDurationMinutes: strict ? plannedMin : 0,
                    shortBreakMinutes: b,
                    totalCycles: reps,
                    strictMode: strict,
                    ultraFocus: strict,
                    sessionYoutubeStudyMode: schedule.YoutubeStudyMode,
                    sessionBlockedProcesses: new List<string>(schedule.BlockedProcesses ?? new List<string>()),
                    ambientSoundKey: ambient
                );
            }
            else if (sel.Mode == FocusModeConst.Stopwatch)
            {
                StartFocusSession(
                    mode: FocusModeConst.Stopwatch,
                    label: label,
                    durationMinutes: plannedMin,
                    minStrictDurationMinutes: strict ? plannedMin : 0,
                    shortBreakMinutes: Math.Max(5, schedule.BreakMinutes),
                    totalCycles: 1,
                    strictMode: strict,
                    ultraFocus: strict,
                    sessionYoutubeStudyMode: schedule.YoutubeStudyMode,
                    sessionBlockedProcesses: new List<string>(schedule.BlockedProcesses ?? new List<string>()),
                    ambientSoundKey: ambient
                );
            }
            else
            {
                int dur = Math.Max(plannedMin, Math.Min(720, sel.TimerDurationMinutes));
                StartFocusSession(
                    mode: FocusModeConst.Countdown,
                    label: label,
                    durationMinutes: dur,
                    minStrictDurationMinutes: strict ? dur : 0,
                    shortBreakMinutes: Math.Max(5, schedule.BreakMinutes),
                    totalCycles: 1,
                    strictMode: strict,
                    ultraFocus: strict,
                    sessionYoutubeStudyMode: schedule.YoutubeStudyMode,
                    sessionBlockedProcesses: new List<string>(schedule.BlockedProcesses ?? new List<string>()),
                    ambientSoundKey: ambient
                );
            }
        }

        public static void PauseOrResumeTimer()
        {
            if (!Timer.IsActive) return;
            if (Timer.IsRunning && Timer.IsStrictQuitLocked) return;
            Timer.IsRunning = !Timer.IsRunning;
            if (Timer.IsRunning) AudioSynthEngine.StartAmbient(Timer.AmbientSoundKey, Timer.IsMuted);
            else AudioSynthEngine.StopAmbient();
            TimerStateChanged?.Invoke();
        }

        public static void SkipBreak()
        {
            if (!Timer.IsActive || !Timer.IsBreakActive) return;
            if (Timer.Mode == FocusModeConst.Pomodoro)
            {
                StartNextPomodoroRound();
            }
            TimerStateChanged?.Invoke();
        }

        public static void ToggleAmbientMute()
        {
            if (!Timer.IsActive) return;
            Timer.IsMuted = !Timer.IsMuted;
            if (Timer.IsMuted) AudioSynthEngine.StopAmbient();
            else if (Timer.IsRunning && Timer.Phase == TimerPhase.Focus) AudioSynthEngine.StartAmbient(Timer.AmbientSoundKey, false);
            TimerStateChanged?.Invoke();
        }

        public static bool StopTimer(bool savePartial = true)
        {
            if (!Timer.IsActive) return true;
            if (Timer.IsStrictQuitLocked) return false;

            int sec = (int)(Timer.ElapsedMs / 1000L);
            string lbl = Timer.Label;
            if (savePartial && Timer.Phase == TimerPhase.Focus && sec >= 15)
            {
                SaveSessionRecord(lbl, Timer.Mode, sec);
            }

            AudioSynthEngine.StopAmbient();
            Timer = new ActiveTimerState();
            LocalStore.WriteWatchdogGuard(IsStrictModeActiveNow(), Process.GetCurrentProcess().MainModule.FileName);
            TimerStateChanged?.Invoke();
            if (savePartial && sec >= 60) SessionCompleted?.Invoke(lbl, Math.Max(1, sec / 60));
            return true;
        }

        private static void SaveSessionRecord(string label, string mode, int seconds)
        {
            long now = ScheduleMath.NowUnixMs();
            LocalStore.Current.Sessions.Add(new FocusSessionRecord
            {
                DateKey = ScheduleMath.TodayKey(),
                Label = label,
                Mode = mode,
                DurationSeconds = seconds,
                StartedAtMs = _sessionWallStartMs > 0 ? _sessionWallStartMs : (now - seconds * 1000L),
                EndedAtMs = now
            });
            LocalStore.Save();
        }

        private static void StartNextPomodoroRound()
        {
            int nextCycle = Timer.PomodoroCycle >= Timer.PomodoroTotalCycles ? 1 : Timer.PomodoroCycle + 1;
            long workMs = Timer.WorkMinutes * 60_000L;
            Timer.Phase = TimerPhase.Focus;
            Timer.PomodoroCycle = nextCycle;
            Timer.PlannedDurationMs = workMs;
            Timer.ElapsedMs = 0;
            Timer.RemainingMs = workMs;
            Timer.IsRunning = true;
            _sessionWallStartMs = ScheduleMath.NowUnixMs();
            AudioSynthEngine.PlayChime();
            AudioSynthEngine.StartAmbient(Timer.AmbientSoundKey, Timer.IsMuted);
        }

        private static void OnTimedPhaseCompleted()
        {
            AudioSynthEngine.PlayChime();
            if (Timer.Phase == TimerPhase.Focus)
            {
                int plannedSec = (int)(Timer.PlannedDurationMs / 1000L);
                SaveSessionRecord(Timer.Label, Timer.Mode, plannedSec);
                if (Timer.Mode == FocusModeConst.Pomodoro)
                {
                    _totalPomodoroFocusedSec += plannedSec;
                    if (Timer.PomodoroCycle >= Timer.PomodoroTotalCycles)
                    {
                        int totalMin = Math.Max(1, _totalPomodoroFocusedSec / 60);
                        string lbl = Timer.Label;
                        AudioSynthEngine.StopAmbient();
                        Timer = new ActiveTimerState();
                        LocalStore.WriteWatchdogGuard(IsStrictModeActiveNow(), Process.GetCurrentProcess().MainModule.FileName);
                        TimerStateChanged?.Invoke();
                        SessionCompleted?.Invoke(lbl, totalMin);
                        return;
                    }
                    long breakMs = Timer.ShortBreakMinutes * 60_000L;
                    Timer.Phase = TimerPhase.ShortBreak;
                    Timer.PlannedDurationMs = breakMs;
                    Timer.ElapsedMs = 0;
                    Timer.RemainingMs = breakMs;
                    Timer.IsRunning = true;
                    AudioSynthEngine.StopAmbient();
                    TimerStateChanged?.Invoke();
                    return;
                }
                else
                {
                    int totalMin = Math.Max(1, plannedSec / 60);
                    string lbl = Timer.Label;
                    AudioSynthEngine.StopAmbient();
                    Timer = new ActiveTimerState();
                    LocalStore.WriteWatchdogGuard(IsStrictModeActiveNow(), Process.GetCurrentProcess().MainModule.FileName);
                    TimerStateChanged?.Invoke();
                    SessionCompleted?.Invoke(lbl, totalMin);
                    return;
                }
            }
            else
            {
                if (Timer.Mode == FocusModeConst.Pomodoro)
                {
                    StartNextPomodoroRound();
                    TimerStateChanged?.Invoke();
                }
            }
        }

        public static Dictionary<string, object> BuildExtensionPolicy()
        {
            var st = LocalStore.Current;
            var activeSchedules = GetEffectiveActiveSchedules();
            bool focusOrSched = Timer.IsFocusBlockingActive || activeSchedules.Count > 0 || st.TimedStrictLockUntilMs > ScheduleMath.NowUnixMs();
            bool ytStudy = IsYouTubeStudyModeActiveNow();
            bool browserStudy = st.BrowserStudyModeEnabled && focusOrSched;

            string activeLabel = Timer.IsActive
                ? Timer.Label
                : (activeSchedules.Count > 0 ? activeSchedules[0].Name : "");

            var webRules = st.WebsiteRules.Select(r => new Dictionary<string, object>
            {
                { "pattern", r.Pattern },
                { "isKeyword", r.IsKeyword },
                { "enabled", r.Enabled }
            }).ToList();

            return new Dictionary<string, object>
            {
                { "strictModeActive", IsStrictModeActiveNow() },
                { "isFocusOrScheduleActive", focusOrSched },
                { "activeLabel", activeLabel },
                { "blockAdultSites", st.BlockAdultSites },
                { "blockYouTubeShorts", st.ShortForm.BlockYouTubeShorts || ytStudy || activeSchedules.Any(s => s.BlockReelsShorts) },
                { "blockInstagramReels", st.ShortForm.BlockInstagramReels || activeSchedules.Any(s => s.BlockReelsShorts) },
                { "blockFacebookReels", st.ShortForm.BlockFacebookReels || activeSchedules.Any(s => s.BlockReelsShorts) },
                { "blockTikTok", st.ShortForm.BlockTikTok || activeSchedules.Any(s => s.BlockReelsShorts) },
                { "browserStudyModeActive", browserStudy },
                { "browserStudySites", st.BrowserStudySites },
                { "websiteRules", webRules },
                { "youtubeStudyActive", ytStudy },
                { "ytStrictStudyOnly", st.YouTubeStudy.StrictStudyOnly },
                { "ytBlockHomeFeed", st.YouTubeStudy.BlockHomeFeed },
                { "ytBlockedCategories", st.YouTubeStudy.BlockedCategories },
                { "ytAllowedKeywords", st.YouTubeStudy.AllowedKeywords },
                { "ytBlockedKeywords", st.YouTubeStudy.BlockedKeywords },
                { "version", "1.0.0" }
            };
        }

        private static async Task EngineLoop(CancellationToken ct)
        {
            int tickCounter = 0;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    long nowMs = ScheduleMath.NowUnixMs();
                    long deltaMs = Math.Max(0, Math.Min(3000, nowMs - _lastTickMs));
                    _lastTickMs = nowMs;

                    // 1. Advance active focus timer
                    if (Timer.IsActive && Timer.IsRunning)
                    {
                        Timer.ElapsedMs += deltaMs;
                        if (Timer.Mode == FocusModeConst.Stopwatch)
                        {
                            Timer.RemainingMs = 0;
                        }
                        else
                        {
                            Timer.RemainingMs = Math.Max(0, Timer.PlannedDurationMs - Timer.ElapsedMs);
                            if (Timer.RemainingMs <= 0)
                            {
                                OnTimedPhaseCompleted();
                            }
                        }
                        TimerStateChanged?.Invoke();
                    }

                    // 2. Check exact schedule alarm start & snooze triggers (every 1s!)
                    CheckScheduleAlarms(nowMs);

                    // 3. Track foreground app usage + enforce App Blocker & Strict Anti-Tamper
                    EvaluateForegroundWindow(deltaMs, nowMs);

                    // 4. Periodically sync hosts file + watchdog guard file (every 5s)
                    if (tickCounter % 5 == 0)
                    {
                        HostsFileBlocker.SyncHostsDomains(
                            LocalStore.Current.BlockAdultSites,
                            LocalStore.Current.WebsiteRules,
                            IsYouTubeStudyModeActiveNow()
                        );
                        LocalStore.WriteWatchdogGuard(IsStrictModeActiveNow(), Process.GetCurrentProcess().MainModule.FileName);
                    }
                    if (nowMs - _lastUsageSaveMs > 15_000)
                    {
                        _lastUsageSaveMs = nowMs;
                        LocalStore.Save();
                    }
                    tickCounter++;
                }
                catch { }

                try { await Task.Delay(1000, ct); } catch { break; }
            }
        }

        private static void CheckScheduleAlarms(long nowMs)
        {
            if (IsAlarmPopupOpen || Timer.IsFocusBlockingActive) return;

            var st = LocalStore.Current;
            string today = ScheduleMath.TodayKey();

            // A. Pending 5-minute snooze
            if (st.PendingSnoozeScheduleId > 0 && st.PendingSnoozeTriggerMs > 0 && nowMs >= st.PendingSnoozeTriggerMs)
            {
                long sid = st.PendingSnoozeScheduleId;
                st.PendingSnoozeScheduleId = -1;
                st.PendingSnoozeTriggerMs = 0;
                var target = st.Schedules.FirstOrDefault(s => s.Id == sid && s.IsEnabled && s.AlarmReminderEnabled);
                if (target != null && !st.SkippedScheduleKeys.Contains($"{today}:{target.Id}"))
                {
                    int snoozes = st.ScheduleSnoozeCounts.ContainsKey($"{today}:{target.Id}") ? st.ScheduleSnoozeCounts[$"{today}:{target.Id}"] : 1;
                    int attempt = Math.Max(2, snoozes + 1);
                    string tok = $"{today}:{target.Id}:try{attempt}";
                    if (!st.FiredAlarmTokens.Contains(tok))
                    {
                        st.FiredAlarmTokens.Add(tok);
                        LocalStore.Save();
                        IsAlarmPopupOpen = true;
                        WakeDisplayForAlarm();
                        ScheduleAlarmTriggered?.Invoke(target, attempt);
                        return;
                    }
                }
                LocalStore.Save();
            }

            // B. Exact schedule start boundary (Try 1)
            var now = DateTime.Now;
            int nowMin = now.Hour * 60 + now.Minute;
            var active = GetEffectiveActiveSchedules(now);
            foreach (var sched in active)
            {
                if (!sched.AlarmReminderEnabled) continue;
                if (st.PendingSnoozeScheduleId == sched.Id) continue;
                int deltaMin = (nowMin - sched.StartMinutesOfDay + 1440) % 1440;
                if (deltaMin >= 0 && deltaMin <= 2)
                {
                    string mapKey = $"{today}:{sched.Id}";
                    int snoozes = st.ScheduleSnoozeCounts.ContainsKey(mapKey) ? st.ScheduleSnoozeCounts[mapKey] : 0;
                    string tok = $"{mapKey}:try1";
                    if (snoozes == 0 && !st.FiredAlarmTokens.Contains(tok))
                    {
                        st.FiredAlarmTokens.Add(tok);
                        LocalStore.Save();
                        IsAlarmPopupOpen = true;
                        WakeDisplayForAlarm();
                        ScheduleAlarmTriggered?.Invoke(sched, 1);
                        return;
                    }
                }
            }
        }

        private static void EvaluateForegroundWindow(long deltaMs, long nowMs)
        {
            if (IsAlarmPopupOpen) return;

            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return;

            string procName;
            try
            {
                using (var p = Process.GetProcessById((int)pid))
                {
                    procName = p.ProcessName;
                }
            }
            catch { return; }

            if (string.IsNullOrWhiteSpace(procName)) return;
            var sbTitle = new StringBuilder(512);
            GetWindowText(hwnd, sbTitle, sbTitle.Capacity);
            string winTitle = sbTitle.ToString();

            if (EssentialSystemProcs.Contains(procName))
            {
                _lastForegroundProc = "";
                return;
            }

            LocalStore.RolloverUsageDateIfNeeded();
            if (!procName.Equals(_lastForegroundProc, StringComparison.OrdinalIgnoreCase))
            {
                _lastForegroundProc = procName;
                int launches = LocalStore.Current.TodayProcessLaunches.ContainsKey(procName) ? LocalStore.Current.TodayProcessLaunches[procName] : 0;
                LocalStore.Current.TodayProcessLaunches[procName] = launches + 1;
            }
            long prevMs = LocalStore.Current.TodayProcessUsageMs.ContainsKey(procName) ? LocalStore.Current.TodayProcessUsageMs[procName] : 0;
            LocalStore.Current.TodayProcessUsageMs[procName] = prevMs + deltaMs;

            bool strictActive = IsStrictModeActiveNow();

            // 1. Strict Mode & Uninstall Protection Anti-Tamper Guard
            if ((strictActive || LocalStore.Current.UninstallProtectionEnabled) &&
                (StrictTamperProcs.Contains(procName) ||
                 (winTitle.IndexOf("Uninstall", StringComparison.OrdinalIgnoreCase) >= 0 && winTitle.IndexOf("FocusLock", StringComparison.OrdinalIgnoreCase) >= 0) ||
                 (strictActive && winTitle.IndexOf("Date & time", StringComparison.OrdinalIgnoreCase) >= 0)))
            {
                ShowWindow(hwnd, SW_MINIMIZE);
                TriggerBlock(procName, "System Guard", "Blocked while Strict Mode / Uninstall Protection is active.", false, nowMs);
                return;
            }

            // 2. Fallback Browser Window-Title Guard (if extension isn't connected on that browser yet)
            if (BrowserProcs.Contains(procName))
            {
                string lowerTitle = winTitle.ToLowerInvariant();
                if (LocalStore.Current.BlockAdultSites &&
                    (lowerTitle.Contains("pornhub") || lowerTitle.Contains("xvideos") || lowerTitle.Contains("xnxx") || lowerTitle.Contains("xhamster")))
                {
                    ShowWindow(hwnd, SW_MINIMIZE);
                    TriggerBlock(procName, "Adult Content Blocked", "FocusLock Adult Site Filter blocked this browser window.", false, nowMs);
                    return;
                }
                if ((LocalStore.Current.ShortForm.BlockYouTubeShorts || IsYouTubeStudyModeActiveNow()) &&
                    lowerTitle.Contains("shorts") && lowerTitle.Contains("youtube"))
                {
                    if (!LocalExtensionBridge.IsBrowserConnected(procName))
                    {
                        ShowWindow(hwnd, SW_MINIMIZE);
                        TriggerBlock(procName, "YouTube Shorts Blocked", "FocusLock Short-Form Shield blocked YouTube Shorts.", false, nowMs);
                        return;
                    }
                }
            }

            // 3. App Blocker Rules (Always, Schedule, Timed Strict, Active Focus, Daily Limits)
            var rule = LocalStore.Current.AppRules.FirstOrDefault(r => r.ProcessName.Equals(procName, StringComparison.OrdinalIgnoreCase));
            bool isSnoozed = !strictActive && (rule == null || !rule.StrictLimit) &&
                SnoozedUntilMs.TryGetValue(procName, out long until) && until > nowMs;
            if (isSnoozed) return;

            var activeSchedules = GetEffectiveActiveSchedules();
            bool timedStrict = LocalStore.Current.TimedStrictLockUntilMs > nowMs;
            string dispName = rule != null && !string.IsNullOrWhiteSpace(rule.DisplayName) ? rule.DisplayName : procName;

            if (rule != null && rule.BlockedAlways)
            {
                ShowWindow(hwnd, SW_MINIMIZE);
                TriggerBlock(procName, dispName, $"{dispName} is on your Always Blocked list.", !strictActive && !rule.StrictLimit, nowMs);
                return;
            }

            if (activeSchedules.Count > 0)
            {
                var primary = activeSchedules[0];
                bool studySched = activeSchedules.Any(s => s.YoutubeStudyMode);
                bool inSchedList = activeSchedules.Any(s => s.BlockedProcesses != null && s.BlockedProcesses.Any(p => p.Equals(procName, StringComparison.OrdinalIgnoreCase)));
                bool blockedBySched = studySched
                    ? !BrowserProcs.Contains(procName)
                    : (inSchedList || (rule != null && rule.BlockedInFocus));
                if (blockedBySched)
                {
                    ShowWindow(hwnd, SW_MINIMIZE);
                    TriggerBlock(procName, dispName, $"Schedule \"{primary.Name}\" is active until {ScheduleMath.FormatMinutesOfDay(primary.EndMinutesOfDay)}.", !strictActive && !primary.IsStrict, nowMs);
                    return;
                }
            }

            if (timedStrict && rule != null && (rule.BlockedInFocus || rule.Category == "DISTRACTING"))
            {
                ShowWindow(hwnd, SW_MINIMIZE);
                TriggerBlock(procName, dispName, "Timed Strict Lock is active.", false, nowMs);
                return;
            }

            if (Timer.IsFocusBlockingActive)
            {
                bool inSessionList = Timer.SessionBlockedProcesses.Any(p => p.Equals(procName, StringComparison.OrdinalIgnoreCase));
                bool blockedNow = Timer.SessionYoutubeStudyMode
                    ? !BrowserProcs.Contains(procName)
                    : (inSessionList || (rule != null && rule.BlockedInFocus));
                if (blockedNow)
                {
                    ShowWindow(hwnd, SW_MINIMIZE);
                    TriggerBlock(procName, dispName, $"Blocked during focus session \"{Timer.Label}\".", !strictActive && !Timer.UltraFocus, nowMs);
                    return;
                }
            }

            if (rule != null && rule.DailyLimitMinutes > 0)
            {
                long usedMs = LocalStore.Current.TodayProcessUsageMs.ContainsKey(procName) ? LocalStore.Current.TodayProcessUsageMs[procName] : 0;
                if (usedMs >= rule.DailyLimitMinutes * 60_000L)
                {
                    ShowWindow(hwnd, SW_MINIMIZE);
                    TriggerBlock(procName, dispName, $"Daily limit of {rule.DailyLimitMinutes}m reached for {dispName}.", !strictActive && !rule.StrictLimit, nowMs);
                    return;
                }
            }

            if (rule != null && rule.DailyLaunchLimit > 0)
            {
                int launches = LocalStore.Current.TodayProcessLaunches.ContainsKey(procName) ? LocalStore.Current.TodayProcessLaunches[procName] : 0;
                if (launches > rule.DailyLaunchLimit)
                {
                    ShowWindow(hwnd, SW_MINIMIZE);
                    TriggerBlock(procName, dispName, $"Daily open limit ({rule.DailyLaunchLimit}) reached for {dispName}.", !strictActive && !rule.StrictLimit, nowMs);
                    return;
                }
            }
        }

        private static void TriggerBlock(string procName, string displayName, string reason, bool allowSnooze, long nowMs)
        {
            if (nowMs - _lastBlockPopupMs < 2000) return;
            _lastBlockPopupMs = nowMs;
            LocalStore.Current.TodayBlockedAttempts++;
            AppBlockedRequested?.Invoke(procName, displayName, reason, allowSnooze);
        }
    }
}

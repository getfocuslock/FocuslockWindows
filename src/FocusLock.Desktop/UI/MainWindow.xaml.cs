using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FocusLock.Desktop.Core;

namespace FocusLock.Desktop.UI
{
    public partial class MainWindow : Window
    {
        private readonly DispatcherTimer _uiTimer;
        private string _setupMode = FocusModeConst.Countdown;
        private bool _ultraForScheduleSave;
        private ScheduleItem _editingSchedule;

        // Owner Console 7-tap Version No. state (strictly server-verified Owner Gmail only!)
        private int _versionTapCount;
        private DateTime _lastVersionTapUtc = DateTime.MinValue;

        public MainWindow()
        {
            InitializeComponent();

            foreach (var s in AudioSynthEngine.AmbientSounds) SetupAmbientCombo.Items.Add(s.Key);
            SetupAmbientCombo.SelectedItem = LocalStore.Current.AmbientSoundKey;

            foreach (var t in AlarmThemePreset.All) SchedThemeCombo.Items.Add(t.Key);
            SchedThemeCombo.SelectedIndex = 0;

            foreach (var m in AudioSynthEngine.AlarmTracks) SchedMusicCombo.Items.Add(m.Key);
            SchedMusicCombo.SelectedItem = "ROCKY_PULSE";

            DesktopBlockerEngine.TimerStateChanged += () => Dispatcher.BeginInvoke(new Action(RefreshActiveTimerUi));
            DesktopBlockerEngine.SessionCompleted += (lbl, min) => Dispatcher.BeginInvoke(new Action(() =>
            {
                MessageBox.Show($"Awesome work! You completed {min}m of \"{lbl}\".", "Focus Session Complete", MessageBoxButton.OK, MessageBoxImage.Information);
                RefreshAllTabs();
            }));
            FirebaseCloudClient.RoleChanged += role => Dispatcher.BeginInvoke(new Action(() => ApplyRoleUi(role)));

            _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _uiTimer.Tick += (s, e) => RefreshDynamicDashboard();
            _uiTimer.Start();

            LoadControlsFromState();
            RefreshAllTabs();
            ApplyRoleUi(FirebaseCloudClient.CurrentRole);
        }

        private void OnMainWindowClosing(object sender, CancelEventArgs e)
        {
            // Hide to system tray so schedules, alarms, screen time, and blocker stay alive 24/7!
            e.Cancel = true;
            Hide();
        }

        private void ApplyRoleUi(AdminAccessRole role)
        {
            // Glowing Console button appears to the LEFT of the golden Shield ONLY for server-verified active Sub-Admins!
            GlowingAdminConsoleBtn.Visibility = role == AdminAccessRole.SubAdmin ? Visibility.Visible : Visibility.Collapsed;
            // Version No. cursor only changes to Hand when verified Owner!
            VersionFooterText.Cursor = role == AdminAccessRole.Owner ? Cursors.Hand : Cursors.Arrow;
            RefreshAccountText();
        }

        private void LoadControlsFromState()
        {
            var st = LocalStore.Current;
            YtEnableChk.IsChecked = st.YouTubeStudy.Enabled;
            YtAlwaysOnChk.IsChecked = st.YouTubeStudy.AlwaysOn;
            YtStrictOnlyChk.IsChecked = st.YouTubeStudy.StrictStudyOnly;
            YtBlockHomeChk.IsChecked = st.YouTubeStudy.BlockHomeFeed;
            YtCatGaming.IsChecked = st.YouTubeStudy.BlockedCategories.Contains("GAMING");
            YtCatEnt.IsChecked = st.YouTubeStudy.BlockedCategories.Contains("ENTERTAINMENT");
            YtCatMovies.IsChecked = st.YouTubeStudy.BlockedCategories.Contains("MOVIES_ANIME");
            YtCatMusic.IsChecked = st.YouTubeStudy.BlockedCategories.Contains("MUSIC");
            YtCatSports.IsChecked = st.YouTubeStudy.BlockedCategories.Contains("SPORTS");
            YtCatNews.IsChecked = st.YouTubeStudy.BlockedCategories.Contains("NEWS_GOSSIP");
            YtAllowedBox.Text = string.Join(", ", st.YouTubeStudy.AllowedKeywords);
            YtBlockedBox.Text = string.Join(", ", st.YouTubeStudy.BlockedKeywords);

            AdultFilterChk.IsChecked = st.BlockAdultSites;
            BrowserStudyModeChk.IsChecked = st.BrowserStudyModeEnabled;
            StudyWhitelistBox.Text = string.Join(", ", st.BrowserStudySites);

            SfYtShortsChk.IsChecked = st.ShortForm.BlockYouTubeShorts;
            SfInstaReelsChk.IsChecked = st.ShortForm.BlockInstagramReels;
            SfFbReelsChk.IsChecked = st.ShortForm.BlockFacebookReels;
            SfTikTokChk.IsChecked = st.ShortForm.BlockTikTok;

            UninstallProtChk.IsChecked = st.UninstallProtectionEnabled;
            DailyGoalBox.Text = st.DailyFocusGoalMinutes.ToString();
        }

        private void RefreshAllTabs()
        {
            RefreshDynamicDashboard();
            RefreshSchedulesList();
            RefreshWebsiteRulesList();
            RefreshAppRulesList();
            RefreshBrowserStatusList();
            RefreshStatsLists();
            RefreshAccountText();
            RefreshActiveTimerUi();
        }

        private void RefreshDynamicDashboard()
        {
            var st = LocalStore.Current;
            string today = ScheduleMath.TodayKey();
            int todaySec = st.Sessions.Where(x => x.DateKey == today).Sum(x => x.DurationSeconds);
            TodayFocusBigText.Text = ScheduleMath.FormatMinutesReadable(todaySec / 60);
            DailyGoalSubText.Text = $"Focus goal {ScheduleMath.FormatMinutesReadable(st.DailyFocusGoalMinutes)}";

            long totalPcMs = st.TodayProcessUsageMs.Values.Sum();
            HomeScreenTimeText.Text = ScheduleMath.FormatMinutesReadable((int)(totalPcMs / 60_000L));
            HomeBlockedCountText.Text = $"{st.TodayBlockedAttempts} distractions blocked today";

            int connBrowsers = LocalExtensionBridge.ConnectedBrowserCount();
            TopStatusSubtitle.Text = $"Shield Active • {connBrowsers} browser extension{(connBrowsers == 1 ? "" : "s")} live";
            HomeBrowserShieldText.Text = connBrowsers > 0 ? $"{connBrowsers} Browser{(connBrowsers == 1 ? "" : "s")} Live" : "Auto-Installed";

            var activeScheds = DesktopBlockerEngine.GetEffectiveActiveSchedules();
            HomeScheduleStatusText.Text = activeScheds.Count > 0
                ? $"App Block ON • {activeScheds[0].Name} until {ScheduleMath.FormatMinutesOfDay(activeScheds[0].EndMinutesOfDay)}"
                : "No schedule active right now";

            long timedRem = st.TimedStrictLockUntilMs - ScheduleMath.NowUnixMs();
            TimedStrictStatusText.Text = timedRem > 0
                ? $"LOCKED — {ScheduleMath.FormatDuration(timedRem)} remaining"
                : "Not active";

            bool strictNow = DesktopBlockerEngine.IsStrictModeActiveNow();
            StrictActiveBanner.Visibility = strictNow ? Visibility.Visible : Visibility.Collapsed;
            StrictActiveBannerText.Text = strictNow
                ? "Strict Mode is active — Distracting apps, websites, Task Manager, and quitting are locked."
                : "";
        }

        private void RefreshActiveTimerUi()
        {
            var t = DesktopBlockerEngine.Timer;
            ActiveTimerOverlay.Visibility = t.IsActive ? Visibility.Visible : Visibility.Collapsed;
            if (!t.IsActive) return;

            ActiveTimerTagText.Text = t.Label;
            ActiveTimerModeText.Text = t.IsBreakActive
                ? "Break Time"
                : (t.Mode == FocusModeConst.Stopwatch ? "Stopwatch" : (t.Mode == FocusModeConst.Pomodoro ? "Pomodoro Focus" : "Countdown Timer"));

            long dispMs = (t.Mode == FocusModeConst.Stopwatch && t.Phase == TimerPhase.Focus) ? t.ElapsedMs : t.RemainingMs;
            ActiveTimerDigits.Text = ScheduleMath.FormatDuration(dispMs);

            if (t.Mode == FocusModeConst.Pomodoro)
            {
                ActivePomoRepBadge.Visibility = Visibility.Visible;
                ActivePomoRepBadge.Text = $"Rep {t.PomodoroCycle} of {t.PomodoroTotalCycles}";
            }
            else
            {
                ActivePomoRepBadge.Visibility = Visibility.Collapsed;
            }

            bool strictLocked = t.IsStrictQuitLocked;
            ActiveStrictLockBar.Visibility = strictLocked ? Visibility.Visible : Visibility.Collapsed;
            ActiveNormalControls.Visibility = strictLocked ? Visibility.Collapsed : Visibility.Visible;
            if (strictLocked)
            {
                if (t.Mode == FocusModeConst.Stopwatch)
                    ActiveStrictLockText.Text = $"Strict Lock • {ScheduleMath.FormatDuration(t.StrictLockRemainingMs)} left to unlock";
                else if (t.Mode == FocusModeConst.Pomodoro)
                    ActiveStrictLockText.Text = $"Strict Lock • Complete rep {t.PomodoroCycle}/{t.PomodoroTotalCycles}";
                else
                    ActiveStrictLockText.Text = "Strict Mode • Cannot quit until timer ends";
            }

            ActivePauseBtn.Content = t.IsRunning ? "Pause" : "Resume";
            ActiveSkipBreakBtn.Visibility = t.IsBreakActive ? Visibility.Visible : Visibility.Collapsed;
            ActiveMuteBtn.Content = t.IsMuted ? "Unmute Audio" : "Mute Audio";
        }

        private void SwitchTab(int idx)
        {
            HomeTabView.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
            SchedulesTabView.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
            BlocksTabView.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
            StatsTabView.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
            SettingsTabView.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;

            var lime = (Style)FindResource("LimePillBtn");
            var ghost = (Style)FindResource("GhostPillBtn");
            NavHomeBtn.Style = idx == 0 ? lime : ghost;
            NavSchedBtn.Style = idx == 1 ? lime : ghost;
            NavBlocksBtn.Style = idx == 2 ? lime : ghost;
            NavStatsBtn.Style = idx == 3 ? lime : ghost;
            NavSettingsBtn.Style = idx == 4 ? lime : ghost;

            RefreshAllTabs();
        }

        private void OnNavHome(object s, RoutedEventArgs e) => SwitchTab(0);
        private void OnNavSchedule(object s, RoutedEventArgs e) => SwitchTab(1);
        private void OnNavBlocks(object s, RoutedEventArgs e) => SwitchTab(2);
        private void OnNavStats(object s, RoutedEventArgs e) => SwitchTab(3);
        private void OnNavSettings(object s, RoutedEventArgs e) => SwitchTab(4);
        private void OnOpenSettingsTab(object s, RoutedEventArgs e) => SwitchTab(4);
        private void OnOpenBrowsersAndPermissions(object s, RoutedEventArgs e) => SwitchTab(4);

        // ---- FOCUS SETUP -> AUTO-SHOW ULTRA FOCUS SETTINGS -> START FOCUS NOW ----
        private void OnOpenFocusSetupClick(object sender, RoutedEventArgs e)
        {
            SetupLabelBox.Text = LocalStore.Current.SelectedTagName;
            UpdateSetupModeUi();
            FocusSetupModal.Visibility = Visibility.Visible;
        }

        private void OnSetupModeTimer(object s, RoutedEventArgs e) { _setupMode = FocusModeConst.Countdown; UpdateSetupModeUi(); }
        private void OnSetupModeStopwatch(object s, RoutedEventArgs e) { _setupMode = FocusModeConst.Stopwatch; UpdateSetupModeUi(); }
        private void OnSetupModePomodoro(object s, RoutedEventArgs e) { _setupMode = FocusModeConst.Pomodoro; UpdateSetupModeUi(); }

        private void UpdateSetupModeUi()
        {
            var lime = (Style)FindResource("LimePillBtn");
            var ghost = (Style)FindResource("GhostPillBtn");
            SetupTimerModeBtn.Style = _setupMode == FocusModeConst.Countdown ? lime : ghost;
            SetupStopwatchModeBtn.Style = _setupMode == FocusModeConst.Stopwatch ? lime : ghost;
            SetupPomoModeBtn.Style = _setupMode == FocusModeConst.Pomodoro ? lime : ghost;
            SetupPomoExtraRow.Visibility = _setupMode == FocusModeConst.Pomodoro ? Visibility.Visible : Visibility.Collapsed;
            SetupDurLabel.Text = _setupMode == FocusModeConst.Pomodoro ? "Study length (minutes):" : "Duration (minutes):";
            if (_setupMode == FocusModeConst.Pomodoro && SetupDurBox.Text == "45") SetupDurBox.Text = "25";
        }

        private void OnSetupContinueToUltraClick(object sender, RoutedEventArgs e)
        {
            FocusSetupModal.Visibility = Visibility.Collapsed;
            _ultraForScheduleSave = false;
            UltraStrictChk.IsChecked = LocalStore.Current.UltraStrictDefault;
            UltraYtStudyChk.IsChecked = LocalStore.Current.YouTubeStudy.Enabled;
            UltraBrowserStudyChk.IsChecked = LocalStore.Current.BrowserStudyModeEnabled;
            UltraUninstallChk.IsChecked = LocalStore.Current.UninstallProtectionEnabled;
            UltraPrimaryActionBtn.Content = "Start Focus Now";
            UltraFocusModal.Visibility = Visibility.Visible;
        }

        // ---- SCHEDULE EDITOR -> AUTO-SHOW ULTRA FOCUS SETTINGS -> SAVE SCHEDULE ----
        private void OnCreateScheduleClick(object sender, RoutedEventArgs e)
        {
            _editingSchedule = null;
            SchedEditorTitle.Text = "Create Focus Schedule";
            SchedNameBox.Text = "Deep Study";
            SchedStartBox.Text = "09:00";
            SchedEndBox.Text = "11:00";
            SchedAlarmChk.IsChecked = true;
            SchedThemeCombo.SelectedItem = "KEEP_GOING";
            SchedMusicCombo.SelectedItem = "ROCKY_PULSE";
            ScheduleEditorModal.Visibility = Visibility.Visible;
        }

        private void OpenEditSchedule(ScheduleItem item)
        {
            if (DesktopBlockerEngine.IsStrictModeActiveNow() && item.IsEnabled)
            {
                MessageBox.Show("Schedules are locked while Strict Mode is active.", "Strict Mode", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _editingSchedule = item;
            SchedEditorTitle.Text = "Edit Focus Schedule";
            SchedNameBox.Text = item.Name;
            SchedStartBox.Text = $"{item.StartMinutesOfDay / 60:D2}:{item.StartMinutesOfDay % 60:D2}";
            SchedEndBox.Text = $"{item.EndMinutesOfDay / 60:D2}:{item.EndMinutesOfDay % 60:D2}";
            SchedAlarmChk.IsChecked = item.AlarmReminderEnabled;
            SchedThemeCombo.SelectedItem = item.AlarmThemeKey;
            SchedMusicCombo.SelectedItem = item.AlarmMusicKey;
            ScheduleEditorModal.Visibility = Visibility.Visible;
        }

        private static bool TryParseHHMM(string raw, out int minutes)
        {
            minutes = 0;
            var parts = (raw ?? "").Trim().Split(':');
            if (parts.Length != 2) return false;
            if (!int.TryParse(parts[0], out int h) || !int.TryParse(parts[1], out int m)) return false;
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            minutes = h * 60 + m;
            return true;
        }

        private void OnSchedSaveToUltraClick(object sender, RoutedEventArgs e)
        {
            if (!TryParseHHMM(SchedStartBox.Text, out int sMin) || !TryParseHHMM(SchedEndBox.Text, out int eMin) || sMin == eMin)
            {
                MessageBox.Show("Enter valid distinct 24-hour Start & End times (e.g. 09:00 and 11:00).", "Invalid Time", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ScheduleEditorModal.Visibility = Visibility.Collapsed;
            _ultraForScheduleSave = true;
            UltraStrictChk.IsChecked = _editingSchedule?.IsStrict ?? false;
            UltraYtStudyChk.IsChecked = _editingSchedule?.YoutubeStudyMode ?? false;
            UltraBrowserStudyChk.IsChecked = LocalStore.Current.BrowserStudyModeEnabled;
            UltraUninstallChk.IsChecked = LocalStore.Current.UninstallProtectionEnabled;
            UltraPrimaryActionBtn.Content = "Save Schedule";
            UltraFocusModal.Visibility = Visibility.Visible;
        }

        private void OnUltraPrimaryActionClick(object sender, RoutedEventArgs e)
        {
            bool strictOn = UltraStrictChk.IsChecked == true;
            bool ytOn = UltraYtStudyChk.IsChecked == true;
            bool browserStudyOn = UltraBrowserStudyChk.IsChecked == true;
            bool uninstallOn = UltraUninstallChk.IsChecked == true;

            LocalStore.Current.BrowserStudyModeEnabled = browserStudyOn;
            LocalStore.Current.UninstallProtectionEnabled = uninstallOn;
            UltraFocusModal.Visibility = Visibility.Collapsed;

            if (_ultraForScheduleSave)
            {
                TryParseHHMM(SchedStartBox.Text, out int sMin);
                TryParseHHMM(SchedEndBox.Text, out int eMin);
                long id = _editingSchedule != null
                    ? _editingSchedule.Id
                    : (LocalStore.Current.Schedules.Count > 0 ? LocalStore.Current.Schedules.Max(x => x.Id) + 1 : 1);
                var updated = new ScheduleItem
                {
                    Id = id,
                    Name = string.IsNullOrWhiteSpace(SchedNameBox.Text) ? "Study Schedule" : SchedNameBox.Text.Trim(),
                    StartMinutesOfDay = sMin,
                    EndMinutesOfDay = eMin,
                    DaysMask = _editingSchedule?.DaysMask ?? ScheduleMath.MaskEveryDay,
                    IsEnabled = _editingSchedule?.IsEnabled ?? true,
                    IsStrict = strictOn,
                    YoutubeStudyMode = ytOn,
                    BlockReelsShorts = true,
                    AlarmReminderEnabled = SchedAlarmChk.IsChecked == true,
                    AlarmThemeKey = Convert.ToString(SchedThemeCombo.SelectedItem) ?? "KEEP_GOING",
                    AlarmMusicKey = Convert.ToString(SchedMusicCombo.SelectedItem) ?? "ROCKY_PULSE",
                    BlockedProcesses = _editingSchedule?.BlockedProcesses ?? LocalStore.Current.AppRules.Where(r => r.BlockedInFocus).Select(r => r.ProcessName).ToList()
                };
                LocalStore.Current.Schedules.RemoveAll(x => x.Id == id);
                LocalStore.Current.Schedules.Add(updated);
                string today = ScheduleMath.TodayKey();
                LocalStore.Current.SkippedScheduleKeys.Remove($"{today}:{id}");
                LocalStore.Current.FiredAlarmTokens.RemoveAll(t => t.StartsWith($"{today}:{id}:"));
                LocalStore.Save();
                RefreshSchedulesList();
            }
            else
            {
                LocalStore.Current.UltraStrictDefault = strictOn;
                LocalStore.Current.SelectedTagName = string.IsNullOrWhiteSpace(SetupLabelBox.Text) ? "Study" : SetupLabelBox.Text.Trim();
                LocalStore.Current.AmbientSoundKey = Convert.ToString(SetupAmbientCombo.SelectedItem) ?? "NONE";
                LocalStore.Save();

                int dur = int.TryParse(SetupDurBox.Text, out int dm) ? Math.Max(5, Math.Min(720, dm)) : 45;
                int pBrk = int.TryParse(SetupPomoBreakBox.Text, out int pb) ? Math.Max(1, Math.Min(60, pb)) : 5;
                int pReps = int.TryParse(SetupPomoRepsBox.Text, out int pr) ? Math.Max(1, Math.Min(48, pr)) : 4;

                DesktopBlockerEngine.StartFocusSession(
                    mode: _setupMode,
                    label: LocalStore.Current.SelectedTagName,
                    durationMinutes: dur,
                    minStrictDurationMinutes: strictOn ? dur : 0,
                    shortBreakMinutes: pBrk,
                    totalCycles: pReps,
                    strictMode: strictOn,
                    ultraFocus: strictOn,
                    sessionYoutubeStudyMode: ytOn,
                    ambientSoundKey: LocalStore.Current.AmbientSoundKey
                );
            }
        }

        private void OnUltraBackClick(object sender, RoutedEventArgs e)
        {
            UltraFocusModal.Visibility = Visibility.Collapsed;
            if (_ultraForScheduleSave) ScheduleEditorModal.Visibility = Visibility.Visible;
            else FocusSetupModal.Visibility = Visibility.Visible;
        }

        private void OnCloseModalsClick(object sender, RoutedEventArgs e)
        {
            FocusSetupModal.Visibility = Visibility.Collapsed;
            ScheduleEditorModal.Visibility = Visibility.Collapsed;
            UltraFocusModal.Visibility = Visibility.Collapsed;
        }

        // ---- ACTIVE TIMER CONTROLS ----
        private void OnActivePauseClick(object s, RoutedEventArgs e) => DesktopBlockerEngine.PauseOrResumeTimer();
        private void OnActiveStopClick(object s, RoutedEventArgs e) => DesktopBlockerEngine.StopTimer(savePartial: true);
        private void OnActiveSkipBreakClick(object s, RoutedEventArgs e) => DesktopBlockerEngine.SkipBreak();
        private void OnActiveMuteClick(object s, RoutedEventArgs e) => DesktopBlockerEngine.ToggleAmbientMute();

        // ---- SCHEDULES LIST ----
        private void RefreshSchedulesList()
        {
            SchedulesListPanel.Children.Clear();
            bool globalStrict = DesktopBlockerEngine.IsStrictModeActiveNow();
            foreach (var sched in LocalStore.Current.Schedules)
            {
                var card = new Border
                {
                    Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#161816")),
                    BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(ScheduleMath.IsScheduleActiveNow(sched) ? "#86E25B" : "#282B28")),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(18),
                    Padding = new Thickness(16),
                    Margin = new Thickness(0, 0, 0, 10)
                };
                var dock = new DockPanel();
                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(actions, Dock.Right);

                var toggle = new CheckBox { Content = sched.IsEnabled ? "ON" : "OFF", IsChecked = sched.IsEnabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
                toggle.Click += (s, e) =>
                {
                    if (globalStrict && sched.IsEnabled && toggle.IsChecked == false)
                    {
                        toggle.IsChecked = true;
                        MessageBox.Show("Locked while Strict Mode is active.", "Strict Mode", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    sched.IsEnabled = toggle.IsChecked == true;
                    LocalStore.Save();
                    RefreshSchedulesList();
                };
                var editBtn = new Button { Content = "Edit", Style = (Style)FindResource("GhostPillBtn"), Margin = new Thickness(0, 0, 6, 0) };
                editBtn.Click += (s, e) => OpenEditSchedule(sched);
                var delBtn = new Button { Content = "Delete", Style = (Style)FindResource("GhostPillBtn") };
                delBtn.Click += (s, e) =>
                {
                    if (globalStrict && sched.IsEnabled) { MessageBox.Show("Locked during Strict Mode."); return; }
                    LocalStore.Current.Schedules.RemoveAll(x => x.Id == sched.Id);
                    LocalStore.Save();
                    RefreshSchedulesList();
                };
                actions.Children.Add(toggle);
                actions.Children.Add(editBtn);
                actions.Children.Add(delBtn);
                dock.Children.Add(actions);

                var info = new StackPanel();
                string flags = (sched.IsStrict ? " • Strict" : "") + (sched.YoutubeStudyMode ? " • YT Study" : "") + (sched.AlarmReminderEnabled ? " • Alarm" : "");
                info.Children.Add(new TextBlock { Text = sched.Name, FontSize = 16, FontWeight = FontWeights.Bold });
                info.Children.Add(new TextBlock
                {
                    Text = $"{ScheduleMath.FormatMinutesOfDay(sched.StartMinutesOfDay)} – {ScheduleMath.FormatMinutesOfDay(sched.EndMinutesOfDay)} ({ScheduleMath.FormatMinutesReadable(ScheduleMath.ScheduledIntervalMinutes(sched))}){flags}",
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A0A8A0")),
                    FontSize = 12.5,
                    Margin = new Thickness(0, 3, 0, 0)
                });
                dock.Children.Add(info);
                card.Child = dock;
                SchedulesListPanel.Children.Add(card);
            }
        }

        // ---- YOUTUBE / WEBSITE / APP / SHORT-FORM BLOCKS ----
        private void OnYtSettingsChanged(object s, RoutedEventArgs e)
        {
            if (DesktopBlockerEngine.IsStrictModeActiveNow() && LocalStore.Current.YouTubeStudy.Enabled && YtEnableChk.IsChecked == false)
            {
                YtEnableChk.IsChecked = true;
                MessageBox.Show("Locked while Strict Mode is active.");
                return;
            }
            var yt = LocalStore.Current.YouTubeStudy;
            yt.Enabled = YtEnableChk.IsChecked == true;
            yt.AlwaysOn = YtAlwaysOnChk.IsChecked == true;
            yt.StrictStudyOnly = YtStrictOnlyChk.IsChecked == true;
            yt.BlockHomeFeed = YtBlockHomeChk.IsChecked == true;
            yt.BlockedCategories.Clear();
            if (YtCatGaming.IsChecked == true) yt.BlockedCategories.Add("GAMING");
            if (YtCatEnt.IsChecked == true) yt.BlockedCategories.Add("ENTERTAINMENT");
            if (YtCatMovies.IsChecked == true) yt.BlockedCategories.Add("MOVIES_ANIME");
            if (YtCatMusic.IsChecked == true) yt.BlockedCategories.Add("MUSIC");
            if (YtCatSports.IsChecked == true) yt.BlockedCategories.Add("SPORTS");
            if (YtCatNews.IsChecked == true) yt.BlockedCategories.Add("NEWS_GOSSIP");
            LocalStore.Save();
        }

        private void OnSaveYtKeywordsClick(object s, RoutedEventArgs e)
        {
            var yt = LocalStore.Current.YouTubeStudy;
            yt.AllowedKeywords = (YtAllowedBox.Text ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            yt.BlockedKeywords = (YtBlockedBox.Text ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            LocalStore.Save();
            MessageBox.Show("YouTube Study Mode rules synced live to all browser extensions!", "Saved", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void OnWebTogglesChanged(object s, RoutedEventArgs e)
        {
            bool strict = DesktopBlockerEngine.IsStrictModeActiveNow();
            if (strict && LocalStore.Current.BlockAdultSites && AdultFilterChk.IsChecked == false) { AdultFilterChk.IsChecked = true; return; }
            if (strict && LocalStore.Current.BrowserStudyModeEnabled && BrowserStudyModeChk.IsChecked == false) { BrowserStudyModeChk.IsChecked = true; return; }
            LocalStore.Current.BlockAdultSites = AdultFilterChk.IsChecked == true;
            LocalStore.Current.BrowserStudyModeEnabled = BrowserStudyModeChk.IsChecked == true;
            LocalStore.Save();
        }

        private void RefreshWebsiteRulesList()
        {
            WebsiteRulesList.Items.Clear();
            foreach (var r in LocalStore.Current.WebsiteRules)
                WebsiteRulesList.Items.Add($"{r.Pattern}  ({(r.IsKeyword ? "Keyword" : "Domain")})");
        }

        private void OnAddWebsiteRuleClick(object s, RoutedEventArgs e)
        {
            string pat = (WebPatternBox.Text ?? "").Trim().ToLowerInvariant().Replace("https://", "").Replace("http://", "").Replace("www.", "").TrimEnd('/');
            if (pat.Length < 2) return;
            LocalStore.Current.WebsiteRules.RemoveAll(x => x.Pattern.Equals(pat, StringComparison.OrdinalIgnoreCase));
            LocalStore.Current.WebsiteRules.Add(new WebsiteRule { Pattern = pat, IsKeyword = WebIsKeywordChk.IsChecked == true, Enabled = true });
            WebPatternBox.Text = "";
            LocalStore.Save();
            RefreshWebsiteRulesList();
        }

        private void OnRemoveWebsiteRuleClick(object s, RoutedEventArgs e)
        {
            if (DesktopBlockerEngine.IsStrictModeActiveNow()) { MessageBox.Show("Locked while Strict Mode is active."); return; }
            int idx = WebsiteRulesList.SelectedIndex;
            if (idx >= 0 && idx < LocalStore.Current.WebsiteRules.Count)
            {
                LocalStore.Current.WebsiteRules.RemoveAt(idx);
                LocalStore.Save();
                RefreshWebsiteRulesList();
            }
        }

        private void OnSaveStudyWhitelistClick(object s, RoutedEventArgs e)
        {
            if (DesktopBlockerEngine.IsStrictModeActiveNow() && LocalStore.Current.BrowserStudyModeEnabled)
            {
                MessageBox.Show("Cannot modify Study Whitelist while Strict Mode is active.");
                return;
            }
            LocalStore.Current.BrowserStudySites = (StudyWhitelistBox.Text ?? "").Split(',').Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0).Distinct().ToList();
            LocalStore.Save();
            MessageBox.Show("Browser Study Whitelist synced to all browsers!", "Saved", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void OnScanRunningAppsClick(object s, RoutedEventArgs e)
        {
            AppProcessCombo.Items.Clear();
            var names = Process.GetProcesses()
                .Where(p => p.MainWindowHandle != IntPtr.Zero)
                .Select(p => p.ProcessName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n);
            foreach (var n in names) AppProcessCombo.Items.Add(n);
            if (AppProcessCombo.Items.Count > 0) AppProcessCombo.SelectedIndex = 0;
        }

        private void RefreshAppRulesList()
        {
            AppRulesList.Items.Clear();
            foreach (var r in LocalStore.Current.AppRules)
            {
                string flags = (r.BlockedAlways ? "Always " : "") + (r.BlockedInFocus ? "Focus " : "") + (r.DailyLimitMinutes > 0 ? $"Limit {r.DailyLimitMinutes}m" : "");
                AppRulesList.Items.Add($"{r.DisplayName} ({r.ProcessName}.exe)  |  {flags.Trim()}");
            }
        }

        private void OnAddAppRuleClick(object s, RoutedEventArgs e)
        {
            string proc = (AppProcessCombo.Text ?? "").Trim().Replace(".exe", "");
            if (string.IsNullOrWhiteSpace(proc)) return;
            int lim = int.TryParse(AppDailyMinBox.Text, out int m) ? Math.Max(0, m) : 0;
            LocalStore.Current.AppRules.RemoveAll(x => x.ProcessName.Equals(proc, StringComparison.OrdinalIgnoreCase));
            LocalStore.Current.AppRules.Add(new AppRule
            {
                ProcessName = proc,
                DisplayName = proc,
                BlockedAlways = AppAlwaysChk.IsChecked == true,
                BlockedInFocus = AppFocusChk.IsChecked == true,
                DailyLimitMinutes = lim
            });
            LocalStore.Save();
            RefreshAppRulesList();
        }

        private void OnRemoveAppRuleClick(object s, RoutedEventArgs e)
        {
            if (DesktopBlockerEngine.IsStrictModeActiveNow()) { MessageBox.Show("Locked while Strict Mode is active."); return; }
            int idx = AppRulesList.SelectedIndex;
            if (idx >= 0 && idx < LocalStore.Current.AppRules.Count)
            {
                LocalStore.Current.AppRules.RemoveAt(idx);
                LocalStore.Save();
                RefreshAppRulesList();
            }
        }

        private void OnShortFormChanged(object s, RoutedEventArgs e)
        {
            if (DesktopBlockerEngine.IsStrictModeActiveNow()) { LoadControlsFromState(); MessageBox.Show("Locked during Strict Mode."); return; }
            LocalStore.Current.ShortForm.BlockYouTubeShorts = SfYtShortsChk.IsChecked == true;
            LocalStore.Current.ShortForm.BlockInstagramReels = SfInstaReelsChk.IsChecked == true;
            LocalStore.Current.ShortForm.BlockFacebookReels = SfFbReelsChk.IsChecked == true;
            LocalStore.Current.ShortForm.BlockTikTok = SfTikTokChk.IsChecked == true;
            LocalStore.Save();
        }

        private void ActivateTimedStrict(int minutes)
        {
            long target = ScheduleMath.NowUnixMs() + minutes * 60_000L;
            if (target > LocalStore.Current.TimedStrictLockUntilMs)
            {
                LocalStore.Current.TimedStrictLockUntilMs = target;
                LocalStore.Save();
                RefreshDynamicDashboard();
            }
        }
        private void OnStartTimedStrict15(object s, RoutedEventArgs e) => ActivateTimedStrict(15);
        private void OnStartTimedStrict30(object s, RoutedEventArgs e) => ActivateTimedStrict(30);
        private void OnStartTimedStrict60(object s, RoutedEventArgs e) => ActivateTimedStrict(60);
        private void OnStartTimedStrict120(object s, RoutedEventArgs e) => ActivateTimedStrict(120);

        // ---- STATS ----
        private void RefreshStatsLists()
        {
            StatsUsageList.Items.Clear();
            foreach (var kv in LocalStore.Current.TodayProcessUsageMs.OrderByDescending(x => x.Value).Take(25))
            {
                StatsUsageList.Items.Add($"{kv.Key}.exe  —  {ScheduleMath.FormatMinutesReadable((int)(kv.Value / 60_000L))}");
            }
            StatsSessionsList.Items.Clear();
            foreach (var s in LocalStore.Current.Sessions.AsEnumerable().Reverse().Take(30))
            {
                StatsSessionsList.Items.Add($"{s.DateKey}  |  {s.Label} ({s.Mode})  —  {ScheduleMath.FormatMinutesReadable(s.DurationSeconds / 60)}");
            }
        }

        // ---- SETTINGS, BROWSER EXTENSIONS, GOOGLE AUTH & 7-TAP OWNER CONSOLE ----
        private void RefreshBrowserStatusList()
        {
            BrowserStatusList.Items.Clear();
            foreach (var b in BrowserExtensionInstaller.GetLiveStatusSnapshot())
            {
                string tag = b.ExtensionLiveConnected ? "[LIVE]" : (b.PolicyApplied ? "[INSTALLED]" : (b.IsInstalledOnPc ? "[PENDING]" : "[NOT FOUND]"));
                BrowserStatusList.Items.Add($"{tag}  {b.BrowserName} — {b.Detail}");
            }
        }

        private void OnReinstallExtensionsClick(object sender, RoutedEventArgs e)
        {
            BrowserExtensionInstaller.TriggerElevatedInstallIfNeeded();
            RefreshBrowserStatusList();
            MessageBox.Show("Inbuilt FocusLock extensions have been auto-installed for every detected browser!\nRestart any open browser once if it isn't showing [LIVE] yet.", "Extensions Installed", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void OnOpenExtFolderClick(object sender, RoutedEventArgs e)
        {
            string dir = BrowserExtensionInstaller.EnsureExtensionsExtracted();
            try { Process.Start("explorer.exe", dir); } catch { }
        }

        private void OnTestAlarm10sClick(object sender, RoutedEventArgs e)
        {
            MessageBox.Show("Test alarm armed for 10 seconds! Minimize FocusLock now to verify the full-screen alarm + Mode Picker.", "Test Alarm Armed", MessageBoxButton.OK, MessageBoxImage.Information);
            Task.Run(async () =>
            {
                await Task.Delay(10_000);
                var sample = LocalStore.Current.Schedules.FirstOrDefault() ?? new ScheduleItem
                {
                    Id = -99,
                    Name = "Test Focus Alarm",
                    StartMinutesOfDay = DateTime.Now.Hour * 60 + DateTime.Now.Minute,
                    EndMinutesOfDay = (DateTime.Now.Hour * 60 + DateTime.Now.Minute + 60) % 1440,
                    AlarmThemeKey = "KEEP_GOING",
                    AlarmMusicKey = "ROCKY_PULSE",
                    IsStrict = true
                };
                Dispatcher.Invoke(() =>
                {
                    DesktopBlockerEngine.WakeDisplayForAlarm();
                    var win = new ScheduleAlarmWindow(sample, attemptNumber: 1, previewOnly: false);
                    win.Show();
                    win.Activate();
                });
            });
        }

        private void RefreshAccountText()
        {
            var st = LocalStore.Current;
            if (FirebaseCloudClient.IsSignedIn)
            {
                string pro = st.IsProUnlocked ? $"PRO ({st.ProPlanType})" : "FREE";
                AccountStatusText.Text = $"Signed in as {st.CloudEmail}  •  Plan: {pro}";
                GoogleSignInBtn.Visibility = Visibility.Collapsed;
                GoogleSignOutBtn.Visibility = Visibility.Visible;
            }
            else
            {
                AccountStatusText.Text = "Not signed in — sign in with Google to sync Pro Pass & Admin access.";
                GoogleSignInBtn.Visibility = Visibility.Visible;
                GoogleSignOutBtn.Visibility = Visibility.Collapsed;
            }
        }

        private async void OnGoogleSignInClick(object sender, RoutedEventArgs e)
        {
            GoogleSignInBtn.IsEnabled = false;
            var res = await FirebaseCloudClient.SignInWithGoogleBrowserAsync();
            GoogleSignInBtn.IsEnabled = true;
            RedeemStatusText.Text = res.Message;
            RefreshAccountText();
            ApplyRoleUi(FirebaseCloudClient.CurrentRole);
        }

        private void OnGoogleSignOutClick(object sender, RoutedEventArgs e)
        {
            FirebaseCloudClient.SignOut();
            RefreshAccountText();
            ApplyRoleUi(AdminAccessRole.None);
        }

        private async void OnRedeemCouponClick(object sender, RoutedEventArgs e)
        {
            RedeemStatusText.Text = "Verifying code on server...";
            var res = await FirebaseCloudClient.RedeemCodeAsync(RedeemCodeBox.Text);
            RedeemStatusText.Text = res.Message;
            if (res.Ok)
            {
                RedeemCodeBox.Text = "";
                RefreshAccountText();
                ApplyRoleUi(FirebaseCloudClient.CurrentRole);
                if (res.OpenedAdmin)
                {
                    var win = new AdminConsoleWindow { Owner = this };
                    win.ShowDialog();
                }
            }
        }

        private void OnOpenAdminConsoleClick(object sender, RoutedEventArgs e)
        {
            if (FirebaseCloudClient.CurrentRole != AdminAccessRole.SubAdmin && FirebaseCloudClient.CurrentRole != AdminAccessRole.Owner) return;
            var win = new AdminConsoleWindow { Owner = this };
            win.ShowDialog();
        }

        private void OnGeneralSettingsChanged(object sender, RoutedEventArgs e)
        {
            if (DesktopBlockerEngine.IsStrictModeActiveNow() && LocalStore.Current.UninstallProtectionEnabled && UninstallProtChk.IsChecked == false)
            {
                UninstallProtChk.IsChecked = true;
                MessageBox.Show("Locked while Strict Mode is active.");
                return;
            }
            LocalStore.Current.UninstallProtectionEnabled = UninstallProtChk.IsChecked == true;
            LocalStore.Save();
        }

        private void OnSaveGoalClick(object sender, RoutedEventArgs e)
        {
            if (int.TryParse(DailyGoalBox.Text, out int g))
            {
                LocalStore.Current.DailyFocusGoalMinutes = Math.Max(15, Math.Min(720, g));
                LocalStore.Save();
                RefreshDynamicDashboard();
            }
        }

        // 7-TAP VERSION NO. -> OWNER CONSOLE (STRICTLY SERVER-VERIFIED OWNER GMAIL ONLY — UNTAPPABLE FOR EVERYONE ELSE!)
        private void OnVersionFooterClick(object sender, MouseButtonEventArgs e)
        {
            if (FirebaseCloudClient.CurrentRole != AdminAccessRole.Owner) return;
            var now = DateTime.UtcNow;
            _versionTapCount = (now - _lastVersionTapUtc).TotalMilliseconds > 2500 ? 1 : _versionTapCount + 1;
            _lastVersionTapUtc = now;
            if (_versionTapCount >= 7)
            {
                _versionTapCount = 0;
                var win = new AdminConsoleWindow { Owner = this };
                win.ShowDialog();
            }
        }
    }
}

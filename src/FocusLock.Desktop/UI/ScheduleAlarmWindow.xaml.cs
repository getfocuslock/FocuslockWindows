using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FocusLock.Desktop.Core;

namespace FocusLock.Desktop.UI
{
    public partial class ScheduleAlarmWindow : Window
    {
        private readonly ScheduleItem _schedule;
        private readonly int _attemptNumber;
        private readonly bool _previewOnly;
        private readonly int _plannedMinutes;

        private bool _actionCompleted;
        private bool _inModePicker;
        private string _selectedMode = FocusModeConst.Countdown;
        private int _timerMinutes;
        private int _pomoWork = 25;
        private int _pomoBreak = 5;
        private int _pomoMinReps = 1;
        private int _pomoReps = 1;

        public ScheduleAlarmWindow(ScheduleItem schedule, int attemptNumber, bool previewOnly)
        {
            InitializeComponent();
            _schedule = schedule;
            _attemptNumber = Math.Max(1, attemptNumber);
            _previewOnly = previewOnly;
            _plannedMinutes = ScheduleMath.RemainingMinutesUntilEnd(schedule);
            _timerMinutes = _plannedMinutes;

            var preset = AlarmThemePreset.FromKey(schedule.AlarmThemeKey);
            RootBg.Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops = new GradientStopCollection
                {
                    new GradientStop((Color)ColorConverter.ConvertFromString(preset.TopHex), 0.0),
                    new GradientStop((Color)ColorConverter.ConvertFromString(preset.MidHex), 0.5),
                    new GradientStop((Color)ColorConverter.ConvertFromString(preset.BotHex), 1.0)
                }
            };

            TimeRangeText.Text = $"{ScheduleMath.FormatMinutesOfDay(schedule.StartMinutesOfDay)} – {ScheduleMath.FormatMinutesOfDay(schedule.EndMinutesOfDay)}";
            ScheduleNameText.Text = schedule.Name;
            QuoteText.Text = preset.Quote;
            SlideHintText.Text = previewOnly ? "Slide right to finish preview" : "Slide all the way right to Start session";
            SnoozeSkipBtn.Content = previewOnly ? "Close Preview" : (_attemptNumber >= 3 ? "Skip session" : "Snooze (5 min)");

            // Configure Mode Picker defaults
            PickerPlannedBadge.Text = $"{TimeRangeText.Text} • Planned {ScheduleMath.FormatMinutesReadable(_plannedMinutes)}";
            PickerTitleText.Text = schedule.Name;
            if (schedule.IsStrict)
            {
                StrictBanner.Visibility = Visibility.Visible;
                StrictBannerText.Text = $"Strict Mode is ON — you cannot pause or quit until the full {ScheduleMath.FormatMinutesReadable(_plannedMinutes)} interval completes.";
            }

            TimerDurSlider.Minimum = _plannedMinutes;
            TimerDurSlider.Maximum = Math.Min(720, Math.Max(_plannedMinutes + 120, 240));
            TimerDurSlider.Value = _plannedMinutes;
            TimerMinLockText.Text = $"Locked minimum: {ScheduleMath.FormatMinutesReadable(_plannedMinutes)} (cannot go lower)";
            TimerDurValueText.Text = ScheduleMath.FormatMinutesReadable(_timerMinutes);

            StopwatchInfoText.Text = schedule.IsStrict
                ? $"Strict Lock stays active until {ScheduleMath.FormatMinutesReadable(_plannedMinutes)} has elapsed on the stopwatch. After that, you can stop anytime."
                : $"Target interval: {ScheduleMath.FormatMinutesReadable(_plannedMinutes)}. Stop & save whenever you finish.";

            foreach (var w in new[] { 15, 20, 25, 30, 45, 50, 60 }) PomoWorkCombo.Items.Add(w);
            foreach (var b in new[] { 5, 10, 15, 20 }) PomoBreakCombo.Items.Add(b);
            PomoWorkCombo.SelectedItem = 25;
            PomoBreakCombo.SelectedItem = 5;
            RecalcPomodoro(resetToMin: true);
            UpdateModeUi();

            AudioSynthEngine.StartAlarm(schedule.AlarmMusicKey, forceLoud: !previewOnly, maxSeconds: previewOnly ? 12 : 180);
        }

        private void OnWindowClosing(object sender, CancelEventArgs e)
        {
            if (!_actionCompleted && !_previewOnly)
            {
                // Block Alt+F4 / taskbar close during BOTH the ringing alarm AND the post-slide Mode Picker!
                e.Cancel = true;
                return;
            }
            AudioSynthEngine.StopAlarm();
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_previewOnly && (e.Key == Key.Escape || (e.Key == Key.F4 && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)))
            {
                e.Handled = true;
            }
        }

        private void OnSlideValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (e.NewValue >= 95.0 && !_inModePicker)
            {
                if (_previewOnly)
                {
                    _actionCompleted = true;
                    AudioSynthEngine.StopAlarm();
                    Close();
                }
                else
                {
                    // Point of no return: silence alarm & switch straight into Timer / Stopwatch / Pomodoro picker!
                    _inModePicker = true;
                    AudioSynthEngine.StopAlarm();
                    AlarmView.Visibility = Visibility.Collapsed;
                    ModePickerView.Visibility = Visibility.Visible;
                }
            }
        }

        private void OnSlideReleased(object sender, MouseButtonEventArgs e)
        {
            if (!_inModePicker && SlideToStartSlider.Value < 95.0)
            {
                SlideToStartSlider.Value = 0;
            }
        }

        private void OnSnoozeOrSkipClick(object sender, RoutedEventArgs e)
        {
            _actionCompleted = true;
            AudioSynthEngine.StopAlarm();
            if (!_previewOnly && _schedule.Id > 0)
            {
                string today = ScheduleMath.TodayKey();
                string key = $"{today}:{_schedule.Id}";
                var st = LocalStore.Current;
                if (_attemptNumber >= 3)
                {
                    st.PendingSnoozeScheduleId = -1;
                    st.PendingSnoozeTriggerMs = 0;
                    st.ScheduleSnoozeCounts.Remove(key);
                    if (!st.SkippedScheduleKeys.Contains(key)) st.SkippedScheduleKeys.Add(key);
                }
                else
                {
                    int cur = st.ScheduleSnoozeCounts.ContainsKey(key) ? st.ScheduleSnoozeCounts[key] : 0;
                    st.ScheduleSnoozeCounts[key] = cur + 1;
                    st.PendingSnoozeScheduleId = _schedule.Id;
                    st.PendingSnoozeTriggerMs = ScheduleMath.NowUnixMs() + 5 * 60_000L;
                }
                LocalStore.Save();
            }
            Close();
        }

        private void OnSelectTimerMode(object sender, RoutedEventArgs e) { _selectedMode = FocusModeConst.Countdown; UpdateModeUi(); }
        private void OnSelectStopwatchMode(object sender, RoutedEventArgs e) { _selectedMode = FocusModeConst.Stopwatch; UpdateModeUi(); }
        private void OnSelectPomodoroMode(object sender, RoutedEventArgs e) { _selectedMode = FocusModeConst.Pomodoro; UpdateModeUi(); }

        private void OnTimerSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            _timerMinutes = Math.Max(_plannedMinutes, (int)Math.Round(e.NewValue));
            if (TimerDurValueText != null) TimerDurValueText.Text = ScheduleMath.FormatMinutesReadable(_timerMinutes);
            UpdateStartButtonLabel();
        }

        private void OnPomoLengthChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PomoWorkCombo.SelectedItem is int w) _pomoWork = w;
            if (PomoBreakCombo.SelectedItem is int b) _pomoBreak = b;
            RecalcPomodoro(resetToMin: true);
        }

        private void OnPomoDecClick(object sender, RoutedEventArgs e)
        {
            if (_pomoReps > _pomoMinReps)
            {
                _pomoReps--;
                RecalcPomodoro(resetToMin: false);
            }
        }

        private void OnPomoIncClick(object sender, RoutedEventArgs e)
        {
            if (_pomoReps < 48)
            {
                _pomoReps++;
                RecalcPomodoro(resetToMin: false);
            }
        }

        private void RecalcPomodoro(bool resetToMin)
        {
            _pomoMinReps = ScheduleMath.MinPomodoroRepsForInterval(_plannedMinutes, _pomoWork, _pomoBreak);
            _pomoReps = resetToMin ? _pomoMinReps : Math.Max(_pomoMinReps, _pomoReps);
            int totalMin = ScheduleMath.ComputePomodoroTotalMinutes(_pomoReps, _pomoWork, _pomoBreak);
            int over = totalMin - _plannedMinutes;
            if (PomoMinRepHint != null) PomoMinRepHint.Text = $"Locked minimum: {_pomoMinReps} reps";
            if (PomoRepsText != null) PomoRepsText.Text = _pomoReps.ToString();
            if (PomoDecBtn != null) PomoDecBtn.IsEnabled = _pomoReps > _pomoMinReps;
            if (PomoTotalSummary != null)
            {
                string diff = over == 0 ? "Exact match" : $"+{ScheduleMath.FormatMinutesReadable(over)} over planned";
                PomoTotalSummary.Text = $"Total: {ScheduleMath.FormatMinutesReadable(totalMin)} ({_pomoReps}×{_pomoWork}m study + {_pomoReps - 1}×{_pomoBreak}m breaks) • {diff}";
            }
            UpdateStartButtonLabel();
        }

        private void UpdateModeUi()
        {
            var lime = (Style)FindResource("LimePillBtn");
            var ghost = (Style)FindResource("GhostPillBtn");
            ModeTimerBtn.Style = _selectedMode == FocusModeConst.Countdown ? lime : ghost;
            ModeStopwatchBtn.Style = _selectedMode == FocusModeConst.Stopwatch ? lime : ghost;
            ModePomodoroBtn.Style = _selectedMode == FocusModeConst.Pomodoro ? lime : ghost;

            TimerConfigPanel.Visibility = _selectedMode == FocusModeConst.Countdown ? Visibility.Visible : Visibility.Collapsed;
            StopwatchConfigPanel.Visibility = _selectedMode == FocusModeConst.Stopwatch ? Visibility.Visible : Visibility.Collapsed;
            PomodoroConfigPanel.Visibility = _selectedMode == FocusModeConst.Pomodoro ? Visibility.Visible : Visibility.Collapsed;
            UpdateStartButtonLabel();
        }

        private void UpdateStartButtonLabel()
        {
            if (StartPlannedBtn == null) return;
            if (_selectedMode == FocusModeConst.Stopwatch)
                StartPlannedBtn.Content = "Start Stopwatch Now";
            else if (_selectedMode == FocusModeConst.Pomodoro)
                StartPlannedBtn.Content = $"Start {_pomoWork}-{_pomoBreak} Pomodoro ({_pomoReps} reps)";
            else
                StartPlannedBtn.Content = $"Start {ScheduleMath.FormatMinutesReadable(_timerMinutes)} Timer";
        }

        private void OnStartPlannedClick(object sender, RoutedEventArgs e)
        {
            _actionCompleted = true;
            AudioSynthEngine.StopAlarm();

            if (_schedule.Id > 0)
            {
                string key = $"{ScheduleMath.TodayKey()}:{_schedule.Id}";
                LocalStore.Current.PendingSnoozeScheduleId = -1;
                LocalStore.Current.PendingSnoozeTriggerMs = 0;
                LocalStore.Current.ScheduleSnoozeCounts.Remove(key);
                LocalStore.Save();
            }

            DesktopBlockerEngine.StartPlannedScheduleSession(_schedule, new PlannedSessionSelection
            {
                Mode = _selectedMode,
                PlannedIntervalMinutes = _plannedMinutes,
                TimerDurationMinutes = Math.Max(_plannedMinutes, _timerMinutes),
                PomodoroWorkMinutes = _pomoWork,
                PomodoroBreakMinutes = _pomoBreak,
                PomodoroReps = Math.Max(_pomoMinReps, _pomoReps)
            });

            Close();
        }
    }
}

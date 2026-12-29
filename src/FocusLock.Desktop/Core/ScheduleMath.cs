using System;
using System.Collections.Generic;

namespace FocusLock.Desktop.Core
{
    public static class ScheduleMath
    {
        public const int MaskEveryDay = 127;

        public static string TodayKey() => DateTime.Now.ToString("yyyy-MM-dd");

        public static long NowUnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public static int BitForDayOfWeek(DayOfWeek dow)
        {
            switch (dow)
            {
                case DayOfWeek.Monday: return 1 << 0;
                case DayOfWeek.Tuesday: return 1 << 1;
                case DayOfWeek.Wednesday: return 1 << 2;
                case DayOfWeek.Thursday: return 1 << 3;
                case DayOfWeek.Friday: return 1 << 4;
                case DayOfWeek.Saturday: return 1 << 5;
                case DayOfWeek.Sunday: return 1 << 6;
                default: return 1;
            }
        }

        public static bool IsScheduleActiveNow(ScheduleItem s, DateTime? nowOpt = null)
        {
            if (s == null || !s.IsEnabled) return false;
            var now = nowOpt ?? DateTime.Now;
            int mask = s.DaysMask == 0 ? MaskEveryDay : s.DaysMask;
            int nowMin = now.Hour * 60 + now.Minute;
            int start = s.StartMinutesOfDay;
            int end = s.EndMinutesOfDay;
            if (start == end) return false;

            if (start < end)
            {
                int bit = BitForDayOfWeek(now.DayOfWeek);
                return (mask & bit) != 0 && nowMin >= start && nowMin < end;
            }
            else
            {
                int todayBit = BitForDayOfWeek(now.DayOfWeek);
                int yestBit = BitForDayOfWeek(now.AddDays(-1).DayOfWeek);
                bool afterStartToday = (mask & todayBit) != 0 && nowMin >= start;
                bool beforeEndFromYest = (mask & yestBit) != 0 && nowMin < end;
                return afterStartToday || beforeEndFromYest;
            }
        }

        public static int ScheduledIntervalMinutes(ScheduleItem s)
        {
            int full = (s.EndMinutesOfDay - s.StartMinutesOfDay + 1440) % 1440;
            if (full <= 0) full = 60;
            return Math.Max(5, Math.Min(720, full));
        }

        public static int RemainingMinutesUntilEnd(ScheduleItem s, DateTime? nowOpt = null)
        {
            var now = nowOpt ?? DateTime.Now;
            int full = ScheduledIntervalMinutes(s);
            if (!IsScheduleActiveNow(s, now)) return full;

            int nowMin = now.Hour * 60 + now.Minute;
            int elapsed = (nowMin - s.StartMinutesOfDay + 1440) % 1440;
            if (elapsed <= 10) return full;

            int rem = (s.EndMinutesOfDay - nowMin + 1440) % 1440;
            return Math.Max(5, Math.Min(720, rem <= 0 ? full : rem));
        }

        public static int ComputePomodoroTotalMinutes(int reps, int workMinutes, int breakMinutes)
        {
            int r = Math.Max(1, reps);
            int w = Math.Max(1, workMinutes);
            int b = Math.Max(0, breakMinutes);
            return (r * w) + ((r - 1) * b);
        }

        public static int MinPomodoroRepsForInterval(int plannedIntervalMinutes, int workMinutes = 25, int breakMinutes = 5)
        {
            int target = Math.Max(1, plannedIntervalMinutes);
            int w = Math.Max(5, Math.Min(180, workMinutes));
            int b = Math.Max(0, Math.Min(60, breakMinutes));
            int reps = 1;
            while (reps < 48 && ComputePomodoroTotalMinutes(reps, w, b) < target)
            {
                reps++;
            }
            return reps;
        }

        public static string FormatMinutesOfDay(int minutesOfDay)
        {
            int m = Math.Max(0, Math.Min(1439, minutesOfDay));
            int h24 = m / 60;
            int min = m % 60;
            string ampm = h24 < 12 ? "AM" : "PM";
            int h12 = h24 == 0 ? 12 : (h24 > 12 ? h24 - 12 : h24);
            return string.Format("{0}:{1:D2} {2}", h12, min, ampm);
        }

        public static string FormatDuration(long ms)
        {
            long totalSec = Math.Max(0, ms / 1000);
            long h = totalSec / 3600;
            long m = (totalSec % 3600) / 60;
            long s = totalSec % 60;
            return h > 0 ? string.Format("{0:D2}:{1:D2}:{2:D2}", h, m, s) : string.Format("{0:D2}:{1:D2}", m, s);
        }

        public static string FormatMinutesReadable(int totalMin)
        {
            int safe = Math.Max(0, totalMin);
            int h = safe / 60;
            int m = safe % 60;
            if (h > 0 && m > 0) return $"{h}h {m}m";
            if (h > 0) return $"{h}h";
            return $"{m}m";
        }
    }
}

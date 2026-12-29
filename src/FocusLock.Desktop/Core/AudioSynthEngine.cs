using System;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace FocusLock.Desktop.Core
{
    public static class AudioSynthEngine
    {
        [DllImport("winmm.dll")]
        private static extern int waveOutSetVolume(IntPtr hwo, uint dwVolume);

        private static CancellationTokenSource _alarmCts;
        private static CancellationTokenSource _ambientCts;
        private static SoundPlayer _alarmPlayer;
        private static SoundPlayer _ambientPlayer;
        private static readonly object AudioLock = new object();

        public static readonly (string Key, string Title, bool Intense)[] AlarmTracks =
        {
            ("AIR_RAID_SIREN", "Nuclear Air-Raid Siren", true),
            ("PIEZO_SCREAMER", "Piercing Piezo Buzzer", true),
            ("EMERGENCY_KLAXON", "Submarine Dive Klaxon", true),
            ("DRILL_WHISTLE", "Drill Sergeant Whistle", true),
            ("CHAOS_ALARM", "Unstoppable Chaos Beep", true),
            ("ROCKY_PULSE", "Championship Pulse", false),
            ("EPIC_RISE", "Epic Rise", false),
            ("MORNING_BELLS", "Morning Chimes", false),
            ("LOFI_SPARK", "Lo-Fi Spark", false),
            ("SPRINT_SYNTH", "Sprint Mode", false),
            ("ZEN_GONG", "Zen Awakening", false),
            ("CLASSIC_CLOCK", "Classic Alarm", false),
            ("SILENT", "Silent Visual Only", false)
        };

        public static readonly (string Key, string Title)[] AmbientSounds =
        {
            ("NONE", "None"),
            ("RAIN", "Soft Rain"),
            ("BROWN_NOISE", "Brown Noise"),
            ("WHITE_NOISE", "White Noise"),
            ("LOFI_DRONE", "Warm Study Drone")
        };

        public static void StartAlarm(string trackKey, bool forceLoud = true, int maxSeconds = 180)
        {
            StopAlarm();
            if (string.Equals(trackKey, "SILENT", StringComparison.OrdinalIgnoreCase)) return;

            lock (AudioLock)
            {
                if (forceLoud)
                {
                    try { waveOutSetVolume(IntPtr.Zero, 0xFFFFFFFF); } catch { }
                }

                byte[] wav = BuildAlarmWav(trackKey, durationSec: 4.0, gain: forceLoud ? 0.96 : 0.72);
                var ms = new MemoryStream(wav);
                _alarmPlayer = new SoundPlayer(ms);
                _alarmPlayer.PlayLooping();

                _alarmCts = new CancellationTokenSource();
                var ct = _alarmCts.Token;
                Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(maxSeconds * 1000, ct);
                        StopAlarm();
                    }
                    catch { }
                }, ct);
            }
        }

        public static void StopAlarm()
        {
            lock (AudioLock)
            {
                try { _alarmCts?.Cancel(); } catch { }
                _alarmCts = null;
                try { _alarmPlayer?.Stop(); _alarmPlayer?.Dispose(); } catch { }
                _alarmPlayer = null;
            }
        }

        public static void StartAmbient(string soundKey, bool muted = false)
        {
            StopAmbient();
            if (muted || string.IsNullOrEmpty(soundKey) || soundKey == "NONE") return;

            lock (AudioLock)
            {
                byte[] wav = BuildAmbientWav(soundKey, durationSec: 5.0);
                var ms = new MemoryStream(wav);
                _ambientPlayer = new SoundPlayer(ms);
                _ambientPlayer.PlayLooping();
                _ambientCts = new CancellationTokenSource();
            }
        }

        public static void StopAmbient()
        {
            lock (AudioLock)
            {
                try { _ambientCts?.Cancel(); } catch { }
                _ambientCts = null;
                try { _ambientPlayer?.Stop(); _ambientPlayer?.Dispose(); } catch { }
                _ambientPlayer = null;
            }
        }

        public static void PlayChime()
        {
            Task.Run(() =>
            {
                try
                {
                    byte[] wav = BuildAlarmWav("MORNING_BELLS", durationSec: 0.9, gain: 0.65);
                    using (var ms = new MemoryStream(wav))
                    using (var sp = new SoundPlayer(ms))
                    {
                        sp.PlaySync();
                    }
                }
                catch { }
            });
        }

        private static byte[] BuildAlarmWav(string key, double durationSec, double gain)
        {
            const int sampleRate = 22050;
            int totalSamples = (int)(sampleRate * durationSec);
            short[] pcm = new short[totalSamples];

            double[] melody;
            double stepSec = 0.25;
            switch ((key ?? "ROCKY_PULSE").ToUpperInvariant())
            {
                case "PIEZO_SCREAMER":
                    melody = new[] { 2750.0, 0.0, 2750.0, 0.0, 3120.0, 2750.0, 3120.0, 0.0 };
                    stepSec = 0.14;
                    break;
                case "EMERGENCY_KLAXON":
                    melody = new[] { 370.0, 370.0, 0.0, 523.25, 370.0, 0.0 };
                    stepSec = 0.22;
                    break;
                case "DRILL_WHISTLE":
                    melody = new[] { 2850.0, 2850.0, 0.0, 3100.0, 2850.0, 0.0 };
                    stepSec = 0.16;
                    break;
                case "CHAOS_ALARM":
                    melody = new[] { 1865.0, 2637.0, 0.0, 2794.0, 1976.0, 3136.0, 0.0, 2489.0 };
                    stepSec = 0.13;
                    break;
                case "EPIC_RISE":
                    melody = new[] { 261.63, 329.63, 392.0, 523.25, 440.0, 523.25, 587.33, 659.25 };
                    stepSec = 0.25;
                    break;
                case "MORNING_BELLS":
                    melody = new[] { 523.25, 659.25, 783.99, 1046.5 };
                    stepSec = 0.22;
                    break;
                case "ZEN_GONG":
                    melody = new[] { 220.0, 329.63, 440.0, 0.0 };
                    stepSec = 0.50;
                    break;
                case "CLASSIC_CLOCK":
                    melody = new[] { 1046.5, 0.0, 1046.5, 0.0, 0.0, 1046.5, 0.0, 1046.5 };
                    stepSec = 0.15;
                    break;
                default: // ROCKY_PULSE & others
                    melody = new[] { 329.63, 392.0, 440.0, 440.0, 493.88, 329.63, 0.0, 392.0 };
                    stepSec = 0.22;
                    break;
            }

            bool isSiren = string.Equals(key, "AIR_RAID_SIREN", StringComparison.OrdinalIgnoreCase);
            bool isHarsh = key == "PIEZO_SCREAMER" || key == "EMERGENCY_KLAXON" || key == "CHAOS_ALARM" || key == "DRILL_WHISTLE";
            double phase = 0;

            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / sampleRate;
                double sample;
                if (isSiren)
                {
                    double sweep = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * (t / 2.0));
                    double freq = 420.0 + sweep * 860.0;
                    phase += 2.0 * Math.PI * freq / sampleRate;
                    sample = 0.72 * Math.Sin(phase) + 0.28 * Math.Sign(Math.Sin(phase));
                }
                else
                {
                    int idx = (int)(t / stepSec) % melody.Length;
                    double freq = melody[idx];
                    if (freq <= 1.0)
                    {
                        sample = 0.0;
                    }
                    else
                    {
                        phase += 2.0 * Math.PI * freq / sampleRate;
                        double local = (t % stepSec) / stepSec;
                        double env = Math.Min(1.0, local * 14.0) * Math.Exp(-local * (isHarsh ? 1.0 : 2.6));
                        double wave = isHarsh
                            ? (0.6 * Math.Sign(Math.Sin(phase)) + 0.4 * Math.Sin(phase * 1.5))
                            : (0.75 * Math.Sin(phase) + 0.25 * Math.Sin(phase * 2.0));
                        sample = wave * env;
                    }
                }
                double scaled = Math.Max(-1.0, Math.Min(1.0, sample * gain));
                pcm[i] = (short)(scaled * 32760.0);
            }
            return EncodePcm16Wav(pcm, sampleRate);
        }

        private static byte[] BuildAmbientWav(string key, double durationSec)
        {
            const int sampleRate = 22050;
            int totalSamples = (int)(sampleRate * durationSec);
            short[] pcm = new short[totalSamples];
            var rng = new Random(42);
            double brown = 0.0;

            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / sampleRate;
                double white = rng.NextDouble() * 2.0 - 1.0;
                double val;
                switch (key)
                {
                    case "WHITE_NOISE":
                        val = white * 0.14;
                        break;
                    case "BROWN_NOISE":
                        brown = (brown + 0.04 * white) / 1.04;
                        val = Math.Max(-1.0, Math.Min(1.0, brown * 1.8)) * 0.25;
                        break;
                    case "LOFI_DRONE":
                        val = (Math.Sin(2.0 * Math.PI * 130.81 * t) * 0.45 +
                               Math.Sin(2.0 * Math.PI * 196.0 * t) * 0.30 +
                               Math.Sin(2.0 * Math.PI * 246.94 * t) * 0.20) * 0.20;
                        break;
                    default: // RAIN
                        brown = (brown + 0.10 * white) / 1.10;
                        val = (brown * 0.9 + white * 0.18) * 0.22;
                        break;
                }
                // Cross-fade edges for seamless looping
                double fade = 1.0;
                int edge = sampleRate / 10;
                if (i < edge) fade = (double)i / edge;
                else if (i > totalSamples - edge) fade = (double)(totalSamples - i) / edge;
                pcm[i] = (short)(Math.Max(-1.0, Math.Min(1.0, val * fade)) * 32760.0);
            }
            return EncodePcm16Wav(pcm, sampleRate);
        }

        private static byte[] EncodePcm16Wav(short[] samples, int sampleRate)
        {
            int dataBytes = samples.Length * 2;
            using (var ms = new MemoryStream(44 + dataBytes))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(new[] { 'R', 'I', 'F', 'F' });
                bw.Write(36 + dataBytes);
                bw.Write(new[] { 'W', 'A', 'V', 'E' });
                bw.Write(new[] { 'f', 'm', 't', ' ' });
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)1); // Mono
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(new[] { 'd', 'a', 't', 'a' });
                bw.Write(dataBytes);
                foreach (var s in samples) bw.Write(s);
                return ms.ToArray();
            }
        }
    }
}

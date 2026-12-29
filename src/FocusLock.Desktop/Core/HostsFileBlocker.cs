using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FocusLock.Desktop.Core
{
    public static class HostsFileBlocker
    {
        private const string BeginMarker = "# BEGIN FOCUSLOCK BLOCKS";
        private const string EndMarker = "# END FOCUSLOCK BLOCKS";

        private static readonly string HostsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"drivers\etc\hosts"
        );

        private static readonly string[] AdultDomains =
        {
            "pornhub.com", "xvideos.com", "xnxx.com", "xhamster.com",
            "redtube.com", "youporn.com", "spankbang.com", "tube8.com",
            "eporner.com", "brazzers.com", "onlyfans.com", "chaturbate.com",
            "stripchat.com", "livejasmin.com", "camsoda.com", "bongacams.com",
            "rule34.xxx", "nhentai.net", "hanime.tv", "erome.com"
        };

        private static string _lastAppliedSignature = "";

        public static void SyncHostsDomains(bool blockAdult, IEnumerable<WebsiteRule> rules, bool youtubeStudyActive)
        {
            var domains = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            if (blockAdult)
            {
                foreach (var d in AdultDomains) domains.Add(d);
            }
            if (rules != null)
            {
                foreach (var r in rules)
                {
                    if (!r.Enabled || r.IsKeyword || string.IsNullOrWhiteSpace(r.Pattern)) continue;
                    string clean = r.Pattern.Trim().ToLowerInvariant()
                        .Replace("https://", "").Replace("http://", "").Replace("www.", "").TrimEnd('/');
                    if (clean.Contains("/") || !clean.Contains(".")) continue;
                    if (youtubeStudyActive && (clean == "youtube.com" || clean == "youtu.be")) continue;
                    domains.Add(clean);
                }
            }

            string sig = string.Join(",", domains);
            if (sig == _lastAppliedSignature) return;
            _lastAppliedSignature = sig;

            try
            {
                if (!File.Exists(HostsPath)) return;
                string existing = File.ReadAllText(HostsPath, Encoding.UTF8);
                int startIdx = existing.IndexOf(BeginMarker, StringComparison.Ordinal);
                int endIdx = existing.IndexOf(EndMarker, StringComparison.Ordinal);

                string stripped = existing;
                if (startIdx >= 0 && endIdx > startIdx)
                {
                    stripped = (existing.Substring(0, startIdx).TrimEnd() + "\r\n" +
                        existing.Substring(endIdx + EndMarker.Length).TrimStart()).Trim();
                }

                var sb = new StringBuilder(stripped);
                if (domains.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine();
                    sb.AppendLine(BeginMarker);
                    foreach (var d in domains)
                    {
                        sb.AppendLine($"0.0.0.0 {d}");
                        sb.AppendLine($"0.0.0.0 www.{d}");
                    }
                    sb.AppendLine(EndMarker);
                }
                File.WriteAllText(HostsPath, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
                // Non-elevated run: extension + DesktopBlockerEngine title/URL fallback still enforce cleanly!
            }
        }
    }
}

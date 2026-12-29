using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace FocusLock.Desktop.Core
{
    public static class LocalExtensionBridge
    {
        public const string Prefix = "http://127.0.0.1:47219/";
        private static HttpListener _listener;
        private static CancellationTokenSource _cts;
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static readonly ConcurrentDictionary<string, long> ConnectedBrowsers =
            new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        public static event Action<string, string> OnBrowserBlockReported;
        public static Func<Dictionary<string, object>> BuildPolicyProvider;

        public static void Start()
        {
            if (_listener != null && _listener.IsListening) return;
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add(Prefix);
                _listener.Start();
                _cts = new CancellationTokenSource();
                Task.Run(() => ListenLoop(_cts.Token));
            }
            catch { }
        }

        public static void Stop()
        {
            try { _cts?.Cancel(); } catch { }
            try { _listener?.Stop(); _listener?.Close(); } catch { }
            _listener = null;
        }

        public static bool IsBrowserConnected(string browserName)
        {
            long now = ScheduleMath.NowUnixMs();
            foreach (var kv in ConnectedBrowsers)
            {
                if (now - kv.Value <= 15_000 &&
                    (kv.Key.IndexOf(browserName.Split(' ')[0], StringComparison.OrdinalIgnoreCase) >= 0 ||
                     browserName.IndexOf(kv.Key.Split(' ')[0], StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return true;
                }
            }
            return false;
        }

        public static int ConnectedBrowserCount()
        {
            long now = ScheduleMath.NowUnixMs();
            return ConnectedBrowsers.Count(kv => now - kv.Value <= 15_000);
        }

        private static async Task ListenLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener != null && _listener.IsListening)
            {
                HttpListenerContext ctx = null;
                try
                {
                    ctx = await _listener.GetContextAsync();
                    _ = Task.Run(() => HandleRequest(ctx));
                }
                catch
                {
                    if (ct.IsCancellationRequested) break;
                    await Task.Delay(250);
                }
            }
        }

        private static void HandleRequest(HttpListenerContext ctx)
        {
            try
            {
                ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
                ctx.Response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
                ctx.Response.Headers["Access-Control-Allow-Headers"] = "Content-Type";

                if (ctx.Request.HttpMethod == "OPTIONS")
                {
                    ctx.Response.StatusCode = 204;
                    ctx.Response.Close();
                    return;
                }

                string path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
                if (path == "/state" || path == "")
                {
                    string browser = ctx.Request.QueryString["browser"];
                    if (!string.IsNullOrWhiteSpace(browser))
                    {
                        ConnectedBrowsers[browser.Trim()] = ScheduleMath.NowUnixMs();
                    }
                    var policy = BuildPolicyProvider != null ? BuildPolicyProvider() : new Dictionary<string, object>();
                    WriteJson(ctx.Response, policy);
                    return;
                }

                if (path == "/report-block" && ctx.Request.HttpMethod == "POST")
                {
                    using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                    {
                        var body = sr.ReadToEnd();
                        var map = Json.Deserialize<Dictionary<string, object>>(body);
                        string title = map != null && map.ContainsKey("title") ? Convert.ToString(map["title"]) : "Blocked";
                        string detail = map != null && map.ContainsKey("detail") ? Convert.ToString(map["detail"]) : "";
                        LocalStore.RolloverUsageDateIfNeeded();
                        LocalStore.Current.TodayBlockedAttempts++;
                        LocalStore.Save();
                        OnBrowserBlockReported?.Invoke(title, detail);
                    }
                    WriteJson(ctx.Response, new Dictionary<string, object> { { "ok", true } });
                    return;
                }

                if (path == "/whitelist-channel" && ctx.Request.HttpMethod == "POST")
                {
                    using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                    {
                        var body = sr.ReadToEnd();
                        var map = Json.Deserialize<Dictionary<string, object>>(body);
                        string ch = map != null && map.ContainsKey("channel") ? Convert.ToString(map["channel"])?.Trim() : "";
                        if (!string.IsNullOrEmpty(ch) && !DesktopBlockerEngine.IsStrictModeActiveNow())
                        {
                            if (!LocalStore.Current.YouTubeStudy.AllowedKeywords.Any(k => k.Equals(ch, StringComparison.OrdinalIgnoreCase)))
                            {
                                LocalStore.Current.YouTubeStudy.AllowedKeywords.Add(ch);
                                LocalStore.Save();
                            }
                        }
                    }
                    WriteJson(ctx.Response, new Dictionary<string, object> { { "ok", true } });
                    return;
                }

                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
            }
            catch
            {
                try { ctx.Response.Close(); } catch { }
            }
        }

        private static void WriteJson(HttpListenerResponse resp, object obj)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(Json.Serialize(obj));
            resp.ContentType = "application/json; charset=utf-8";
            resp.ContentLength64 = bytes.Length;
            resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.Close();
        }
    }
}

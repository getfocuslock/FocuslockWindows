using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Threading;
using System.Web.Script.Serialization;

namespace FocusLock.Watchdog
{
    public class WatchdogService : ServiceBase
    {
        private Timer _timer;
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static readonly string GuardFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "FocusLock", "watchdog_guard.json"
        );

        public WatchdogService()
        {
            ServiceName = "FocusLockWatchdog";
            CanStop = true;
            CanShutdown = true;
        }

        protected override void OnStart(string[] args)
        {
            _timer = new Timer(OnTick, null, 2000, 4000);
        }

        protected override void OnStop()
        {
            try { _timer?.Dispose(); } catch { }
        }

        private void OnTick(object state)
        {
            try
            {
                if (!File.Exists(GuardFile)) return;
                var map = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(GuardFile));
                if (map == null) return;
                bool strict = map.ContainsKey("strictActive") && Convert.ToBoolean(map["strictActive"]);
                string exePath = map.ContainsKey("desktopExePath") ? Convert.ToString(map["desktopExePath"]) : "";
                if (!strict || string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return;

                var running = Process.GetProcessesByName("FocusLock");
                if (running.Length == 0)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = exePath,
                            Arguments = "--restarted-by-watchdog",
                            UseShellExecute = true
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }
    }
}

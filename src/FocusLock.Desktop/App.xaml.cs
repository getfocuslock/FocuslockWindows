using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using FocusLock.Desktop.Core;
using FocusLock.Desktop.UI;
using Forms = System.Windows.Forms;

namespace FocusLock.Desktop
{
    public partial class App : Application
    {
        private Mutex _instanceMutex;
        private Forms.NotifyIcon _trayIcon;
        private MainWindow _mainWindow;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Silent elevated CLI mode invoked by Inno Setup or First-Startup UAC helper
            if (e.Args != null && e.Args.Any(a => a.Equals("--install-extensions", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    LocalStore.Load();
                    BrowserExtensionInstaller.InstallToAllBrowsers();
                    LocalStore.Current.FirstStartupExtensionsInstalled = true;
                    LocalStore.Save();
                }
                catch { }
                Shutdown(0);
                return;
            }

            _instanceMutex = new Mutex(true, "FocusLock_Desktop_SingleInstance_Mutex", out bool createdNew);
            if (!createdNew)
            {
                MessageBox.Show("FocusLock is already running in your system tray.", "FocusLock", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown(0);
                return;
            }

            LocalStore.Load();

            // FIRST-STARTUP AUTO-INSTALL OF INBUILT EXTENSIONS TO EVERY BROWSER (Chrome, Edge, Brave, Opera, Vivaldi, Firefox)!
            if (!LocalStore.Current.FirstStartupExtensionsInstalled)
            {
                Task.Run(() =>
                {
                    BrowserExtensionInstaller.TriggerElevatedInstallIfNeeded();
                    LocalStore.Current.FirstStartupExtensionsInstalled = true;
                    LocalStore.Save();
                });
            }
            else
            {
                // Keep extracted extension files & HKCU entries synced silently on every startup
                Task.Run(() => BrowserExtensionInstaller.InstallToAllBrowsers());
            }

            DesktopBlockerEngine.Start();
            DesktopBlockerEngine.AppBlockedRequested += OnAppBlockedRequested;
            DesktopBlockerEngine.ScheduleAlarmTriggered += OnScheduleAlarmTriggered;

            _ = Task.Run(async () => await FirebaseCloudClient.SyncEntitlementAndRoleAsync());

            SetupTrayIcon();

            _mainWindow = new MainWindow();
            MainWindow = _mainWindow;
            _mainWindow.Show();
        }

        private void SetupTrayIcon()
        {
            _trayIcon = new Forms.NotifyIcon
            {
                Icon = SystemIcons.Shield,
                Text = "FocusLock — Focus & Blocker Active",
                Visible = true
            };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open FocusLock", null, (s, e) => ShowMainWindow());
            menu.Items.Add("Auto-Install Browser Extensions", null, (s, e) =>
                Task.Run(() => BrowserExtensionInstaller.TriggerElevatedInstallIfNeeded()));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit FocusLock", null, (s, e) => TryExitApplication());
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += (s, e) => ShowMainWindow();
        }

        public void ShowMainWindow()
        {
            Dispatcher.Invoke(() =>
            {
                if (_mainWindow == null) _mainWindow = new MainWindow();
                _mainWindow.Show();
                if (_mainWindow.WindowState == WindowState.Minimized)
                    _mainWindow.WindowState = WindowState.Normal;
                _mainWindow.Activate();
                _mainWindow.Topmost = true;
                _mainWindow.Topmost = false;
            });
        }

        public void TryExitApplication()
        {
            if (DesktopBlockerEngine.IsStrictModeActiveNow())
            {
                MessageBox.Show(
                    "Strict Mode is currently active — FocusLock cannot be closed until your focus session, schedule, or Timed Strict Lock finishes.",
                    "Strict Mode Active",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning
                );
                return;
            }
            DesktopBlockerEngine.Stop();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            Shutdown(0);
        }

        private void OnAppBlockedRequested(string procName, string displayName, string reason, bool allowSnooze)
        {
            Dispatcher.Invoke(() =>
            {
                var overlay = new BlockOverlayWindow(procName, displayName, reason, allowSnooze);
                overlay.Show();
                overlay.Activate();
            });
        }

        private void OnScheduleAlarmTriggered(ScheduleItem schedule, int attemptNumber)
        {
            Dispatcher.Invoke(() =>
            {
                var alarmWin = new ScheduleAlarmWindow(schedule, attemptNumber, previewOnly: false);
                alarmWin.Closed += (s, e) =>
                {
                    DesktopBlockerEngine.IsAlarmPopupOpen = false;
                    if (DesktopBlockerEngine.Timer.IsActive) ShowMainWindow();
                };
                alarmWin.Show();
                alarmWin.Activate();
            });
        }
    }
}

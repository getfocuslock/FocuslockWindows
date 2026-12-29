using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace FocusLock.Desktop.Core
{
    public static class BrowserExtensionInstaller
    {
        public const string FirefoxExtensionId = "shield@focuslock.app";
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        public static string ProgramDataExtRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "FocusLock", "Extensions"
        );

        public static string BundledExtRoot => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "extensions");

        public static bool IsRunningAsAdmin()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(id);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        public static string GetChromiumExtensionId()
        {
            string[] candidates =
            {
                Path.Combine(BundledExtRoot, "extension_id.txt"),
                Path.Combine(ProgramDataExtRoot, "extension_id.txt")
            };
            foreach (var p in candidates)
            {
                try
                {
                    if (File.Exists(p))
                    {
                        var id = File.ReadAllText(p).Trim();
                        if (id.Length == 32) return id;
                    }
                }
                catch { }
            }
            // Deterministic fallback ID matching bundled key
            return "fclckshieldextensionid0000000001";
        }

        public static string GetUpdateXmlUrl()
        {
            string[] candidates =
            {
                Path.Combine(BundledExtRoot, "update_url.txt"),
                Path.Combine(ProgramDataExtRoot, "update_url.txt")
            };
            foreach (var p in candidates)
            {
                try
                {
                    if (File.Exists(p))
                    {
                        var url = File.ReadAllText(p).Trim();
                        if (!string.IsNullOrEmpty(url)) return url;
                    }
                }
                catch { }
            }
            string localXml = Path.Combine(ProgramDataExtRoot, "update-crx.xml");
            return new Uri(localXml).AbsoluteUri;
        }

        public static bool TriggerElevatedInstallIfNeeded()
        {
            if (IsRunningAsAdmin())
            {
                InstallToAllBrowsers();
                return true;
            }
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = Process.GetCurrentProcess().MainModule.FileName,
                    Arguments = "--install-extensions",
                    UseShellExecute = true,
                    Verb = "runas"
                };
                var proc = Process.Start(psi);
                proc?.WaitForExit(15000);
                return proc != null && proc.ExitCode == 0;
            }
            catch
            {
                // User declined UAC: still extract local unpacked extensions + HKCU policies!
                InstallToAllBrowsers();
                return false;
            }
        }

        /// <summary>
        /// Extracts inbuilt Chromium + Firefox extensions and installs policies/external-extension entries
        /// for Chrome, Microsoft Edge, Brave, Opera, Opera GX, Vivaldi, and Mozilla Firefox.
        /// </summary>
        public static List<BrowserInstallStatus> InstallToAllBrowsers()
        {
            string targetRoot = EnsureExtensionsExtracted();
            string extId = GetChromiumExtensionId();
            string updateUrl = GetUpdateXmlUrl();
            string crxPath = Path.Combine(targetRoot, "focuslock-chromium.crx");
            string xpiPath = Path.Combine(targetRoot, "focuslock-firefox.xpi");

            // Ensure local update-crx.xml always points to the local CRX as offline fallback
            try
            {
                string localXmlPath = Path.Combine(targetRoot, "update-crx.xml");
                if (File.Exists(crxPath) && !File.Exists(localXmlPath))
                {
                    string crxUri = new Uri(crxPath).AbsoluteUri;
                    string xml = $@"<?xml version='1.0' encoding='UTF-8'?>
<gupdate xmlns='http://www.google.com/update2/response' protocol='2.0'>
  <app appid='{extId}'>
    <updatecheck codebase='{crxUri}' version='1.0.0' />
  </app>
</gupdate>";
                    File.WriteAllText(localXmlPath, xml);
                }
            }
            catch { }

            var chromiumBrowsers = new[]
            {
                ("Google Chrome", @"SOFTWARE\Policies\Google\Chrome\ExtensionInstallForcelist", @"SOFTWARE\Google\Chrome\Extensions", @"SOFTWARE\WOW6432Node\Google\Chrome\Extensions", FindChromeExe()),
                ("Microsoft Edge", @"SOFTWARE\Policies\Microsoft\Edge\ExtensionInstallForcelist", @"SOFTWARE\Microsoft\Edge\Extensions", @"SOFTWARE\WOW6432Node\Microsoft\Edge\Extensions", FindEdgeExe()),
                ("Brave", @"SOFTWARE\Policies\BraveSoftware\Brave\ExtensionInstallForcelist", @"SOFTWARE\BraveSoftware\Brave\Extensions", @"SOFTWARE\WOW6432Node\BraveSoftware\Brave\Extensions", FindBraveExe()),
                ("Vivaldi", @"SOFTWARE\Policies\Vivaldi\ExtensionInstallForcelist", @"SOFTWARE\Vivaldi\Extensions", @"SOFTWARE\WOW6432Node\Vivaldi\Extensions", FindVivaldiExe()),
                ("Opera / Opera GX", @"SOFTWARE\Policies\Opera Software\ExtensionInstallForcelist", @"SOFTWARE\Opera Software\Extensions", @"SOFTWARE\WOW6432Node\Opera Software\Extensions", FindOperaExe())
            };

            var results = new List<BrowserInstallStatus>();

            foreach (var b in chromiumBrowsers)
            {
                bool installed = !string.IsNullOrEmpty(b.Item5);
                bool policyOk = false;

                // 1. Write Enterprise Force-Install Policy (HKLM if admin, plus HKCU fallback)
                policyOk |= WriteForcelistEntry(Registry.LocalMachine, b.Item2, extId, updateUrl);
                policyOk |= WriteForcelistEntry(Registry.CurrentUser, b.Item2, extId, updateUrl);

                // 2. Write External Extensions Registry (points directly to local CRX or update URL)
                policyOk |= WriteExternalCrxEntry(Registry.LocalMachine, b.Item3, extId, crxPath, updateUrl);
                policyOk |= WriteExternalCrxEntry(Registry.LocalMachine, b.Item4, extId, crxPath, updateUrl);
                policyOk |= WriteExternalCrxEntry(Registry.CurrentUser, b.Item3, extId, crxPath, updateUrl);

                results.Add(new BrowserInstallStatus
                {
                    BrowserName = b.Item1,
                    Engine = "Chromium",
                    IsInstalledOnPc = installed,
                    PolicyApplied = policyOk,
                    ExtensionLiveConnected = LocalExtensionBridge.IsBrowserConnected(b.Item1),
                    Detail = installed
                        ? (policyOk ? "Auto-install policy active (restart browser once if already open)" : "Unpacked extension ready in Extensions folder")
                        : "Not installed on this PC"
                });
            }

            // 3. Mozilla Firefox (distribution\policies.json)
            string firefoxDir = FindFirefoxDir();
            bool ffInstalled = !string.IsNullOrEmpty(firefoxDir);
            bool ffPolicyOk = false;
            if (ffInstalled)
            {
                ffPolicyOk = WriteFirefoxDistributionPolicy(firefoxDir, xpiPath);
            }
            results.Add(new BrowserInstallStatus
            {
                BrowserName = "Mozilla Firefox",
                Engine = "Firefox",
                IsInstalledOnPc = ffInstalled,
                PolicyApplied = ffPolicyOk,
                ExtensionLiveConnected = LocalExtensionBridge.IsBrowserConnected("Mozilla Firefox"),
                Detail = ffInstalled
                    ? (ffPolicyOk ? "distribution\\policies.json applied" : "Run as Admin to write Firefox policies.json")
                    : "Not installed on this PC"
            });

            return results;
        }

        public static List<BrowserInstallStatus> GetLiveStatusSnapshot()
        {
            string extId = GetChromiumExtensionId();
            var list = new List<BrowserInstallStatus>();

            var chromiumBrowsers = new[]
            {
                ("Google Chrome", @"SOFTWARE\Policies\Google\Chrome\ExtensionInstallForcelist", FindChromeExe()),
                ("Microsoft Edge", @"SOFTWARE\Policies\Microsoft\Edge\ExtensionInstallForcelist", FindEdgeExe()),
                ("Brave", @"SOFTWARE\Policies\BraveSoftware\Brave\ExtensionInstallForcelist", FindBraveExe()),
                ("Vivaldi", @"SOFTWARE\Policies\Vivaldi\ExtensionInstallForcelist", FindVivaldiExe()),
                ("Opera / Opera GX", @"SOFTWARE\Policies\Opera Software\ExtensionInstallForcelist", FindOperaExe())
            };

            foreach (var b in chromiumBrowsers)
            {
                bool installed = !string.IsNullOrEmpty(b.Item3);
                bool hasPolicy = HasForcelistEntry(Registry.LocalMachine, b.Item2, extId)
                    || HasForcelistEntry(Registry.CurrentUser, b.Item2, extId);
                bool live = LocalExtensionBridge.IsBrowserConnected(b.Item1);
                list.Add(new BrowserInstallStatus
                {
                    BrowserName = b.Item1,
                    Engine = "Chromium",
                    IsInstalledOnPc = installed,
                    PolicyApplied = hasPolicy,
                    ExtensionLiveConnected = live,
                    Detail = live ? "Extension live & protecting"
                        : (!installed ? "Not detected" : (hasPolicy ? "Installed — open/restart browser to connect" : "Pending setup"))
                });
            }

            string ffDir = FindFirefoxDir();
            bool ffInstalled = !string.IsNullOrEmpty(ffDir);
            bool ffPol = ffInstalled && File.Exists(Path.Combine(ffDir, "distribution", "policies.json"))
                && File.ReadAllText(Path.Combine(ffDir, "distribution", "policies.json")).Contains(FirefoxExtensionId);
            bool ffLive = LocalExtensionBridge.IsBrowserConnected("Mozilla Firefox");
            list.Add(new BrowserInstallStatus
            {
                BrowserName = "Mozilla Firefox",
                Engine = "Firefox",
                IsInstalledOnPc = ffInstalled,
                PolicyApplied = ffPol,
                ExtensionLiveConnected = ffLive,
                Detail = ffLive ? "Extension live & protecting"
                    : (!ffInstalled ? "Not detected" : (ffPol ? "Installed — open/restart Firefox to connect" : "Pending setup"))
            });

            return list;
        }

        public static string EnsureExtensionsExtracted()
        {
            string dest = ProgramDataExtRoot;
            try { Directory.CreateDirectory(dest); }
            catch
            {
                dest = Path.Combine(LocalStore.AppDataDir, "Extensions");
                Directory.CreateDirectory(dest);
            }
            if (Directory.Exists(BundledExtRoot))
            {
                CopyDirRecursive(BundledExtRoot, dest);
            }
            return dest;
        }

        private static void CopyDirRecursive(string srcDir, string dstDir)
        {
            Directory.CreateDirectory(dstDir);
            foreach (var file in Directory.GetFiles(srcDir))
            {
                try { File.Copy(file, Path.Combine(dstDir, Path.GetFileName(file)), true); } catch { }
            }
            foreach (var dir in Directory.GetDirectories(srcDir))
            {
                CopyDirRecursive(dir, Path.Combine(dstDir, Path.GetFileName(dir)));
            }
        }

        private static bool WriteForcelistEntry(RegistryKey hive, string subKey, string extId, string updateUrl)
        {
            try
            {
                using (var key = hive.CreateSubKey(subKey))
                {
                    if (key == null) return false;
                    string entryValue = $"{extId};{updateUrl}";
                    int maxNum = 0;
                    foreach (var name in key.GetValueNames())
                    {
                        var existing = key.GetValue(name)?.ToString() ?? "";
                        if (existing.StartsWith(extId + ";", StringComparison.OrdinalIgnoreCase))
                        {
                            key.SetValue(name, entryValue, RegistryValueKind.String);
                            return true;
                        }
                        if (int.TryParse(name, out int n) && n > maxNum) maxNum = n;
                    }
                    key.SetValue((maxNum + 1).ToString(), entryValue, RegistryValueKind.String);
                    return true;
                }
            }
            catch { return false; }
        }

        private static bool HasForcelistEntry(RegistryKey hive, string subKey, string extId)
        {
            try
            {
                using (var key = hive.OpenSubKey(subKey, false))
                {
                    if (key == null) return false;
                    foreach (var name in key.GetValueNames())
                    {
                        var val = key.GetValue(name)?.ToString() ?? "";
                        if (val.StartsWith(extId + ";", StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool WriteExternalCrxEntry(RegistryKey hive, string baseKey, string extId, string crxPath, string updateUrl)
        {
            try
            {
                using (var key = hive.CreateSubKey(baseKey + "\\" + extId))
                {
                    if (key == null) return false;
                    if (File.Exists(crxPath))
                    {
                        key.SetValue("path", crxPath, RegistryValueKind.String);
                        key.SetValue("version", "1.0.0", RegistryValueKind.String);
                    }
                    else
                    {
                        key.SetValue("update_url", updateUrl, RegistryValueKind.String);
                    }
                    return true;
                }
            }
            catch { return false; }
        }

        private static bool WriteFirefoxDistributionPolicy(string firefoxDir, string xpiPath)
        {
            try
            {
                string distDir = Path.Combine(firefoxDir, "distribution");
                Directory.CreateDirectory(distDir);
                string policyFile = Path.Combine(distDir, "policies.json");

                Dictionary<string, object> root = null;
                if (File.Exists(policyFile))
                {
                    try { root = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(policyFile)); } catch { }
                }
                if (root == null) root = new Dictionary<string, object>();

                var policies = root.ContainsKey("policies") && root["policies"] is Dictionary<string, object> pDict
                    ? pDict
                    : new Dictionary<string, object>();

                var extSettings = policies.ContainsKey("ExtensionSettings") && policies["ExtensionSettings"] is Dictionary<string, object> eDict
                    ? eDict
                    : new Dictionary<string, object>();

                string installUrl = File.Exists(xpiPath) ? new Uri(xpiPath).AbsoluteUri : "https://addons.mozilla.org/firefox/downloads/latest/focuslock-shield/latest.xpi";
                extSettings[FirefoxExtensionId] = new Dictionary<string, object>
                {
                    { "installation_mode", "force_installed" },
                    { "install_url", installUrl },
                    { "private_browsing", true }
                };

                policies["ExtensionSettings"] = extSettings;
                root["policies"] = policies;
                File.WriteAllText(policyFile, Json.Serialize(root));
                return true;
            }
            catch { return false; }
        }

        private static string FirstExisting(params string[] paths)
        {
            foreach (var p in paths)
            {
                if (!string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p))) return p;
            }
            return null;
        }

        private static string FindChromeExe() => FirstExisting(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Google\Chrome\Application\chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Google\Chrome\Application\chrome.exe")
        );

        private static string FindEdgeExe() => FirstExisting(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft\Edge\Application\msedge.exe")
        );

        private static string FindBraveExe() => FirstExisting(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"BraveSoftware\Brave-Browser\Application\brave.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"BraveSoftware\Brave-Browser\Application\brave.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"BraveSoftware\Brave-Browser\Application\brave.exe")
        );

        private static string FindVivaldiExe() => FirstExisting(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Vivaldi\Application\vivaldi.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Vivaldi\Application\vivaldi.exe")
        );

        private static string FindOperaExe() => FirstExisting(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Opera\opera.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Opera GX\opera.exe")
        );

        private static string FindFirefoxDir()
        {
            string p1 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Mozilla Firefox");
            if (File.Exists(Path.Combine(p1, "firefox.exe"))) return p1;
            string p2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Mozilla Firefox");
            if (File.Exists(Path.Combine(p2, "firefox.exe"))) return p2;
            return null;
        }
    }
}

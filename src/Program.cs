using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace GPSplitVPN
{
    static class Program
    {
        public const string SingleInstanceMutexName = "Local\\GPSplitVPN_SingleInstance_v1";
        public const string ShowWindowEventName = "Local\\GPSplitVPN_ShowWindowEvent_v1";
        private const int ASFW_ANY = -1;

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int dwProcessId);

        [STAThread]
        static int Main(string[] args)
        {
            if (args != null && args.Length > 0 && string.Equals(args[0], "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                return RunSelfTests();
            }

            bool createdNew;
            using (Mutex singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    SignalExistingInstance();
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                using (EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName))
                using (ManualResetEvent shutdownEvent = new ManualResetEvent(false))
                using (MainForm form = new MainForm())
                {
                    Thread wakeListener = new Thread(delegate()
                    {
                        WaitHandle[] handles = new WaitHandle[] { shutdownEvent, showEvent };
                        while (true)
                        {
                            int idx = WaitHandle.WaitAny(handles);
                            if (idx == 0)
                            {
                                break;
                            }
                            if (idx == 1)
                            {
                                try
                                {
                                    for (int w = 0; w < 20 && !form.IsDisposed && !form.IsHandleCreated; w++)
                                    {
                                        Thread.Sleep(50);
                                    }
                                    if (!form.IsDisposed && form.IsHandleCreated)
                                    {
                                        form.BeginInvoke(new Action(form.RestoreFromTray));
                                    }
                                }
                                catch
                                {
                                }
                            }
                        }
                    });
                    wakeListener.IsBackground = true;
                    wakeListener.Name = "SingleInstanceWakeListener";
                    wakeListener.Start();

                    try
                    {
                        Application.Run(form);
                    }
                    finally
                    {
                        shutdownEvent.Set();
                        wakeListener.Join(1000);
                    }
                }

                try { singleInstanceMutex.ReleaseMutex(); } catch { }
                GC.KeepAlive(singleInstanceMutex);
            }

            return 0;
        }

        private static void SignalExistingInstance()
        {
            try
            {
                AllowSetForegroundWindow(ASFW_ANY);
            }
            catch
            {
            }

            for (int attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    using (EventWaitHandle showEvent = EventWaitHandle.OpenExisting(ShowWindowEventName))
                    {
                        showEvent.Set();
                        return;
                    }
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    Thread.Sleep(100);
                }
                catch
                {
                    break;
                }
            }
        }

        private static int RunSelfTests()
        {
            List<string> failures = new List<string>();

            // 1. WhitelistParser table entries tests (mandatory IP + optional Note + dedup + invalid)
            List<WhitelistEntry> entries = new List<WhitelistEntry>();
            entries.Add(new WhitelistEntry("10.0.0.10", "Contoh SSH Internal"));
            entries.Add(new WhitelistEntry("203.0.113.10", "app.example.com"));
            entries.Add(new WhitelistEntry("10.0.0.10/32", "duplikat"));
            entries.Add(new WhitelistEntry("10.0.99.5/16", "subnet"));
            entries.Add(new WhitelistEntry("", "")); // empty row ignored
            entries.Add(new WhitelistEntry("", "note tanpa ip")); // error: IP mandatory
            entries.Add(new WhitelistEntry("bad-ip", "salah")); // error: invalid IP

            WhitelistParseResult r1 = WhitelistParser.ParseEntries(entries);
            if (r1.ValidCidrs.Count != 3
                || r1.ValidCidrs[0] != "10.0.0.10/32"
                || r1.ValidCidrs[1] != "203.0.113.10/32"
                || r1.ValidCidrs[2] != "10.0.0.0/16")
            {
                failures.Add("WhitelistParser valid CIDRs mismatch: " + string.Join(",", r1.ValidCidrs));
            }
            if (r1.Errors.Count != 2)
            {
                failures.Add("WhitelistParser error count mismatch: " + r1.Errors.Count);
            }

            // Legacy migration check
            List<WhitelistEntry> migrated = WhitelistParser.MigrateLegacyText("# hdr\r\n10.0.0.10 # ssh\r\n203.0.113.10\r\n");
            if (migrated.Count != 2 || migrated[0].Note != "ssh" || migrated[1].Ip != "203.0.113.10")
            {
                failures.Add("MigrateLegacyText failed");
            }

            // 2. DPAPI ConfigStore round-trip with table entries
            string tmpCfg = Path.Combine(Path.GetTempPath(), "gp_split_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                AppConfig cfg = AppConfig.CreateDefault();
                cfg.PortalUrl = "vpn.example.com";
                cfg.Email = "user@example.com";
                cfg.Username = "u12345";
                cfg.PasswordDpapi = ConfigStore.EncryptPassword("P@ssw0rd!Test#1");
                ConfigStore.Save(tmpCfg, cfg);
                AppConfig loaded = ConfigStore.Load(tmpCfg);
                string dec = ConfigStore.DecryptPassword(loaded.PasswordDpapi);
                if (loaded.PortalUrl != "vpn.example.com"
                    || loaded.Email != "user@example.com"
                    || dec != "P@ssw0rd!Test#1"
                    || loaded.WhitelistEntries.Count != 2
                    || loaded.WhitelistEntries[0].Note != "Contoh SSH Internal")
                {
                    failures.Add("ConfigStore DPAPI + table round-trip failed");
                }
            }
            finally
            {
                if (File.Exists(tmpCfg)) File.Delete(tmpCfg);
            }

            // 3. SamlAuth HTML/Callback/ISAM parser tests
            string cb = SamlAuth.ExtractCallback("<html><body>globalprotectcallback:abc123&amp;x=1</body></html>");
            if (cb != "globalprotectcallback:abc123&x=1")
            {
                failures.Add("ExtractCallback failed: " + cb);
            }
            string isam = SamlAuth.ExtractIsamError("<script>if (\"HPDIA0200W Authentication failed.\" == \"\") {}</script>");
            if (isam != "HPDIA0200W Authentication failed.")
            {
                failures.Add("ExtractIsamError failed: " + isam);
            }
            List<HtmlFormInfo> forms = SamlAuth.ParseForms(
                "<form method='post' action='/pkmslogin.form'><input name=\"username\" value=\"\"><input name='password' value=''></form>");
            if (forms.Count != 1 || forms[0].Method != "POST" || forms[0].Action != "/pkmslogin.form" || forms[0].Inputs.Count != 2)
            {
                failures.Add("ParseForms failed");
            }
            string meta = SamlAuth.ExtractMetaRefresh("<meta http-equiv=\"refresh\" content=\"0; url=globalprotectcallback:tok99\">");
            if (meta != "globalprotectcallback:tok99")
            {
                failures.Add("ExtractMetaRefresh failed: " + meta);
            }

            // 4. VpnController log parser & remaining session formatting
            VpnController vc = new VpnController();
            vc.ParseLogLineForState("[2026-12-13T14:00:41Z INFO gptunnel::monitor] VPN transport: IPsec (ESP)");
            vc.ParseLogLineForState("[2026-12-13T14:00:45Z INFO gptunnel::configuration] VPN interface: gw.example.com");
            vc.ParseLogLineForState("[2026-12-13T14:00:45Z INFO gptunnel::configuration] VPN IPv4: 100.64.0.10/32");
            vc.ParseLogLineForState("[2026-12-13T14:00:45Z INFO gptunnel::configuration] VPN gateway IP: 198.51.100.10");
            vc.ParseLogLineForState("[2026-12-13T14:00:45Z INFO gptunnel::configuration] VPN DNS: 100.64.0.1");
            long futureUnix = (long)(DateTimeOffset.UtcNow.AddHours(7).AddMinutes(30) - new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero)).TotalSeconds;
            vc.ParseLogLineForState(string.Format("[2026-12-13T14:00:45Z INFO gpclient::connect::gateway] VPN session info: lifetime_secs=28800 (8h), user_expires={0} (2026-12-14 05:00:41, in 7h 59m 56s)", futureUnix));
            VpnSessionState snap = vc.GetStateSnapshot();
            if (snap.VpnIpv4 != "100.64.0.10/32"
                || snap.GatewayIp != "198.51.100.10"
                || snap.Transport != "IPsec (ESP)"
                || snap.LifetimeSecs != 28800
                || snap.UserExpiresUnix != futureUnix)
            {
                failures.Add("VpnController log parsing failed");
            }
            string rem = MainForm.FormatRemainingSession(snap);
            if (string.IsNullOrEmpty(rem) || rem == "-")
            {
                failures.Add("FormatRemainingSession failed: " + rem);
            }

            // 5. Integration test: mock gpclient writing ALL logs to STDERR (with ANSI codes)
            string mockDir = Path.Combine(Path.GetTempPath(), "gp_mock_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(mockDir);
            try
            {
                string mockConn = Path.Combine(mockDir, "mock_connect.cmd");
                File.WriteAllText(mockConn,
                    "@echo off\r\n" +
                    "echo [2026-12-13T14:00:41Z INFO gptunnel::monitor] VPN transport: IPsec (ESP) 1>&2\r\n" +
                    "echo [2026-12-13T14:00:42Z WARN openconnect::ffi] Using Wintun device 'gw.example.com', index 16 1>&2\r\n" +
                    "echo [2026-12-13T14:00:45Z INFO gptunnel::configuration] VPN interface: gw.example.com 1>&2\r\n" +
                    "echo [2026-12-13T14:00:45Z INFO gptunnel::configuration] VPN IPv4: 100.64.0.10/32 1>&2\r\n" +
                    "echo [2026-12-13T14:00:45Z INFO gptunnel::configuration] VPN gateway IP: 198.51.100.10 1>&2\r\n" +
                    "echo [2026-12-13T14:00:45Z INFO gptunnel::configuration] VPN DNS: 100.64.0.1 1>&2\r\n" +
                    "echo [2026-12-13T14:00:45Z INFO openconnect::vpn] Connected to VPN, pipe_fd: 944 1>&2\r\n" +
                    "echo [2026-12-13T14:00:45Z INFO gpclient::connect::gateway] VPN session info: lifetime_secs=28800 (8h), user_expires=" + futureUnix + " 1>&2\r\n" +
                    "ping -n 4 127.0.0.1 >nul\r\n");

                VpnController vcLive = new VpnController();
                vcLive.GpClientPathOverride = mockConn;
                vcLive.SkipSystemNetworkOps = true;

                AppConfig testCfg = AppConfig.CreateDefault();
                testCfg.PortalUrl = "vpn.example.com";
                testCfg.AutoReconnect = false;
                List<string> wl = new List<string>(new[] { "10.0.0.10/32", "203.0.113.10/32" });
                vcLive.Start(testCfg, wl);

                bool reachedConnected = false;
                int appliedRoutes = 0;
                for (int w = 0; w < 40; w++)
                {
                    System.Threading.Thread.Sleep(100);
                    VpnSessionState sNow = vcLive.GetStateSnapshot();
                    if (sNow.Status == ConnectionStatus.Connected && sNow.AppliedRouteCount == 2)
                    {
                        reachedConnected = true;
                        appliedRoutes = sNow.AppliedRouteCount;
                        break;
                    }
                }
                vcLive.StopAndWait(3000);
                if (!reachedConnected || appliedRoutes != 2)
                {
                    failures.Add("STDERR integration test failed: reachedConnected=" + reachedConnected + " appliedRoutes=" + appliedRoutes);
                }
                if (string.IsNullOrEmpty(vcLive.LastLaunchArgs) || vcLive.LastLaunchArgs.IndexOf("--hip", StringComparison.Ordinal) < 0)
                {
                    failures.Add("Expected --hip in gpclient args, got: " + vcLive.LastLaunchArgs);
                }

                // 6. Integration test: MaxRetries stops cleanly after exactly 3 failures
                string mockFail = Path.Combine(mockDir, "mock_fail.cmd");
                File.WriteAllText(mockFail,
                    "@echo off\r\n" +
                    "echo Error: simulated network failure 1>&2\r\n" +
                    "exit /b 1\r\n");

                VpnController vcRetry = new VpnController();
                vcRetry.GpClientPathOverride = mockFail;
                vcRetry.SkipSystemNetworkOps = true;
                int failLogCount = 0;
                vcRetry.LogMessage += delegate(string m)
                {
                    if (m.IndexOf("Batas maksimal retry (3x)", StringComparison.Ordinal) >= 0) failLogCount++;
                };
                AppConfig retryCfg = AppConfig.CreateDefault();
                retryCfg.AutoReconnect = true;
                retryCfg.MaxRetries = 3;
                vcRetry.Start(retryCfg, wl);

                for (int w = 0; w < 60 && vcRetry.IsRunning; w++)
                {
                    System.Threading.Thread.Sleep(100);
                }
                VpnSessionState retrySnap = vcRetry.GetStateSnapshot();
                if (vcRetry.IsRunning || failLogCount != 1 || retrySnap.StatusDetail.IndexOf("3x", StringComparison.Ordinal) < 0)
                {
                    failures.Add("MaxRetries integration test failed: running=" + vcRetry.IsRunning + " failLogCount=" + failLogCount + " detail=" + retrySnap.StatusDetail);
                }
            }
            finally
            {
                try { Directory.Delete(mockDir, true); } catch { }
            }

            if (failures.Count > 0)
            {
                File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest_result.txt"),
                    "FAIL\r\n" + string.Join("\r\n", failures));
                return 1;
            }

            File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest_result.txt"),
                "PASS\r\nAll 6 test suites passed (including STDERR live connect + MaxRetries=3).\r\nSample remaining: " + rem);
            return 0;
        }
    }
}

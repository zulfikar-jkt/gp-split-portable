using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace GPSplitVPN
{
    public class VpnController
    {
        private readonly object _sync = new object();
        private readonly object _routeLock = new object();
        private readonly VpnSessionState _state = new VpnSessionState();

        private volatile bool _stopRequested;
        private volatile bool _running;
        private Process _activeProc;
        private Thread _workerThread;

        private AppConfig _currentConfig;
        private List<string> _currentWhitelist = new List<string>();

        // Optional hooks for automated self-testing
        internal string GpClientPathOverride;
        internal bool SkipSystemNetworkOps;
        internal string LastLaunchArgs;

        private static readonly Regex AnsiRegex = new Regex(
            @"\x1B\[[0-9;?]*[A-Za-z]",
            RegexOptions.Compiled);

        private static readonly Regex AuthServerRegex = new Regex(
            @"auth server started at:\s*(http://127\.0\.0\.1:\d+/\S+)",
            RegexOptions.Compiled);

        private static readonly Regex InnerGwRegex = new Regex(
            @"inner_gw=([0-9]+\.[0-9]+\.[0-9]+\.[0-9]+)",
            RegexOptions.Compiled);

        private static readonly Regex WintunDeviceRegex = new Regex(
            @"Using Wintun device '([^']+)',\s*index\s+(\d+)",
            RegexOptions.Compiled);

        private static readonly Regex VpnInterfaceRegex = new Regex(
            @"VPN interface:\s*(.+)$",
            RegexOptions.Compiled);

        private static readonly Regex VpnIpv4Regex = new Regex(
            @"VPN IPv4:\s*([0-9./]+)",
            RegexOptions.Compiled);

        private static readonly Regex VpnGwIpRegex = new Regex(
            @"VPN gateway IP:\s*([0-9.]+)",
            RegexOptions.Compiled);

        private static readonly Regex VpnDnsRegex = new Regex(
            @"VPN DNS:\s*([0-9.]+)",
            RegexOptions.Compiled);

        private static readonly Regex VpnTransportRegex = new Regex(
            @"VPN transport:\s*(.+)$",
            RegexOptions.Compiled);

        private static readonly Regex SessionInfoRegex = new Regex(
            @"lifetime_secs=(\d+).*?user_expires=(\d+)",
            RegexOptions.Compiled);

        public event Action<VpnSessionState> StateChanged;
        public event Action<string> LogMessage;
        public event Action<string> FatalAuthError;

        public bool IsRunning
        {
            get { return _running; }
        }

        public VpnSessionState GetStateSnapshot()
        {
            lock (_sync)
            {
                return _state.Clone();
            }
        }

        private void EmitLog(string msg)
        {
            Action<string> handler = LogMessage;
            if (handler != null)
            {
                string line = string.Format("[{0}] {1}", DateTime.Now.ToString("HH:mm:ss"), msg);
                handler(line);
            }
        }

        private void EmitState()
        {
            VpnSessionState snap = GetStateSnapshot();
            Action<VpnSessionState> handler = StateChanged;
            if (handler != null)
            {
                handler(snap);
            }
        }

        public static string StripAnsi(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return AnsiRegex.Replace(text, "");
        }

        public void ParseLogLineForState(string rawLine)
        {
            if (string.IsNullOrEmpty(rawLine)) return;
            string line = StripAnsi(rawLine);
            bool changed = false;
            lock (_sync)
            {
                Match mInner = InnerGwRegex.Match(line);
                if (mInner.Success)
                {
                    _state.InnerGw = mInner.Groups[1].Value.Trim();
                }

                Match mWintun = WintunDeviceRegex.Match(line);
                if (mWintun.Success)
                {
                    _state.InterfaceName = mWintun.Groups[1].Value.Trim();
                    _state.InterfaceIndex = mWintun.Groups[2].Value.Trim();
                    changed = true;
                }

                Match mIf = VpnInterfaceRegex.Match(line);
                if (mIf.Success)
                {
                    _state.InterfaceName = mIf.Groups[1].Value.Trim();
                    if (string.IsNullOrEmpty(_state.GatewayName))
                    {
                        _state.GatewayName = _state.InterfaceName;
                    }
                    changed = true;
                }

                Match mIp = VpnIpv4Regex.Match(line);
                if (mIp.Success)
                {
                    _state.VpnIpv4 = mIp.Groups[1].Value.Trim();
                    changed = true;
                }

                Match mGwIp = VpnGwIpRegex.Match(line);
                if (mGwIp.Success)
                {
                    _state.GatewayIp = mGwIp.Groups[1].Value.Trim();
                    changed = true;
                }

                Match mDns = VpnDnsRegex.Match(line);
                if (mDns.Success)
                {
                    _state.VpnDns = mDns.Groups[1].Value.Trim();
                }

                Match mTrans = VpnTransportRegex.Match(line);
                if (mTrans.Success)
                {
                    _state.Transport = mTrans.Groups[1].Value.Trim();
                    changed = true;
                }

                Match mSess = SessionInfoRegex.Match(line);
                if (mSess.Success)
                {
                    int life;
                    long exp;
                    if (int.TryParse(mSess.Groups[1].Value, out life))
                    {
                        _state.LifetimeSecs = life;
                    }
                    if (long.TryParse(mSess.Groups[2].Value, out exp))
                    {
                        _state.UserExpiresUnix = exp;
                    }
                    changed = true;
                }
            }
            if (changed) EmitState();
        }

        public void Start(AppConfig cfg, List<string> whitelistCidrs)
        {
            if (_running) return;

            _currentConfig = cfg;
            _currentWhitelist = new List<string>(whitelistCidrs);
            _stopRequested = false;
            _running = true;

            lock (_sync)
            {
                _state.Reset();
                _state.Status = ConnectionStatus.Connecting;
                _state.StatusDetail = "Menyambungkan ke VPN...";
            }
            EmitState();

            _workerThread = new Thread(WorkerLoop);
            _workerThread.IsBackground = true;
            _workerThread.Start();
        }

        public void Stop()
        {
            _stopRequested = true;
            Process p = _activeProc;
            if (p != null)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        NetworkManager.KillProcessTree(p.Id);
                    }
                }
                catch { }
            }
        }

        public void StopAndWait(int timeoutMs)
        {
            Stop();
            Thread t = _workerThread;
            if (t != null && t.IsAlive)
            {
                t.Join(timeoutMs);
            }
            if (!SkipSystemNetworkOps)
            {
                NetworkManager.CleanupGpNrpt(EmitLog, false);
            }
        }

        public void UpdateRuntimeOptions(bool autoReconnect, bool useCookieCache, int maxRetries)
        {
            if (_currentConfig != null)
            {
                _currentConfig.AutoReconnect = autoReconnect;
                _currentConfig.UseCookieCache = useCookieCache;
                _currentConfig.MaxRetries = maxRetries < 0 ? 0 : maxRetries;
            }
        }

        public void UpdateWhitelistLive(List<string> newWhitelistCidrs)
        {
            lock (_routeLock)
            {
                _currentWhitelist = new List<string>(newWhitelistCidrs);
            }

            VpnSessionState snap = GetStateSnapshot();
            if (snap.Status == ConnectionStatus.Connected)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    ApplyRoutesNow(false);
                });
            }
        }

        public void NotifySystemResume()
        {
            if (!_running || _stopRequested || SkipSystemNetworkOps) return;
            EmitLog("Sistem bangun dari sleep — memeriksa koneksi VPN...");
            Process p = _activeProc;
            VpnSessionState snap = GetStateSnapshot();
            if (snap.Status == ConnectionStatus.Connected && p != null && !p.HasExited)
            {
                string ifIdx = NetworkManager.FindVpnInterfaceIndex(snap.InterfaceName);
                if (string.IsNullOrEmpty(ifIdx))
                {
                    EmitLog("Adapter VPN hilang setelah sleep, memicu reconnect...");
                    NetworkManager.KillProcessTree(p.Id);
                }
            }
        }

        private void ApplyRoutesNow(bool waitForNrpt)
        {
            if (SkipSystemNetworkOps)
            {
                lock (_sync)
                {
                    _state.AppliedRouteCount = _currentWhitelist.Count;
                }
                EmitState();
                return;
            }

            lock (_routeLock)
            {
                VpnSessionState snap = GetStateSnapshot();
                string ifIdx = snap.InterfaceIndex;
                if (string.IsNullOrEmpty(ifIdx))
                {
                    ifIdx = NetworkManager.FindVpnInterfaceIndex(snap.InterfaceName);
                }
                if (string.IsNullOrEmpty(ifIdx))
                {
                    EmitLog("Adapter VPN belum ditemukan untuk menerapkan split route.");
                    return;
                }

                List<string> listCopy = new List<string>(_currentWhitelist);
                int count = NetworkManager.ApplyWhitelistRoutes(ifIdx, listCopy, snap, waitForNrpt, EmitLog);
                lock (_sync)
                {
                    _state.InterfaceIndex = ifIdx;
                    _state.AppliedRouteCount = count;
                }
                EmitState();
            }
        }

        private void WorkerLoop()
        {
            string finalDetail = "Siap disambungkan";
            ConnectionStatus finalStatus = ConnectionStatus.Disconnected;

            try
            {
                string gpSource = "override";
                string gpExe = !string.IsNullOrEmpty(GpClientPathOverride)
                    ? GpClientPathOverride
                    : NetworkManager.FindGpClientExe(out gpSource);

                if (string.IsNullOrEmpty(gpExe))
                {
                    EmitLog("ERROR: gpclient.exe tidak ditemukan (cek folder bin\\" + NetworkManager.GetNativeOsArch() + ").");
                    finalDetail = "gpclient.exe tidak ditemukan";
                    return;
                }
                if (string.IsNullOrEmpty(GpClientPathOverride))
                {
                    EmitLog("Engine VPN: gpclient (" + gpSource + ")");
                }

                if (!SkipSystemNetworkOps)
                {
                    NetworkManager.EnsureGpClientRuntimeEnvironment(EmitLog);
                    NetworkManager.KillOrphanGpClient(EmitLog);
                    NetworkManager.CleanupGpNrpt(EmitLog, false);
                }

                int consecutiveFailures = 0;

                while (!_stopRequested)
                {
                    bool wasConnected;
                    bool fatalAuth;
                    bool samlAttempted;
                    bool tunnelConflict;
                    bool invalidCookie;

                    int rc = RunOnce(gpExe, out wasConnected, out fatalAuth, out samlAttempted, out tunnelConflict, out invalidCookie);

                    if (!SkipSystemNetworkOps)
                    {
                        NetworkManager.CleanupGpNrpt(EmitLog, false);
                    }

                    if (_stopRequested)
                    {
                        EmitLog("VPN diputuskan oleh pengguna.");
                        finalDetail = "Terputus";
                        break;
                    }

                    if (fatalAuth)
                    {
                        finalStatus = ConnectionStatus.AuthError;
                        finalDetail = "Login ditolak — cek username/password";
                        break;
                    }

                    if (!_currentConfig.AutoReconnect)
                    {
                        EmitLog("gpclient berhenti (rc=" + rc + "). Auto-reconnect nonaktif.");
                        finalDetail = "Terputus (auto-reconnect nonaktif)";
                        break;
                    }

                    int maxRetries = _currentConfig.MaxRetries;

                    if (wasConnected)
                    {
                        consecutiveFailures = 0;
                        if (invalidCookie && !SkipSystemNetworkOps)
                        {
                            NetworkManager.ClearCookieCache(EmitLog, "cookie expired");
                        }
                        EmitLog("Koneksi terputus / rekey (rc=" + rc + "). Auto-reconnect dalam 3 detik...");
                        lock (_sync)
                        {
                            _state.Reset();
                            _state.Status = ConnectionStatus.Reconnecting;
                            _state.ReconnectAttempt = 1;
                            _state.StatusDetail = "Terputus — reconnect otomatis (3d)...";
                        }
                        EmitState();
                        InterruptibleSleep(SkipSystemNetworkOps ? 150 : 3000);
                        continue;
                    }

                    if (tunnelConflict && !SkipSystemNetworkOps)
                    {
                        NetworkManager.KillOrphanGpClient(EmitLog);
                    }

                    consecutiveFailures++;

                    if (maxRetries > 0 && consecutiveFailures >= maxRetries)
                    {
                        EmitLog(string.Format("Batas maksimal retry ({0}x) tercapai. Koneksi dihentikan.", maxRetries));
                        finalDetail = string.Format("Gagal connect (batas retry {0}x tercapai)", maxRetries);
                        break;
                    }

                    if (!SkipSystemNetworkOps
                        && (invalidCookie || (!tunnelConflict && !samlAttempted && consecutiveFailures >= 2)))
                    {
                        NetworkManager.ClearCookieCache(EmitLog, invalidCookie ? "cookie tidak valid" : "gagal start 2x tanpa SAML");
                    }

                    int backoffSec = Math.Min(60, 5 * (1 << Math.Min(consecutiveFailures - 1, 4)));
                    string retryLabel = maxRetries > 0
                        ? string.Format("{0}/{1}", consecutiveFailures, maxRetries)
                        : string.Format("ke-{0}", consecutiveFailures);

                    EmitLog(string.Format("Gagal connect (rc={0}, percobaan {1}). Coba ulang dalam {2} detik...",
                        rc, retryLabel, backoffSec));

                    lock (_sync)
                    {
                        _state.Reset();
                        _state.Status = ConnectionStatus.Reconnecting;
                        _state.ReconnectAttempt = consecutiveFailures;
                        _state.StatusDetail = string.Format("Retry {0} dalam {1} detik...", retryLabel, backoffSec);
                    }
                    EmitState();
                    InterruptibleSleep(SkipSystemNetworkOps ? 100 : backoffSec * 1000);
                }
            }
            finally
            {
                _activeProc = null;
                _running = false;
                lock (_sync)
                {
                    _state.Reset();
                    _state.Status = finalStatus;
                    _state.StatusDetail = finalDetail;
                }
                EmitState();
            }
        }

        private string ResolveBackgroundGateway(string portal)
        {
            if (!string.IsNullOrWhiteSpace(_currentConfig.Gateway))
            {
                return _currentConfig.Gateway.Trim();
            }
            return AppConfig.DefaultGateway;
        }

        private int RunOnce(
            string gpExe,
            out bool wasConnected,
            out bool fatalAuth,
            out bool samlAttempted,
            out bool tunnelConflict,
            out bool invalidCookie)
        {
            bool localConnected = false;
            bool localFatalAuth = false;
            bool localSamlAttempted = false;
            bool localTunnelConflict = false;
            bool localInvalidCookie = false;

            string portal = string.IsNullOrWhiteSpace(_currentConfig.PortalUrl)
                ? AppConfig.DefaultPortal : _currentConfig.PortalUrl.Trim();
            portal = Regex.Replace(portal, @"^https?://", "", RegexOptions.IgnoreCase).TrimEnd('/');

            string bgGateway = ResolveBackgroundGateway(portal);

            StringBuilder args = new StringBuilder();
            args.Append("connect ");
            args.Append(QuoteArg(portal));
            args.Append(" --browser manual --browser-listen 127.0.0.1");

            if (!string.IsNullOrWhiteSpace(_currentConfig.Email))
            {
                args.Append(" --user ");
                args.Append(QuoteArg(_currentConfig.Email.Trim()));
            }
            if (!string.IsNullOrWhiteSpace(bgGateway))
            {
                args.Append(" --gateway ");
                args.Append(QuoteArg(bgGateway));
            }
            else
            {
                args.Append(" --auto-gateway");
            }
            if (_currentConfig.UseCookieCache)
            {
                args.Append(" --cookie-cache");
            }
            if (!_currentConfig.DisableHip)
            {
                args.Append(" --hip");
            }

            LastLaunchArgs = args.ToString();
            EmitLog("Menghubungkan ke " + portal
                + (_currentConfig.UseCookieCache ? " (cookie cache" : " (fresh login")
                + (_currentConfig.DisableHip ? ", tanpa HIP)" : ", +HIP)") + "...");

            lock (_sync)
            {
                _state.Status = ConnectionStatus.Connecting;
                _state.StatusDetail = "Menghubungi " + portal + "...";
            }
            EmitState();

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = gpExe;
            string gpDir = Path.GetDirectoryName(gpExe);
            if (!string.IsNullOrEmpty(gpDir) && Directory.Exists(gpDir))
            {
                psi.WorkingDirectory = gpDir;
            }
            string gpAuthExe = NetworkManager.FindSiblingGpAuthExe(gpExe);
            if (!string.IsNullOrEmpty(gpAuthExe))
            {
                psi.EnvironmentVariables["GP_AUTH_BINARY"] = gpAuthExe;
            }
            psi.Arguments = args.ToString();
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            Process proc = new Process();
            proc.StartInfo = psi;
            proc.Start();
            _activeProc = proc;

            DateTime startUtc = DateTime.UtcNow;
            DateTime transportUnavailableSinceUtc = DateTime.MinValue;
            ManualResetEvent stopWatchdog = new ManualResetEvent(false);
            HashSet<string> handledUrls = new HashSet<string>(StringComparer.Ordinal);
            object lineLock = new object();

            // Unified line handler for BOTH stdout AND stderr (gpclient writes Rust logs to stderr!)
            Action<string> handleLine = delegate(string rawLine)
            {
                if (rawLine == null) return;
                string line = StripAnsi(rawLine).TrimEnd('\r', '\n');
                if (line.Length == 0) return;

                ParseLogLineForState(line);

                bool triggerSaml = false;
                string samlUrl = null;
                bool triggerConnected = false;

                lock (lineLock)
                {
                    if (line.IndexOf("VPN transport: Unavailable", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (transportUnavailableSinceUtc == DateTime.MinValue)
                        {
                            transportUnavailableSinceUtc = DateTime.UtcNow;
                        }
                    }
                    else if (line.IndexOf("VPN transport:", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        transportUnavailableSinceUtc = DateTime.MinValue;
                    }

                    if (line.IndexOf("auth-failed-invalid-cookie", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("Cookie is no longer valid", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        localInvalidCookie = true;
                        EmitLog("Cookie expired — akan login SAML ulang otomatis.");
                    }

                    if (line.IndexOf("Another GP Connect system tunnel", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        localTunnelConflict = true;
                        EmitLog("Terdeteksi tunnel GP Connect lain yang masih aktif.");
                    }

                    if (line.IndexOf("WARN", StringComparison.Ordinal) >= 0
                        || line.IndexOf("ERROR", StringComparison.Ordinal) >= 0
                        || line.IndexOf("Error:", StringComparison.Ordinal) >= 0
                        || line.IndexOf("VPN ", StringComparison.Ordinal) >= 0
                        || line.IndexOf("Connected to VPN", StringComparison.Ordinal) >= 0
                        || line.IndexOf("auth server started", StringComparison.Ordinal) >= 0
                        || line.IndexOf("Using Wintun", StringComparison.Ordinal) >= 0
                        || line.IndexOf("Failed", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("HIP", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("rekey", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("dpd", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("disconnect", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("exiting", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        EmitLog(line);
                    }

                    Match mAuth = AuthServerRegex.Match(line);
                    if (mAuth.Success)
                    {
                        string authUrl = mAuth.Groups[1].Value;
                        if (handledUrls.Add(authUrl))
                        {
                            localSamlAttempted = true;
                            triggerSaml = true;
                            samlUrl = authUrl;
                        }
                    }

                    if (line.IndexOf("Connected to VPN", StringComparison.Ordinal) >= 0 && !localConnected)
                    {
                        localConnected = true;
                        transportUnavailableSinceUtc = DateTime.MinValue;
                        triggerConnected = true;
                    }
                }

                if (triggerSaml && !string.IsNullOrEmpty(samlUrl))
                {
                    lock (_sync)
                    {
                        _state.StatusDetail = "Autentikasi SAML otomatis...";
                    }
                    EmitState();

                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        try
                        {
                            string plainPwd = ConfigStore.DecryptPassword(_currentConfig.PasswordDpapi);
                            string callback = SamlAuth.PerformHeadlessSaml(
                                samlUrl,
                                (_currentConfig.Email ?? "").Trim(),
                                (_currentConfig.Username ?? "").Trim(),
                                plainPwd,
                                EmitLog);

                            lock (lineLock)
                            {
                                if (!proc.HasExited)
                                {
                                    proc.StandardInput.WriteLine(callback);
                                    proc.StandardInput.Flush();
                                }
                            }
                            EmitLog("Callback SAML berhasil dikirim ke gpclient.");
                        }
                        catch (AuthCredentialException ex)
                        {
                            EmitLog("FATAL AUTH: " + ex.Message);
                            lock (lineLock) { localFatalAuth = true; }
                            Action<string> errHandler = FatalAuthError;
                            if (errHandler != null) errHandler(ex.Message);
                            NetworkManager.KillProcessTree(proc.Id);
                        }
                        catch (Exception ex)
                        {
                            EmitLog("ERROR SAML: " + ex.Message);
                            NetworkManager.KillProcessTree(proc.Id);
                        }
                    });
                }

                if (triggerConnected)
                {
                    lock (_sync)
                    {
                        _state.Status = ConnectionStatus.Connected;
                        _state.StatusDetail = "Tersambung • Split-tunnel aktif";
                        _state.ConnectedAtUtc = DateTime.UtcNow;
                        _state.ReconnectAttempt = 0;
                    }
                    EmitState();

                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        Thread.Sleep(SkipSystemNetworkOps ? 50 : 1500);
                        if (!_stopRequested && !proc.HasExited)
                        {
                            ApplyRoutesNow(true);
                        }
                    });
                }

                if (_stopRequested)
                {
                    NetworkManager.KillProcessTree(proc.Id);
                }
            };

            // Watchdog runs every 15s: guards startup hang, dead adapter, stuck Unavailable transport, and route/NRPT drift
            Thread watchdog = new Thread(delegate()
            {
                int downChecks = 0;
                while (!stopWatchdog.WaitOne(15000))
                {
                    if (_stopRequested || proc.HasExited) break;

                    bool isConnNow;
                    DateTime unavailSince;
                    lock (lineLock)
                    {
                        isConnNow = localConnected;
                        unavailSince = transportUnavailableSinceUtc;
                    }

                    if (!isConnNow)
                    {
                        if ((DateTime.UtcNow - startUtc).TotalSeconds > 150)
                        {
                            EmitLog("Startup gpclient timeout (>150d), restart untuk reconnect...");
                            NetworkManager.KillProcessTree(proc.Id);
                            break;
                        }
                        continue;
                    }

                    if (SkipSystemNetworkOps) continue;

                    VpnSessionState snap = GetStateSnapshot();

                    if (unavailSince != DateTime.MinValue
                        && (DateTime.UtcNow - unavailSince).TotalSeconds >= 45)
                    {
                        EmitLog("Transport VPN tidak pulih (>45d), memicu reconnect otomatis...");
                        NetworkManager.KillProcessTree(proc.Id);
                        break;
                    }

                    string ifIdx = NetworkManager.FindVpnInterfaceIndex(snap.InterfaceName);
                    if (string.IsNullOrEmpty(ifIdx))
                    {
                        downChecks++;
                        if (downChecks >= 2)
                        {
                            EmitLog("Adapter VPN terputus (>30d), memicu reconnect otomatis...");
                            NetworkManager.KillProcessTree(proc.Id);
                            break;
                        }
                    }
                    else
                    {
                        downChecks = 0;
                        List<string> wlCopy;
                        lock (_routeLock)
                        {
                            wlCopy = new List<string>(_currentWhitelist);
                        }
                        if (NetworkManager.NeedsRouteOrNrptFix(ifIdx, wlCopy, snap))
                        {
                            EmitLog("Watchdog mendeteksi perubahan rute/NRPT, menerapkan ulang...");
                            ApplyRoutesNow(false);
                        }
                    }
                }
            });
            watchdog.IsBackground = true;
            watchdog.Start();

            // Read BOTH stdout and stderr concurrently into the exact same handleLine parser!
            Thread errThread = new Thread(delegate()
            {
                try
                {
                    string errLine;
                    while ((errLine = proc.StandardError.ReadLine()) != null)
                    {
                        handleLine(errLine);
                    }
                }
                catch { }
            });
            errThread.IsBackground = true;
            errThread.Start();

            try
            {
                string outLine;
                while ((outLine = proc.StandardOutput.ReadLine()) != null)
                {
                    handleLine(outLine);
                }
            }
            catch { }
            finally
            {
                stopWatchdog.Set();
                try { proc.WaitForExit(5000); } catch { }
                errThread.Join(2000);
            }

            int exitCode = -1;
            try { exitCode = proc.ExitCode; } catch { }
            try { proc.Dispose(); } catch { }
            _activeProc = null;

            lock (lineLock)
            {
                wasConnected = localConnected;
                fatalAuth = localFatalAuth;
                samlAttempted = localSamlAttempted;
                tunnelConflict = localTunnelConflict;
                invalidCookie = localInvalidCookie;
            }
            return exitCode;
        }

        private void InterruptibleSleep(int totalMs)
        {
            int elapsed = 0;
            while (!_stopRequested && elapsed < totalMs)
            {
                int chunk = Math.Min(250, totalMs - elapsed);
                Thread.Sleep(chunk);
                elapsed += chunk;
            }
        }

        private static string QuoteArg(string arg)
        {
            if (string.IsNullOrEmpty(arg)) return "\"\"";
            if (arg.IndexOf(' ') < 0 && arg.IndexOf('"') < 0) return arg;
            return "\"" + arg.Replace("\"", "\\\"") + "\"";
        }
    }
}

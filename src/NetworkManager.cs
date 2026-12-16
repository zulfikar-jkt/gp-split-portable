using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace GPSplitVPN
{
    public static class NetworkManager
    {
        private const string NrptRegPath = @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig";
        private const ushort IMAGE_FILE_MACHINE_ARM64 = 0xAA64;
        private const ushort IMAGE_FILE_MACHINE_AMD64 = 0x8664;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool IsWow64Process2(IntPtr hProcess, out ushort pProcessMachine, out ushort pNativeMachine);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        public static string GetNativeOsArch()
        {
            try
            {
                ushort procMachine;
                ushort nativeMachine;
                if (IsWow64Process2(GetCurrentProcess(), out procMachine, out nativeMachine))
                {
                    if (nativeMachine == IMAGE_FILE_MACHINE_ARM64) return "arm64";
                    if (nativeMachine == IMAGE_FILE_MACHINE_AMD64) return "x64";
                }
            }
            catch
            {
            }

            string archEnv = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432");
            if (string.IsNullOrEmpty(archEnv))
            {
                archEnv = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "";
            }
            if (archEnv.IndexOf("ARM64", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "arm64";
            }
            return "x64";
        }

        public static bool IsAdministrator()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(id);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        public static string FindGpClientExe()
        {
            string ignored;
            return FindGpClientExe(out ignored);
        }

        public static string FindGpClientExe(out string sourceLabel)
        {
            return FindGpClientExe(AppDomain.CurrentDomain.BaseDirectory, GetNativeOsArch(), out sourceLabel);
        }

        internal static string FindGpClientExe(string baseDir, string nativeArch, out string sourceLabel)
        {
            string arch = string.Equals(nativeArch, "arm64", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x64";
            string appDir = string.IsNullOrEmpty(baseDir) ? AppDomain.CurrentDomain.BaseDirectory : baseDir;

            // 1. Prioritas utama: paket portable standar (bin\<arch>\cli\gpclient.exe)
            string portableCliPath = Path.Combine(Path.Combine(Path.Combine(Path.Combine(appDir, "bin"), arch), "cli"), "gpclient.exe");
            if (File.Exists(portableCliPath))
            {
                sourceLabel = "portable " + arch;
                return portableCliPath;
            }

            // 1b. Kompatibilitas layout datar lama (bin\<arch>\gpclient.exe)
            string portableArchPath = Path.Combine(Path.Combine(Path.Combine(appDir, "bin"), arch), "gpclient.exe");
            if (File.Exists(portableArchPath))
            {
                sourceLabel = "portable " + arch;
                return portableArchPath;
            }

            // 2. Fallback portable datar (bin\gpclient.exe atau sebelah EXE)
            string portableFlat1 = Path.Combine(Path.Combine(appDir, "bin"), "gpclient.exe");
            if (File.Exists(portableFlat1))
            {
                sourceLabel = "portable";
                return portableFlat1;
            }
            string portableFlat2 = Path.Combine(appDir, "gpclient.exe");
            if (File.Exists(portableFlat2))
            {
                sourceLabel = "portable";
                return portableFlat2;
            }

            // 3. Fallback instalasi GP Connect di sistem
            string[] systemCandidates = new[]
            {
                @"C:\Program Files\GP Connect\cli\gpclient.exe",
                @"C:\Program Files (x86)\GP Connect\cli\gpclient.exe"
            };

            for (int i = 0; i < systemCandidates.Length; i++)
            {
                if (File.Exists(systemCandidates[i]))
                {
                    sourceLabel = "sistem";
                    return systemCandidates[i];
                }
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] dirs = pathEnv.Split(';');
            for (int i = 0; i < dirs.Length; i++)
            {
                string d = dirs[i].Trim();
                if (d.Length == 0) continue;
                try
                {
                    string candidate = Path.Combine(d, "gpclient.exe");
                    if (File.Exists(candidate))
                    {
                        sourceLabel = "sistem";
                        return candidate;
                    }
                }
                catch { }
            }

            sourceLabel = null;
            return null;
        }

        public static string FindSiblingGpAuthExe(string gpClientPath)
        {
            if (string.IsNullOrEmpty(gpClientPath)) return null;
            try
            {
                string cliDir = Path.GetDirectoryName(gpClientPath);
                if (string.IsNullOrEmpty(cliDir)) return null;

                // Layout standar GP Connect: <root>\cli\gpclient.exe -> <root>\gpauth.exe
                DirectoryInfo parent = Directory.GetParent(cliDir);
                if (parent != null)
                {
                    string parentAuth = Path.Combine(parent.FullName, "gpauth.exe");
                    if (File.Exists(parentAuth))
                    {
                        return Path.GetFullPath(parentAuth);
                    }
                }

                // Fallback jika gpauth.exe berada di folder yang sama dengan gpclient.exe
                string sameDirAuth = Path.Combine(cliDir, "gpauth.exe");
                if (File.Exists(sameDirAuth))
                {
                    return Path.GetFullPath(sameDirAuth);
                }
            }
            catch
            {
            }
            return null;
        }

        public static void EnsureGpClientRuntimeEnvironment(Action<string> logger)
        {
            // gpclient.exe di Windows membutuhkan:
            // 1. C:\ProgramData\GP Connect\Private (untuk system-tunnel.lock)
            // 2. %LOCALAPPDATA%\GP Connect\gpclient (untuk cookie.bin)
            // 3. HKLM\SOFTWARE\GP Connect (parent untuk volatile key NetworkRecovery)
            try
            {
                string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (!string.IsNullOrEmpty(programData))
                {
                    string gpStateDir = Path.Combine(programData, "GP Connect");
                    string gpPrivateDir = Path.Combine(gpStateDir, "Private");
                    if (!Directory.Exists(gpPrivateDir))
                    {
                        Directory.CreateDirectory(gpPrivateDir);
                        if (logger != null)
                        {
                            logger("Menyiapkan direktori runtime: " + gpPrivateDir);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (logger != null)
                {
                    logger("Peringatan: gagal membuat folder ProgramData\\GP Connect\\Private (" + ex.Message + ")");
                }
            }

            try
            {
                string cookieDir = Path.GetDirectoryName(GetCookieFilePath());
                if (!string.IsNullOrEmpty(cookieDir) && !Directory.Exists(cookieDir))
                {
                    Directory.CreateDirectory(cookieDir);
                }
            }
            catch (Exception ex)
            {
                if (logger != null)
                {
                    logger("Peringatan: gagal membuat folder cookie cache (" + ex.Message + ")");
                }
            }

            try
            {
                using (RegistryKey key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\GP Connect"))
                {
                    if (key != null)
                    {
                        using (RegistryKey existing = key.OpenSubKey("NetworkRecovery"))
                        {
                            if (existing == null)
                            {
                                using (RegistryKey rec = key.CreateSubKey(
                                    "NetworkRecovery",
                                    RegistryKeyPermissionCheck.ReadWriteSubTree,
                                    RegistryOptions.Volatile))
                                {
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (logger != null)
                {
                    logger("Peringatan: gagal menyiapkan registry HKLM\\SOFTWARE\\GP Connect (" + ex.Message + ")");
                }
            }
        }

        public static string GetCookieFilePath()
        {
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localApp, "GP Connect", "gpclient", "cookie.bin");
        }

        public static bool HasCookieCache()
        {
            return File.Exists(GetCookieFilePath());
        }

        public static bool ClearCookieCache(Action<string> logger, string reason)
        {
            string path = GetCookieFilePath();
            if (!File.Exists(path))
            {
                return false;
            }
            try
            {
                File.Delete(path);
                if (logger != null)
                {
                    logger("Cookie cache dihapus (" + reason + "); koneksi berikut akan SAML login ulang.");
                }
                return true;
            }
            catch (Exception ex)
            {
                if (logger != null)
                {
                    logger("Gagal menghapus cookie cache: " + ex.Message);
                }
                return false;
            }
        }

        public static bool HasWildcardGpNrpt()
        {
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(NrptRegPath))
                {
                    if (root == null) return false;
                    string[] subNames = root.GetSubKeyNames();
                    for (int i = 0; i < subNames.Length; i++)
                    {
                        try
                        {
                            using (RegistryKey sub = root.OpenSubKey(subNames[i]))
                            {
                                if (sub == null) continue;
                                string comment = sub.GetValue("Comment") as string;
                                if (comment == null || !comment.StartsWith("GPConnect:", StringComparison.OrdinalIgnoreCase))
                                {
                                    continue;
                                }
                                object nameVal = sub.GetValue("Name");
                                string[] names = nameVal as string[];
                                if (names != null)
                                {
                                    for (int j = 0; j < names.Length; j++)
                                    {
                                        if (names[j] != null && names[j].Trim() == ".")
                                        {
                                            return true;
                                        }
                                    }
                                }
                                else if (nameVal is string && ((string)nameVal).Trim() == ".")
                                {
                                    return true;
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool HasAnyGpNrpt()
        {
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(NrptRegPath))
                {
                    if (root == null) return false;
                    string[] subNames = root.GetSubKeyNames();
                    for (int i = 0; i < subNames.Length; i++)
                    {
                        try
                        {
                            using (RegistryKey sub = root.OpenSubKey(subNames[i]))
                            {
                                if (sub == null) continue;
                                string comment = sub.GetValue("Comment") as string;
                                if (comment != null && (comment.StartsWith("GPConnect:", StringComparison.OrdinalIgnoreCase)
                                    || string.Equals(comment, "GPConnectSplitDNS", StringComparison.OrdinalIgnoreCase)))
                                {
                                    return true;
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return false;
        }

        public static void CleanupGpNrpt(Action<string> logger, bool onlyWildcard)
        {
            if (!IsAdministrator()) return;
            if (onlyWildcard && !HasWildcardGpNrpt()) return;
            if (!onlyWildcard && !HasAnyGpNrpt()) return;

            string filter = onlyWildcard
                ? "$_.Comment -like 'GPConnect:*' -and $_.Namespace -contains '.'"
                : "$_.Comment -like 'GPConnect:*' -or $_.Comment -eq 'GPConnectSplitDNS'";

            string psScript =
                "$ErrorActionPreference = 'SilentlyContinue'\r\n" +
                "Get-DnsClientNrptRule | Where-Object { " + filter + " } | " +
                "ForEach-Object { Remove-DnsClientNrptRule -Name $_.Name -Force }\r\n" +
                "Clear-DnsClientCache\r\n";

            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));
            string output;
            int rc = RunHiddenCommand("powershell.exe",
                "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                20000, out output);

            if (logger != null)
            {
                if (rc == 0)
                {
                    logger(onlyWildcard
                        ? "NRPT wildcard '.' GPConnect dibersihkan (DNS direct aman)."
                        : "Rule NRPT GPConnect dibersihkan.");
                }
                else
                {
                    logger("Peringatan cleanup NRPT: " + output.Trim());
                }
            }
        }

        public static string FindVpnInterfaceIndex(string interfaceNameHint)
        {
            // 1. Try .NET NetworkInterface matching exact interface name or GP Connect Tunnel description
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;

                    bool matchName = !string.IsNullOrEmpty(interfaceNameHint)
                        && string.Equals(nic.Name, interfaceNameHint, StringComparison.OrdinalIgnoreCase);
                    bool matchDesc = nic.Description != null
                        && nic.Description.IndexOf("GP Connect Tunnel", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (matchName || matchDesc)
                    {
                        IPInterfaceProperties props = nic.GetIPProperties();
                        if (props != null)
                        {
                            IPv4InterfaceProperties v4 = props.GetIPv4Properties();
                            if (v4 != null && v4.Index > 0)
                            {
                                return v4.Index.ToString();
                            }
                        }
                    }
                }
            }
            catch { }

            // 2. Fallback: netsh interface ipv4 show interfaces
            string outText;
            int rc = RunHiddenCommand("netsh", "interface ipv4 show interfaces", 10000, out outText);
            if (rc == 0 && !string.IsNullOrEmpty(outText))
            {
                string[] lines = outText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < lines.Length; i++)
                {
                    string lower = lines[i].ToLowerInvariant();
                    if (lower.IndexOf("connected", StringComparison.Ordinal) < 0) continue;

                    bool match = (!string.IsNullOrEmpty(interfaceNameHint)
                                  && lower.IndexOf(interfaceNameHint.ToLowerInvariant(), StringComparison.Ordinal) >= 0)
                                 || lower.IndexOf("gpcloudservice", StringComparison.Ordinal) >= 0
                                 || lower.IndexOf("telekomu", StringComparison.Ordinal) >= 0;
                    if (match)
                    {
                        string[] parts = lines[i].Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        int idx;
                        if (parts.Length > 0 && int.TryParse(parts[0], out idx))
                        {
                            return idx.ToString();
                        }
                    }
                }
            }
            return null;
        }

        private static HashSet<string> BuildKeepSet(List<string> whitelistCidrs, VpnSessionState state)
        {
            HashSet<string> keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (whitelistCidrs != null)
            {
                for (int i = 0; i < whitelistCidrs.Count; i++)
                {
                    keep.Add(whitelistCidrs[i]);
                }
            }

            if (state != null)
            {
                if (!string.IsNullOrEmpty(state.InnerGw))
                {
                    keep.Add(EnsureSlash32(state.InnerGw));
                }
                if (!string.IsNullOrEmpty(state.VpnDns))
                {
                    keep.Add(EnsureSlash32(state.VpnDns));
                }
                if (!string.IsNullOrEmpty(state.VpnIpv4))
                {
                    keep.Add(EnsureSlash32(state.VpnIpv4));
                }
            }

            keep.Add("224.0.0.0/4");
            keep.Add("255.255.255.255/32");
            return keep;
        }

        private static string EnsureSlash32(string ipOrCidr)
        {
            string s = ipOrCidr.Trim();
            if (s.IndexOf('/') >= 0) return s;
            return s + "/32";
        }

        private static bool IsSystemBroadcastRoute(string prefix, string metricStr)
        {
            if (prefix == "224.0.0.0/4" || prefix == "255.255.255.255/32") return true;
            if (metricStr == "256" && prefix.EndsWith(".255/32", StringComparison.Ordinal)) return true;
            return false;
        }

        public static List<string> GetInterfaceRoutes(string ifIndex, out List<string> nonSystemRoutes)
        {
            List<string> allRoutes = new List<string>();
            nonSystemRoutes = new List<string>();
            string outText;
            int rc = RunHiddenCommand("netsh", "interface ipv4 show route", 10000, out outText);
            if (rc != 0 || string.IsNullOrEmpty(outText))
            {
                return allRoutes;
            }

            string[] lines = outText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string[] parts = lines[i].Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                // Format: Publish Type Met Prefix Idx Gateway/Interface
                if (parts.Length >= 5 && parts[4] == ifIndex)
                {
                    string routeType = parts[1];
                    string metric = parts[2];
                    string prefix = parts[3];
                    if (prefix.IndexOf('/') < 0) continue;
                    allRoutes.Add(prefix);
                    if (!string.Equals(routeType, "System", StringComparison.OrdinalIgnoreCase)
                        && !IsSystemBroadcastRoute(prefix, metric))
                    {
                        nonSystemRoutes.Add(prefix);
                    }
                }
            }
            return allRoutes;
        }

        public static bool NeedsRouteOrNrptFix(string ifIndex, List<string> whitelistCidrs, VpnSessionState state)
        {
            if (HasWildcardGpNrpt())
            {
                return true;
            }

            List<string> nonSystem;
            GetInterfaceRoutes(ifIndex, out nonSystem);
            HashSet<string> keep = BuildKeepSet(whitelistCidrs, state);

            // Check if any unwanted route is present on the VPN adapter
            for (int i = 0; i < nonSystem.Count; i++)
            {
                if (!keep.Contains(nonSystem[i]))
                {
                    return true;
                }
            }

            // Check if any whitelisted CIDR is missing
            HashSet<string> present = new HashSet<string>(nonSystem, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < whitelistCidrs.Count; i++)
            {
                if (!present.Contains(whitelistCidrs[i]))
                {
                    return true;
                }
            }

            return false;
        }

        public static int ApplyWhitelistRoutes(
            string ifIndex,
            List<string> whitelistCidrs,
            VpnSessionState state,
            bool waitForNrpt,
            Action<string> logger)
        {
            if (string.IsNullOrEmpty(ifIndex))
            {
                return 0;
            }

            HashSet<string> keep = BuildKeepSet(whitelistCidrs, state);
            List<string> nonSystem;
            GetInterfaceRoutes(ifIndex, out nonSystem);

            int removed = 0;
            List<string> failedDeletes = new List<string>();
            for (int i = 0; i < nonSystem.Count; i++)
            {
                string p = nonSystem[i];
                if (!keep.Contains(p))
                {
                    string dummy;
                    int delRc = RunHiddenCommand("netsh",
                        string.Format("interface ipv4 delete route {0} interface={1} store=active", p, ifIndex),
                        10000, out dummy);
                    if (delRc != 0)
                    {
                        delRc = RunHiddenCommand("netsh",
                            string.Format("interface ipv4 delete route {0} interface={1}", p, ifIndex),
                            10000, out dummy);
                    }
                    if (delRc == 0)
                    {
                        removed++;
                    }
                    else
                    {
                        failedDeletes.Add(p);
                    }
                }
            }

            // Always ensure 0.0.0.0/0 is stripped
            string d0;
            RunHiddenCommand("netsh", "interface ipv4 delete route 0.0.0.0/0 interface=" + ifIndex + " store=active", 10000, out d0);
            RunHiddenCommand("netsh", "interface ipv4 delete route 0.0.0.0/0 interface=" + ifIndex, 10000, out d0);

            // PowerShell fallback if any non-whitelist route resisted netsh delete
            if (failedDeletes.Count > 0 && IsAdministrator())
            {
                StringBuilder psDel = new StringBuilder();
                psDel.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
                for (int i = 0; i < failedDeletes.Count; i++)
                {
                    psDel.AppendFormat("Remove-NetRoute -InterfaceIndex {0} -DestinationPrefix '{1}' -Confirm:$false\r\n",
                        ifIndex, failedDeletes[i]);
                }
                string encDel = Convert.ToBase64String(Encoding.Unicode.GetBytes(psDel.ToString()));
                string psOut;
                RunHiddenCommand("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encDel, 15000, out psOut);
                removed += failedDeletes.Count;
            }

            int added = 0;
            for (int i = 0; i < whitelistCidrs.Count; i++)
            {
                string cidr = whitelistCidrs[i];
                string dummy;
                int addRc = RunHiddenCommand("netsh",
                    string.Format("interface ipv4 add route {0} interface={1} metric=1 store=active", cidr, ifIndex),
                    10000, out dummy);
                if (addRc != 0)
                {
                    RunHiddenCommand("netsh",
                        string.Format("interface ipv4 add route {0} interface={1} metric=1", cidr, ifIndex),
                        10000, out dummy);
                }
                added++;
            }

            // Wait briefly for gpservice to register wildcard NRPT after Connected to VPN
            if (waitForNrpt && !HasWildcardGpNrpt())
            {
                for (int w = 0; w < 5; w++)
                {
                    Thread.Sleep(1000);
                    if (HasWildcardGpNrpt()) break;
                }
            }
            CleanupGpNrpt(logger, true);

            // Re-verify active routes on interface
            List<string> afterRoutes;
            GetInterfaceRoutes(ifIndex, out afterRoutes);
            if (logger != null)
            {
                logger(string.Format("Split route diterapkan (ifIndex={0}): {1} IP whitelist ditambah, {2} rute lain dihapus. Rute aktif VPN: [{3}]",
                    ifIndex, added, removed, string.Join(", ", afterRoutes)));
            }
            return added;
        }

        public static void KillProcessTree(int pid)
        {
            if (pid <= 0) return;
            try
            {
                string dummy;
                RunHiddenCommand("taskkill", string.Format("/PID {0} /T /F", pid), 10000, out dummy);
            }
            catch { }
        }

        public static bool KillOrphanGpClient(Action<string> logger)
        {
            bool killed = false;
            string[] names = new[] { "gpauth.exe", "gpclient.exe" };
            for (int i = 0; i < names.Length; i++)
            {
                string dummy;
                if (RunHiddenCommand("taskkill", "/IM " + names[i] + " /T /F", 10000, out dummy) == 0)
                {
                    killed = true;
                }
            }
            if (killed && logger != null)
            {
                logger("Menghentikan sisa proses gpclient/gpauth sebelumnya.");
                Thread.Sleep(1500);
            }
            return killed;
        }

        public static int RunHiddenCommand(string fileName, string arguments, int timeoutMs, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = fileName;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;

                using (Process p = Process.Start(psi))
                {
                    if (p == null) return -1;
                    StringBuilder sb = new StringBuilder();
                    Thread outThread = new Thread(delegate()
                    {
                        try { sb.Append(p.StandardOutput.ReadToEnd()); } catch { }
                    });
                    outThread.IsBackground = true;
                    outThread.Start();

                    string err = "";
                    try { err = p.StandardError.ReadToEnd(); } catch { }

                    bool exited = p.WaitForExit(timeoutMs);
                    if (!exited)
                    {
                        try { p.Kill(); } catch { }
                        output = "Timed out";
                        return -1;
                    }
                    outThread.Join(1000);
                    output = sb.ToString() + (string.IsNullOrEmpty(err) ? "" : ("\n" + err));
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return -1;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace GPSplitVPN
{
    public enum ConnectionStatus
    {
        Disconnected,
        Connecting,
        Connected,
        Reconnecting,
        AuthError
    }

    public class WhitelistEntry
    {
        public string Ip { get; set; }
        public string Note { get; set; }

        public WhitelistEntry()
        {
            Ip = "";
            Note = "";
        }

        public WhitelistEntry(string ip, string note)
        {
            Ip = ip ?? "";
            Note = note ?? "";
        }
    }

    public class AppConfig
    {
        public const string DefaultPortal = "";
        public const string DefaultGateway = "";

        public string PortalUrl { get; set; }
        public string Gateway { get; set; }
        public string Email { get; set; }
        public string Username { get; set; }
        public string PasswordDpapi { get; set; }
        public bool UseCookieCache { get; set; }
        public bool AutoReconnect { get; set; }
        public int MaxRetries { get; set; }
        public bool DisableHip { get; set; }
        public List<WhitelistEntry> WhitelistEntries { get; set; }
        // Legacy field kept only for transparent migration from v1 config files
        public string WhitelistText { get; set; }

        public static AppConfig CreateDefault()
        {
            AppConfig cfg = new AppConfig();
            cfg.PortalUrl = DefaultPortal;
            cfg.Gateway = DefaultGateway;
            cfg.Email = "";
            cfg.Username = "";
            cfg.PasswordDpapi = "";
            cfg.UseCookieCache = true;
            cfg.AutoReconnect = true;
            cfg.MaxRetries = 10;
            cfg.WhitelistEntries = new List<WhitelistEntry>();
            cfg.WhitelistEntries.Add(new WhitelistEntry("10.0.0.10", "Contoh SSH Internal"));
            cfg.WhitelistEntries.Add(new WhitelistEntry("203.0.113.10", "Contoh App Internal"));
            cfg.WhitelistText = null;
            return cfg;
        }
    }

    public class VpnSessionState
    {
        public ConnectionStatus Status { get; set; }
        public string StatusDetail { get; set; }
        public string InterfaceName { get; set; }
        public string InterfaceIndex { get; set; }
        public string VpnIpv4 { get; set; }
        public string GatewayName { get; set; }
        public string GatewayIp { get; set; }
        public string VpnDns { get; set; }
        public string InnerGw { get; set; }
        public string Transport { get; set; }
        public int LifetimeSecs { get; set; }
        public long UserExpiresUnix { get; set; }
        public DateTime ConnectedAtUtc { get; set; }
        public int AppliedRouteCount { get; set; }
        public int ReconnectAttempt { get; set; }

        public VpnSessionState()
        {
            Reset();
        }

        public void Reset()
        {
            Status = ConnectionStatus.Disconnected;
            StatusDetail = "Siap disambungkan";
            InterfaceName = "";
            InterfaceIndex = "";
            VpnIpv4 = "";
            GatewayName = "";
            GatewayIp = "";
            VpnDns = "";
            InnerGw = "";
            Transport = "";
            LifetimeSecs = 0;
            UserExpiresUnix = 0;
            ConnectedAtUtc = DateTime.MinValue;
            AppliedRouteCount = 0;
            ReconnectAttempt = 0;
        }

        public VpnSessionState Clone()
        {
            VpnSessionState copy = new VpnSessionState();
            copy.Status = Status;
            copy.StatusDetail = StatusDetail;
            copy.InterfaceName = InterfaceName;
            copy.InterfaceIndex = InterfaceIndex;
            copy.VpnIpv4 = VpnIpv4;
            copy.GatewayName = GatewayName;
            copy.GatewayIp = GatewayIp;
            copy.VpnDns = VpnDns;
            copy.InnerGw = InnerGw;
            copy.Transport = Transport;
            copy.LifetimeSecs = LifetimeSecs;
            copy.UserExpiresUnix = UserExpiresUnix;
            copy.ConnectedAtUtc = ConnectedAtUtc;
            copy.AppliedRouteCount = AppliedRouteCount;
            copy.ReconnectAttempt = ReconnectAttempt;
            return copy;
        }
    }

    public class WhitelistParseResult
    {
        public List<string> ValidCidrs { get; set; }
        public List<WhitelistEntry> CleanEntries { get; set; }
        public List<string> Errors { get; set; }

        public WhitelistParseResult()
        {
            ValidCidrs = new List<string>();
            CleanEntries = new List<WhitelistEntry>();
            Errors = new List<string>();
        }
    }

    public static class WhitelistParser
    {
        public static WhitelistParseResult ParseEntries(List<WhitelistEntry> entries)
        {
            WhitelistParseResult result = new WhitelistParseResult();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (entries == null)
            {
                return result;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                WhitelistEntry entry = entries[i];
                if (entry == null) continue;
                string ipRaw = (entry.Ip ?? "").Trim();
                string note = (entry.Note ?? "").Trim();

                if (ipRaw.Length == 0 && note.Length == 0)
                {
                    continue;
                }
                if (ipRaw.Length == 0)
                {
                    result.Errors.Add(string.Format("Baris {0}: kolom IP wajib diisi (catatan: \"{1}\").", i + 1, note));
                    continue;
                }

                string normalized;
                if (TryNormalizeIpv4Cidr(ipRaw, out normalized))
                {
                    if (seen.Add(normalized))
                    {
                        result.ValidCidrs.Add(normalized);
                        result.CleanEntries.Add(new WhitelistEntry(ipRaw, note));
                    }
                }
                else
                {
                    result.Errors.Add(string.Format("Baris {0}: format IP/CIDR tidak valid (\"{1}\").", i + 1, ipRaw));
                }
            }

            return result;
        }

        public static List<WhitelistEntry> MigrateLegacyText(string rawText)
        {
            List<WhitelistEntry> entries = new List<WhitelistEntry>();
            if (string.IsNullOrEmpty(rawText))
            {
                return entries;
            }

            string[] lines = rawText.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }
                string ipPart = line;
                string notePart = "";
                int hashIdx = line.IndexOf('#');
                if (hashIdx >= 0)
                {
                    ipPart = line.Substring(0, hashIdx).Trim();
                    notePart = line.Substring(hashIdx + 1).Trim();
                }
                if (ipPart.Length > 0)
                {
                    entries.Add(new WhitelistEntry(ipPart, notePart));
                }
            }
            return entries;
        }

        public static bool TryNormalizeIpv4Cidr(string input, out string normalized)
        {
            normalized = null;
            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }

            string ipPart = input.Trim();
            int prefixLen = 32;

            int slash = ipPart.IndexOf('/');
            if (slash >= 0)
            {
                string lenPart = ipPart.Substring(slash + 1).Trim();
                ipPart = ipPart.Substring(0, slash).Trim();
                if (!int.TryParse(lenPart, out prefixLen) || prefixLen < 1 || prefixLen > 32)
                {
                    return false;
                }
            }

            IPAddress addr;
            if (!IPAddress.TryParse(ipPart, out addr) || addr.AddressFamily != AddressFamily.InterNetwork)
            {
                return false;
            }

            if (ipPart.Split('.').Length != 4)
            {
                return false;
            }

            byte[] bytes = addr.GetAddressBytes();
            uint raw = ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
            uint mask = prefixLen == 32 ? 0xFFFFFFFFu : (0xFFFFFFFFu << (32 - prefixLen));
            uint net = raw & mask;

            byte[] netBytes = new byte[4];
            netBytes[0] = (byte)((net >> 24) & 0xFF);
            netBytes[1] = (byte)((net >> 16) & 0xFF);
            netBytes[2] = (byte)((net >> 8) & 0xFF);
            netBytes[3] = (byte)(net & 0xFF);

            IPAddress netAddr = new IPAddress(netBytes);
            normalized = netAddr.ToString() + "/" + prefixLen.ToString();
            return true;
        }
    }

    public static class ConfigStore
    {
        public static string GetConfigPath()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(exeDir, "gp-split-vpn.json");
        }

        public static string EncryptPassword(string plain)
        {
            if (string.IsNullOrEmpty(plain))
            {
                return "";
            }
            byte[] data = Encoding.UTF8.GetBytes(plain);
            byte[] encrypted = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(encrypted);
        }

        public static string DecryptPassword(string b64)
        {
            if (string.IsNullOrWhiteSpace(b64))
            {
                return "";
            }
            try
            {
                byte[] encrypted = Convert.FromBase64String(b64.Trim());
                byte[] data = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch
            {
                return "";
            }
        }

        public static AppConfig Load(string path)
        {
            AppConfig def = AppConfig.CreateDefault();
            if (!File.Exists(path))
            {
                return def;
            }
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                AppConfig loaded = ser.Deserialize<AppConfig>(json);
                if (loaded == null)
                {
                    return def;
                }
                if (string.IsNullOrWhiteSpace(loaded.PortalUrl))
                {
                    loaded.PortalUrl = AppConfig.DefaultPortal;
                }
                if (loaded.Gateway == null)
                {
                    loaded.Gateway = AppConfig.DefaultGateway;
                }
                if (loaded.Email == null) loaded.Email = "";
                if (loaded.Username == null) loaded.Username = "";
                if (loaded.PasswordDpapi == null) loaded.PasswordDpapi = "";
                if (json.IndexOf("\"MaxRetries\"", StringComparison.OrdinalIgnoreCase) < 0 || loaded.MaxRetries < 0)
                {
                    loaded.MaxRetries = 10;
                }

                if (loaded.WhitelistEntries == null)
                {
                    if (!string.IsNullOrEmpty(loaded.WhitelistText))
                    {
                        loaded.WhitelistEntries = WhitelistParser.MigrateLegacyText(loaded.WhitelistText);
                    }
                    else
                    {
                        loaded.WhitelistEntries = def.WhitelistEntries;
                    }
                }
                loaded.WhitelistText = null;
                return loaded;
            }
            catch
            {
                return def;
            }
        }

        public static void Save(string path, AppConfig cfg)
        {
            cfg.WhitelistText = null;
            JavaScriptSerializer ser = new JavaScriptSerializer();
            string json = FormatJson(ser.Serialize(cfg));
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }

        private static string FormatJson(string json)
        {
            StringBuilder sb = new StringBuilder();
            bool inString = false;
            bool escaped = false;
            int indent = 0;

            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (inString)
                {
                    sb.Append(ch);
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (ch == '\\')
                    {
                        escaped = true;
                    }
                    else if (ch == '"')
                    {
                        inString = false;
                    }
                }
                else
                {
                    switch (ch)
                    {
                        case '"':
                            inString = true;
                            sb.Append(ch);
                            break;
                        case '{':
                        case '[':
                            sb.Append(ch);
                            sb.AppendLine();
                            indent++;
                            sb.Append(new string(' ', indent * 2));
                            break;
                        case '}':
                        case ']':
                            sb.AppendLine();
                            indent = Math.Max(0, indent - 1);
                            sb.Append(new string(' ', indent * 2));
                            sb.Append(ch);
                            break;
                        case ',':
                            sb.Append(ch);
                            sb.AppendLine();
                            sb.Append(new string(' ', indent * 2));
                            break;
                        case ':':
                            sb.Append(": ");
                            break;
                        default:
                            if (!char.IsWhiteSpace(ch))
                            {
                                sb.Append(ch);
                            }
                            break;
                    }
                }
            }
            return sb.ToString();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace GPSplitVPN
{
    public class AuthCredentialException : Exception
    {
        public AuthCredentialException(string message) : base(message) { }
    }

    public class AuthFlowException : Exception
    {
        public AuthFlowException(string message) : base(message) { }
    }

    public class HtmlFormInfo
    {
        public string Action { get; set; }
        public string Method { get; set; }
        public List<KeyValuePair<string, string>> Inputs { get; set; }

        public HtmlFormInfo()
        {
            Action = "";
            Method = "GET";
            Inputs = new List<KeyValuePair<string, string>>();
        }
    }

    public static class SamlAuth
    {
        private const string BrowserUa =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
            "AppleWebKit/537.36 (KHTML, like Gecko) " +
            "Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0";

        private const string NonSpaUa = "python-requests/2.32.5";

        private static readonly Regex CallbackRegex = new Regex(
            @"(globalprotectcallback:[^\s""'<>\\]+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex MetaRefreshRegex = new Regex(
            @"<meta\b[^>]*http-equiv\s*=\s*[""']?refresh[""']?[^>]*>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex FormBlockRegex = new Regex(
            @"<form\b([^>]*)>(.*?)</form>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

        private static readonly Regex InputTagRegex = new Regex(
            @"<input\b([^>]*)>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex AttrRegex = new Regex(
            @"([a-zA-Z0-9_:\-]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))",
            RegexOptions.Compiled);

        private static readonly Regex TitleRegex = new Regex(
            @"<title>(.*?)</title>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

        private static readonly Regex AadErrRegex = new Regex(
            @"AADSTS\d+",
            RegexOptions.Compiled);

        private static readonly Regex KmsiConfigRegex = new Regex(
            @"\$Config\s*=\s*(\{.*?\});\s*\r?\n",
            RegexOptions.Compiled | RegexOptions.Singleline);

        private static readonly Regex IsamJsErrRegex = new Regex(
            @"if\s*\(\s*""([^""]*)""\s*==\s*""""\s*\)",
            RegexOptions.Compiled);

        private static readonly Regex IsamErrorBoxRegex = new Regex(
            @"id=[""']error-box[""'][^>]*>(.*?)</div>",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

        public static string ExtractCallback(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }
            Match m = CallbackRegex.Match(text);
            if (!m.Success)
            {
                return null;
            }
            return WebUtility.HtmlDecode(m.Groups[1].Value);
        }

        public static string ExtractIsamError(string html)
        {
            if (string.IsNullOrEmpty(html))
            {
                return "";
            }
            Match m = IsamJsErrRegex.Match(html);
            if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value))
            {
                return WebUtility.HtmlDecode(m.Groups[1].Value.Trim());
            }
            Match m2 = IsamErrorBoxRegex.Match(html);
            if (m2.Success)
            {
                string cleaned = Regex.Replace(m2.Groups[1].Value, "<[^>]+>", " ");
                cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim();
                if (!string.IsNullOrEmpty(cleaned))
                {
                    return WebUtility.HtmlDecode(cleaned);
                }
            }
            return "";
        }

        public static Dictionary<string, string> ParseAttributes(string tagAttrs)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(tagAttrs))
            {
                return map;
            }
            MatchCollection matches = AttrRegex.Matches(tagAttrs);
            for (int i = 0; i < matches.Count; i++)
            {
                Match m = matches[i];
                string key = m.Groups[1].Value.Trim().ToLowerInvariant();
                string val = m.Groups[2].Success ? m.Groups[2].Value
                           : (m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value);
                map[key] = WebUtility.HtmlDecode(val);
            }
            return map;
        }

        public static string ExtractMetaRefresh(string html)
        {
            if (string.IsNullOrEmpty(html))
            {
                return null;
            }
            Match m = MetaRefreshRegex.Match(html);
            if (!m.Success)
            {
                return null;
            }
            Dictionary<string, string> attrs = ParseAttributes(m.Value);
            string content;
            if (!attrs.TryGetValue("content", out content) || string.IsNullOrEmpty(content))
            {
                return null;
            }
            Match urlMatch = Regex.Match(content, @"url\s*=\s*(.+)$", RegexOptions.IgnoreCase);
            if (!urlMatch.Success)
            {
                return null;
            }
            return urlMatch.Groups[1].Value.Trim().Trim('"', '\'');
        }

        public static List<HtmlFormInfo> ParseForms(string html)
        {
            List<HtmlFormInfo> forms = new List<HtmlFormInfo>();
            if (string.IsNullOrEmpty(html))
            {
                return forms;
            }
            MatchCollection fMatches = FormBlockRegex.Matches(html);
            for (int i = 0; i < fMatches.Count; i++)
            {
                Match fm = fMatches[i];
                Dictionary<string, string> fAttrs = ParseAttributes(fm.Groups[1].Value);
                HtmlFormInfo form = new HtmlFormInfo();
                string action;
                if (fAttrs.TryGetValue("action", out action))
                {
                    form.Action = action;
                }
                string method;
                if (fAttrs.TryGetValue("method", out method) && !string.IsNullOrWhiteSpace(method))
                {
                    form.Method = method.Trim().ToUpperInvariant();
                }

                string body = fm.Groups[2].Value;
                MatchCollection iMatches = InputTagRegex.Matches(body);
                for (int j = 0; j < iMatches.Count; j++)
                {
                    Dictionary<string, string> iAttrs = ParseAttributes(iMatches[j].Groups[1].Value);
                    string name;
                    if (iAttrs.TryGetValue("name", out name) && !string.IsNullOrEmpty(name))
                    {
                        string val;
                        if (!iAttrs.TryGetValue("value", out val))
                        {
                            val = "";
                        }
                        form.Inputs.Add(new KeyValuePair<string, string>(name, val));
                    }
                }
                forms.Add(form);
            }
            return forms;
        }

        private static string GetUserAgent(string url)
        {
            if (url != null && url.IndexOf("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return NonSpaUa;
            }
            return BrowserUa;
        }

        private static string ResolveUrl(string baseUrl, string relative)
        {
            if (string.IsNullOrEmpty(relative))
            {
                return baseUrl;
            }
            if (relative.StartsWith("globalprotectcallback:", StringComparison.OrdinalIgnoreCase))
            {
                return relative;
            }
            Uri baseUri = new Uri(baseUrl);
            Uri resolved = new Uri(baseUri, relative);
            return resolved.AbsoluteUri;
        }

        private static HttpResponseMessage SendRequest(
            HttpClient client,
            HttpMethod method,
            string url,
            string referer,
            List<KeyValuePair<string, string>> formFields)
        {
            string targetUrl = url;
            if (method == HttpMethod.Get && formFields != null && formFields.Count > 0)
            {
                StringBuilder qs = new StringBuilder();
                for (int i = 0; i < formFields.Count; i++)
                {
                    if (i > 0) qs.Append('&');
                    qs.Append(Uri.EscapeDataString(formFields[i].Key));
                    qs.Append('=');
                    qs.Append(Uri.EscapeDataString(formFields[i].Value ?? ""));
                }
                targetUrl += (targetUrl.IndexOf('?') >= 0 ? "&" : "?") + qs.ToString();
            }

            HttpRequestMessage req = new HttpRequestMessage(method, targetUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", GetUserAgent(targetUrl));
            if (!string.IsNullOrEmpty(referer))
            {
                req.Headers.TryAddWithoutValidation("Referer", referer);
            }
            if (method == HttpMethod.Post && formFields != null)
            {
                req.Content = new FormUrlEncodedContent(formFields);
            }

            return client.SendAsync(req).GetAwaiter().GetResult();
        }

        public static string PerformHeadlessSaml(
            string authUrl,
            string email,
            string username,
            string password,
            Action<string> logger)
        {
            ServicePointManager.SecurityProtocol =
                SecurityProtocolType.Tls12 | (SecurityProtocolType)3072;

            HttpClientHandler handler = new HttpClientHandler();
            handler.AllowAutoRedirect = false;
            handler.UseCookies = true;
            handler.CookieContainer = new CookieContainer();
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

            using (HttpClient client = new HttpClient(handler))
            {
                client.Timeout = TimeSpan.FromSeconds(25);

                string currentUrl = authUrl;
                HttpResponseMessage resp = SendRequest(client, HttpMethod.Get, currentUrl, null, null);
                bool submittedCredentials = false;

                for (int step = 0; step < 25; step++)
                {
                    int code = (int)resp.StatusCode;
                    if ((code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                        && resp.Headers.Location != null)
                    {
                        string rawLoc = resp.Headers.Location.OriginalString;
                        resp.Dispose();
                        string loc = ResolveUrl(currentUrl, rawLoc);
                        if (loc.StartsWith("globalprotectcallback:", StringComparison.OrdinalIgnoreCase))
                        {
                            if (logger != null) logger(string.Format("SAML selesai di step {0} (redirect callback).", step + 1));
                            return loc;
                        }
                        if (!string.IsNullOrEmpty(email)
                            && loc.IndexOf("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase) >= 0
                            && loc.IndexOf("SAMLRequest=", StringComparison.OrdinalIgnoreCase) >= 0
                            && loc.IndexOf("login_hint=", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            loc = loc + "&login_hint=" + Uri.EscapeDataString(email);
                        }
                        currentUrl = loc;
                        resp = SendRequest(client, HttpMethod.Get, currentUrl, null, null);
                        continue;
                    }

                    string html = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    int statusCode = (int)resp.StatusCode;
                    resp.Dispose();

                    string cb = ExtractCallback(html);
                    if (!string.IsNullOrEmpty(cb))
                    {
                        if (logger != null) logger(string.Format("SAML selesai di step {0} (body callback).", step + 1));
                        return cb;
                    }

                    string metaRefresh = ExtractMetaRefresh(html);
                    if (!string.IsNullOrEmpty(metaRefresh))
                    {
                        string target = ResolveUrl(currentUrl, metaRefresh);
                        if (target.StartsWith("globalprotectcallback:", StringComparison.OrdinalIgnoreCase))
                        {
                            if (logger != null) logger(string.Format("SAML selesai di step {0} (meta refresh callback).", step + 1));
                            return target;
                        }
                    }

                    List<HtmlFormInfo> forms = ParseForms(html);

                    HtmlFormInfo passportForm = null;
                    for (int i = 0; i < forms.Count; i++)
                    {
                        bool hasUser = false;
                        bool hasPass = false;
                        for (int j = 0; j < forms[i].Inputs.Count; j++)
                        {
                            string n = forms[i].Inputs[j].Key;
                            if (string.Equals(n, "username", StringComparison.OrdinalIgnoreCase)) hasUser = true;
                            if (string.Equals(n, "password", StringComparison.OrdinalIgnoreCase)) hasPass = true;
                        }
                        if (forms[i].Action.IndexOf("/pkmslogin.form", StringComparison.OrdinalIgnoreCase) >= 0
                            || (hasUser && hasPass))
                        {
                            passportForm = forms[i];
                            break;
                        }
                    }

                    if (passportForm != null)
                    {
                        if (submittedCredentials)
                        {
                            string serverErr = ExtractIsamError(html);
                            string detail = string.IsNullOrEmpty(serverErr) ? "" : (" Pesan server: " + serverErr);
                            throw new AuthCredentialException(
                                string.Format("Login ditolak (HTTP {0}).{1} Dihentikan otomatis agar akun tidak ter-lock.", statusCode, detail));
                        }
                        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                        {
                            throw new AuthCredentialException(
                                "Cookie expired/belum ada dan Username/Password belum diisi di tab Login & Portal.");
                        }

                        Dictionary<string, string> fieldMap = new Dictionary<string, string>(StringComparer.Ordinal);
                        for (int j = 0; j < passportForm.Inputs.Count; j++)
                        {
                            fieldMap[passportForm.Inputs[j].Key] = passportForm.Inputs[j].Value;
                        }
                        fieldMap["username"] = username;
                        fieldMap["password"] = password;

                        List<KeyValuePair<string, string>> postFields = new List<KeyValuePair<string, string>>();
                        foreach (KeyValuePair<string, string> kv in fieldMap)
                        {
                            postFields.Add(kv);
                        }

                        submittedCredentials = true;
                        string actionUrl = ResolveUrl(currentUrl, string.IsNullOrEmpty(passportForm.Action) ? "/pkmslogin.form" : passportForm.Action);
                        if (logger != null) logger("Mengirim kredensial ke " + actionUrl + "...");
                        string prevUrl = currentUrl;
                        currentUrl = actionUrl;
                        resp = SendRequest(client, HttpMethod.Post, currentUrl, prevUrl, postFields);
                        continue;
                    }

                    HtmlFormInfo relayForm = null;
                    string[] relayKeys = new[] { "SAMLResponse", "SAMLRequest", "Token", "wctx", "wresult", "code" };
                    for (int i = 0; i < forms.Count && relayForm == null; i++)
                    {
                        for (int j = 0; j < forms[i].Inputs.Count; j++)
                        {
                            string n = forms[i].Inputs[j].Key;
                            for (int k = 0; k < relayKeys.Length; k++)
                            {
                                if (string.Equals(n, relayKeys[k], StringComparison.Ordinal))
                                {
                                    relayForm = forms[i];
                                    break;
                                }
                            }
                            if (relayForm != null) break;
                        }
                    }
                    if (relayForm == null && forms.Count == 1 && html.IndexOf(".submit(", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        relayForm = forms[0];
                    }

                    if (relayForm != null)
                    {
                        string actionUrl = ResolveUrl(currentUrl, relayForm.Action);
                        string prevUrl = currentUrl;
                        currentUrl = actionUrl;
                        HttpMethod method = string.Equals(relayForm.Method, "POST", StringComparison.OrdinalIgnoreCase)
                            ? HttpMethod.Post : HttpMethod.Get;
                        resp = SendRequest(client, method, currentUrl, prevUrl, relayForm.Inputs);
                        continue;
                    }

                    if (html.IndexOf("KmsiInterrupt", StringComparison.Ordinal) >= 0)
                    {
                        Match mCfg = KmsiConfigRegex.Match(html);
                        if (mCfg.Success)
                        {
                            JavaScriptSerializer ser = new JavaScriptSerializer();
                            Dictionary<string, object> cfg = ser.Deserialize<Dictionary<string, object>>(mCfg.Groups[1].Value);
                            string urlPost = cfg.ContainsKey("urlPost") ? Convert.ToString(cfg["urlPost"]) : "/kmsi";
                            string sFtName = cfg.ContainsKey("sFTName") ? Convert.ToString(cfg["sFTName"]) : "flowToken";
                            string kmsiUrl = ResolveUrl(currentUrl, urlPost);
                            List<KeyValuePair<string, string>> kmsiFields = new List<KeyValuePair<string, string>>();
                            kmsiFields.Add(new KeyValuePair<string, string>("LoginOptions", "3"));
                            kmsiFields.Add(new KeyValuePair<string, string>("type", "28"));
                            kmsiFields.Add(new KeyValuePair<string, string>("ctx", cfg.ContainsKey("sCtx") ? Convert.ToString(cfg["sCtx"]) : ""));
                            kmsiFields.Add(new KeyValuePair<string, string>(sFtName, cfg.ContainsKey("sFT") ? Convert.ToString(cfg["sFT"]) : ""));
                            kmsiFields.Add(new KeyValuePair<string, string>("canary", cfg.ContainsKey("canary") ? Convert.ToString(cfg["canary"]) : ""));
                            string hpg = cfg.ContainsKey("sessionId") ? Convert.ToString(cfg["sessionId"])
                                       : (cfg.ContainsKey("hpgrequestid") ? Convert.ToString(cfg["hpgrequestid"]) : "");
                            kmsiFields.Add(new KeyValuePair<string, string>("hpgrequestid", hpg));
                            kmsiFields.Add(new KeyValuePair<string, string>("i19", ""));

                            if (logger != null) logger("Menjawab prompt KMSI Entra ID...");
                            string prevUrl = currentUrl;
                            currentUrl = kmsiUrl;
                            HttpRequestMessage kmsiReq = new HttpRequestMessage(HttpMethod.Post, currentUrl);
                            kmsiReq.Headers.TryAddWithoutValidation("User-Agent", BrowserUa);
                            kmsiReq.Headers.TryAddWithoutValidation("Referer", prevUrl);
                            kmsiReq.Content = new FormUrlEncodedContent(kmsiFields);
                            resp = client.SendAsync(kmsiReq).GetAwaiter().GetResult();
                            continue;
                        }
                    }

                    if (!string.IsNullOrEmpty(metaRefresh))
                    {
                        string target = ResolveUrl(currentUrl, metaRefresh);
                        string prevUrl = currentUrl;
                        currentUrl = target;
                        resp = SendRequest(client, HttpMethod.Get, currentUrl, prevUrl, null);
                        continue;
                    }

                    Match titleM = TitleRegex.Match(html);
                    string title = titleM.Success ? titleM.Groups[1].Value.Trim() : "(no title)";
                    Match aadM = AadErrRegex.Match(html);
                    string aadInfo = aadM.Success ? (" (" + aadM.Value + ")") : "";
                    throw new AuthFlowException(
                        string.Format("Halaman SAML tidak dikenali di step {0}: url={1} status={2} title='{3}'{4}",
                            step + 1, currentUrl, statusCode, title, aadInfo));
                }

                resp.Dispose();
                throw new AuthFlowException("Terlalu banyak redirect SAML (>25 step) tanpa callback.");
            }
        }
    }
}

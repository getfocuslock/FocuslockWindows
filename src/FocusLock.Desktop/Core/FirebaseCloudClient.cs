using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace FocusLock.Desktop.Core
{
    public static class FirebaseCloudClient
    {
        private const string ProjectId = "focuslock-45e6a";
        private static readonly HttpMethod PatchMethod = new HttpMethod("PATCH");
        private const string ApiKey = "AIzaSyBSJv6bdmS0sgdcicEbtjr-Vi9uXJcgw1c";
        private const string GoogleWebClientId = "835575009638-gk24jl9jc1g9gsc154c8n522mj1digd5.apps.googleusercontent.com";
        private static readonly string FirestoreBase = $"https://firestore.googleapis.com/v1/projects/{ProjectId}/databases/(default)/documents";

        private static readonly HttpClient Http;
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };

        public static AdminAccessRole CurrentRole { get; private set; } = AdminAccessRole.None;
        public static event Action<AdminAccessRole> RoleChanged;

        static FirebaseCloudClient()
        {
            // Required on Windows 7 SP1 so HTTPS calls to Firebase / Google / GitHub use TLS 1.2!
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            Http = new HttpClient { Timeout = TimeSpan.FromSeconds(18) };
        }

        public static bool IsSignedIn => !string.IsNullOrWhiteSpace(LocalStore.Current.CloudUid) &&
                                         !string.IsNullOrWhiteSpace(LocalStore.Current.FirebaseIdToken);

        /// <summary>
        /// Refreshes Firebase ID token via stored refresh token so sessions survive restarts seamlessly.
        /// </summary>
        public static async Task<bool> RefreshTokenIfNeededAsync()
        {
            string rt = LocalStore.Current.FirebaseRefreshToken;
            if (string.IsNullOrWhiteSpace(rt)) return IsSignedIn;

            try
            {
                var body = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("grant_type", "refresh_token"),
                    new KeyValuePair<string, string>("refresh_token", rt)
                });
                var resp = await Http.PostAsync($"https://securetoken.googleapis.com/v1/token?key={ApiKey}", body);
                if (!resp.IsSuccessStatusCode) return false;
                var map = Json.Deserialize<Dictionary<string, object>>(await resp.Content.ReadAsStringAsync());
                if (map != null && map.ContainsKey("id_token"))
                {
                    LocalStore.Current.FirebaseIdToken = Convert.ToString(map["id_token"]);
                    if (map.ContainsKey("refresh_token")) LocalStore.Current.FirebaseRefreshToken = Convert.ToString(map["refresh_token"]);
                    if (map.ContainsKey("user_id")) LocalStore.Current.CloudUid = Convert.ToString(map["user_id"]);
                    LocalStore.Save();
                    return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Native Google Sign-In via system browser + loopback redirect (127.0.0.1) -> Firebase signInWithIdp.
        /// </summary>
        public static async Task<(bool Ok, string Message)> SignInWithGoogleBrowserAsync()
        {
            int port = 47221;
            string redirectUri = $"http://127.0.0.1:{port}/callback/";
            string nonce = Guid.NewGuid().ToString("N");

            using (var listener = new HttpListener())
            {
                try
                {
                    listener.Prefixes.Add(redirectUri);
                    listener.Start();
                }
                catch (Exception ex)
                {
                    return (false, "Unable to open loopback port: " + ex.Message);
                }

                string authUrl = "https://accounts.google.com/o/oauth2/v2/auth"
                    + "?client_id=" + Uri.EscapeDataString(GoogleWebClientId)
                    + "&redirect_uri=" + Uri.EscapeDataString(redirectUri)
                    + "&response_type=id_token"
                    + "&scope=" + Uri.EscapeDataString("openid email profile")
                    + "&nonce=" + Uri.EscapeDataString(nonce)
                    + "&prompt=select_account";

                try
                {
                    Process.Start(new ProcessStartInfo { FileName = authUrl, UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    return (false, "Could not launch browser: " + ex.Message);
                }

                // Step 1: Browser returns fragment `#id_token=...` which tiny JS bounces to `?id_token=...`
                string idToken = null;
                var deadline = DateTime.UtcNow.AddMinutes(2);
                while (DateTime.UtcNow < deadline && string.IsNullOrEmpty(idToken))
                {
                    var ctxTask = listener.GetContextAsync();
                    var done = await Task.WhenAny(ctxTask, Task.Delay(5000));
                    if (done != ctxTask) continue;
                    var ctx = ctxTask.Result;
                    string tok = ctx.Request.QueryString["id_token"];
                    if (!string.IsNullOrEmpty(tok))
                    {
                        idToken = tok;
                        WriteHtml(ctx.Response, "<html><body style='background:#0A0B0A;color:#86E25B;font-family:Segoe UI;text-align:center;padding:48px'><h2>Signed in to FocusLock!</h2><p style='color:#ccc'>You can close this tab and return to FocusLock.</p></body></html>");
                    }
                    else
                    {
                        WriteHtml(ctx.Response, "<html><body style='background:#0A0B0A;color:#fff;font-family:Segoe UI;text-align:center;padding:48px'><p>Completing sign-in...</p><script>const h=new URLSearchParams(location.hash.substring(1));const t=h.get('id_token');if(t){location.replace('/callback/?id_token='+encodeURIComponent(t));}else{document.body.innerHTML='<h3>Sign-in cancelled or failed.</h3>';}</script></body></html>");
                    }
                }

                if (string.IsNullOrEmpty(idToken)) return (false, "Google sign-in timed out or was cancelled.");
                return await ExchangeGoogleIdTokenWithFirebaseAsync(idToken);
            }
        }

        private static async Task<(bool Ok, string Message)> ExchangeGoogleIdTokenWithFirebaseAsync(string googleIdToken)
        {
            try
            {
                var payload = new Dictionary<string, object>
                {
                    { "postBody", $"id_token={googleIdToken}&providerId=google.com" },
                    { "requestUri", "http://localhost" },
                    { "returnIdpCredential", true },
                    { "returnSecureToken", true }
                };
                var content = new StringContent(Json.Serialize(payload), Encoding.UTF8, "application/json");
                var resp = await Http.PostAsync($"https://identitytoolkit.googleapis.com/v1/accounts:signInWithIdp?key={ApiKey}", content);
                string body = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode) return (false, "Firebase auth failed: " + body);

                var map = Json.Deserialize<Dictionary<string, object>>(body);
                LocalStore.Current.CloudUid = Convert.ToString(map["localId"]);
                LocalStore.Current.CloudEmail = Convert.ToString(map["email"]);
                LocalStore.Current.CloudDisplayName = map.ContainsKey("displayName") ? Convert.ToString(map["displayName"]) : LocalStore.Current.CloudEmail;
                LocalStore.Current.FirebaseIdToken = Convert.ToString(map["idToken"]);
                LocalStore.Current.FirebaseRefreshToken = map.ContainsKey("refreshToken") ? Convert.ToString(map["refreshToken"]) : "";
                LocalStore.Save();

                await SyncEntitlementAndRoleAsync();
                return (true, $"Signed in as {LocalStore.Current.CloudEmail}");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public static void SignOut()
        {
            LocalStore.Current.CloudUid = "";
            LocalStore.Current.CloudEmail = "";
            LocalStore.Current.CloudDisplayName = "";
            LocalStore.Current.FirebaseIdToken = "";
            LocalStore.Current.FirebaseRefreshToken = "";
            LocalStore.Current.IsProUnlocked = false;
            LocalStore.Current.ProPlanType = "FREE";
            LocalStore.Current.ProCouponCode = "";
            LocalStore.Save();
            SetRole(AdminAccessRole.None);
        }

        private static void SetRole(AdminAccessRole role)
        {
            if (CurrentRole != role)
            {
                CurrentRole = role;
                RoleChanged?.Invoke(role);
            }
        }

        private static async Task<HttpResponseMessage> AuthedSendAsync(HttpMethod method, string url, object jsonBody = null)
        {
            var req = new HttpRequestMessage(method, url);
            if (!string.IsNullOrWhiteSpace(LocalStore.Current.FirebaseIdToken))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", LocalStore.Current.FirebaseIdToken);
            if (jsonBody != null)
                req.Content = new StringContent(Json.Serialize(jsonBody), Encoding.UTF8, "application/json");

            var resp = await Http.SendAsync(req);
            if (resp.StatusCode == HttpStatusCode.Unauthorized && await RefreshTokenIfNeededAsync())
            {
                var retry = new HttpRequestMessage(method, url);
                retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", LocalStore.Current.FirebaseIdToken);
                if (jsonBody != null)
                    retry.Content = new StringContent(Json.Serialize(jsonBody), Encoding.UTF8, "application/json");
                resp = await Http.SendAsync(retry);
            }
            return resp;
        }

        /// <summary>
        /// Server-authoritative Pro Entitlement + Owner / Sub-Admin Role check against Firestore!
        /// Zero local flags — strictly mirrors Android CouponRepository.verifyAdminAccessDetailed().
        /// </summary>
        public static async Task<AdminAccessRole> SyncEntitlementAndRoleAsync()
        {
            if (!IsSignedIn)
            {
                SetRole(AdminAccessRole.None);
                return AdminAccessRole.None;
            }
            await RefreshTokenIfNeededAsync();

            // 1. Sync Pro entitlement (`pro_entitlements/{uid}`)
            try
            {
                var entResp = await AuthedSendAsync(HttpMethod.Get, $"{FirestoreBase}/pro_entitlements/{LocalStore.Current.CloudUid}");
                if (entResp.IsSuccessStatusCode)
                {
                    var doc = Json.Deserialize<Dictionary<string, object>>(await entResp.Content.ReadAsStringAsync());
                    var fields = GetFields(doc);
                    bool isPro = GetBool(fields, "isPro");
                    bool revoked = GetBool(fields, "revoked");
                    int durDays = (int)GetLong(fields, "durationDays");
                    long actMs = GetLong(fields, "activatedAtMs");
                    string plan = GetStr(fields, "planType", "LIFETIME");
                    string code = GetStr(fields, "couponCode", "");

                    bool expired = durDays > 0 && actMs > 0 && ScheduleMath.NowUnixMs() > actMs + durDays * 86_400_000L;
                    bool active = isPro && !revoked && !expired;
                    LocalStore.Current.IsProUnlocked = active;
                    LocalStore.Current.ProPlanType = active ? plan : "FREE";
                    LocalStore.Current.ProCouponCode = active ? code : "";
                    LocalStore.Current.ProUnlockedAtMs = active ? actMs : 0;
                    LocalStore.Current.ProDurationDays = active ? durDays : 0;
                    LocalStore.Save();
                }
            }
            catch { }

            // 2. Server-verified Owner probe (`admins?pageSize=1` — only `isOwner()` can list `admins`)
            try
            {
                var ownerResp = await AuthedSendAsync(HttpMethod.Get, $"{FirestoreBase}/admins?pageSize=1");
                if (ownerResp.IsSuccessStatusCode)
                {
                    SetRole(AdminAccessRole.Owner);
                    return AdminAccessRole.Owner;
                }
            }
            catch { }

            // 3. Server-verified Sub-Admin check (`admins/{uid}` with identity match + active == true)
            try
            {
                var saResp = await AuthedSendAsync(HttpMethod.Get, $"{FirestoreBase}/admins/{LocalStore.Current.CloudUid}");
                if (saResp.IsSuccessStatusCode)
                {
                    var doc = Json.Deserialize<Dictionary<string, object>>(await saResp.Content.ReadAsStringAsync());
                    var fields = GetFields(doc);
                    string docUid = GetStr(fields, "uid", "");
                    string docEmail = GetStr(fields, "email", "");
                    bool active = GetBool(fields, "active");
                    bool idOk = (string.IsNullOrEmpty(docUid) || docUid == LocalStore.Current.CloudUid) &&
                                (string.IsNullOrEmpty(docEmail) || docEmail.Equals(LocalStore.Current.CloudEmail, StringComparison.OrdinalIgnoreCase));
                    if (idOk)
                    {
                        var r = active ? AdminAccessRole.SubAdmin : AdminAccessRole.SubAdminSuspended;
                        SetRole(r);
                        return r;
                    }
                }
            }
            catch { }

            SetRole(AdminAccessRole.None);
            return AdminAccessRole.None;
        }

        /// <summary>
        /// Redeems either a strictly 1-time Admin Invite (`ADM-...`) or a Single-Use Pro Coupon (`FL-...`) atomically via Firestore commit!
        /// </summary>
        public static async Task<(bool Ok, bool OpenedAdmin, string Message)> RedeemCodeAsync(string rawCode)
        {
            if (!IsSignedIn) return (false, false, "Please sign in with Google first.");
            string code = (rawCode ?? "").Trim().ToUpperInvariant();
            if (code.Length < 4) return (false, false, "Enter a valid coupon code.");

            // Check Admin Invite first if ADM- prefix or fallback
            var invResp = await AuthedSendAsync(HttpMethod.Get, $"{FirestoreBase}/admin_invites/{Uri.EscapeDataString(code)}");
            if (invResp.IsSuccessStatusCode)
            {
                var invDoc = Json.Deserialize<Dictionary<string, object>>(await invResp.Content.ReadAsStringAsync());
                var f = GetFields(invDoc);
                if (GetBool(f, "used")) return (false, false, "This admin code has already been used and is permanently disabled.");
                if (!GetBool(f, "active")) return (false, false, "Wrong coupon code.");
                long exp = GetLong(f, "expiresAtMs");
                long nowMs = ScheduleMath.NowUnixMs();
                if (exp > 0 && nowMs > exp) return (false, false, "This admin code has expired.");
                int credits = (int)Math.Max(1, GetLong(f, "initialCredits", 5));

                if (CurrentRole == AdminAccessRole.SubAdmin || CurrentRole == AdminAccessRole.Owner)
                    return (false, false, "You already have Admin access. Use the glowing Console button on Home.");

                // Atomic Firestore commit: update admin_invites/{code} + create admins/{uid}
                var commitBody = new Dictionary<string, object>
                {
                    { "writes", new object[]
                        {
                            new Dictionary<string, object>
                            {
                                { "update", new Dictionary<string, object>
                                    {
                                        { "name", $"projects/{ProjectId}/databases/(default)/documents/admin_invites/{code}" },
                                        { "fields", new Dictionary<string, object>
                                            {
                                                { "used", FsBool(true) },
                                                { "usedByUid", FsStr(LocalStore.Current.CloudUid) },
                                                { "usedByEmail", FsStr(LocalStore.Current.CloudEmail) },
                                                { "usedByName", FsStr(LocalStore.Current.CloudDisplayName) },
                                                { "usedAtMs", FsInt(nowMs) },
                                                { "usedDevice", FsStr("Windows " + Environment.OSVersion.Version) }
                                            }
                                        }
                                    }
                                },
                                { "updateMask", new Dictionary<string, object> { { "fieldPaths", new[] { "used", "usedByUid", "usedByEmail", "usedByName", "usedAtMs", "usedDevice" } } } }
                            },
                            new Dictionary<string, object>
                            {
                                { "update", new Dictionary<string, object>
                                    {
                                        { "name", $"projects/{ProjectId}/databases/(default)/documents/admins/{LocalStore.Current.CloudUid}" },
                                        { "fields", new Dictionary<string, object>
                                            {
                                                { "uid", FsStr(LocalStore.Current.CloudUid) },
                                                { "email", FsStr(LocalStore.Current.CloudEmail) },
                                                { "displayName", FsStr(LocalStore.Current.CloudDisplayName) },
                                                { "device", FsStr("Windows " + Environment.OSVersion.Version) },
                                                { "active", FsBool(true) },
                                                { "credits", FsInt(credits) },
                                                { "totalCreditsGranted", FsInt(credits) },
                                                { "couponsCreatedCount", FsInt(0) },
                                                { "inviteCodeUsed", FsStr(code) },
                                                { "lastCouponCode", FsStr("") },
                                                { "lastCouponAtMs", FsInt(0) },
                                                { "joinedAtMs", FsInt(nowMs) }
                                            }
                                        }
                                    }
                                },
                                { "updateTransforms", new object[]
                                    {
                                        new Dictionary<string, object> { { "fieldPath", "joinedAt" }, { "setToServerValue", "REQUEST_TIME" } }
                                    }
                                },
                                { "currentDocument", new Dictionary<string, object> { { "exists", false } } }
                            }
                        }
                    }
                };
                var commitResp = await AuthedSendAsync(HttpMethod.Post, $"{FirestoreBase}:commit", commitBody);
                if (!commitResp.IsSuccessStatusCode)
                    return (false, false, "Server rejected admin invite: " + await commitResp.Content.ReadAsStringAsync());

                await SyncEntitlementAndRoleAsync();
                return (true, true, "Admin access unlocked! Use the glowing Console button on Home anytime.");
            }

            // Otherwise check Pro Coupon (`coupons/{code}`)
            var cpResp = await AuthedSendAsync(HttpMethod.Get, $"{FirestoreBase}/coupons/{Uri.EscapeDataString(code)}");
            if (!cpResp.IsSuccessStatusCode) return (false, false, "Wrong coupon code.");
            var cpDoc = Json.Deserialize<Dictionary<string, object>>(await cpResp.Content.ReadAsStringAsync());
            var cf = GetFields(cpDoc);
            if (GetBool(cf, "used")) return (false, false, "This coupon has already been used.");
            if (!GetBool(cf, "active")) return (false, false, "Wrong coupon code.");
            long cExp = GetLong(cf, "expiresAtMs");
            long now = ScheduleMath.NowUnixMs();
            if (cExp > 0 && now > cExp) return (false, false, "This coupon has expired.");
            string planType = GetStr(cf, "planType", "LIFETIME");
            int durDays = (int)GetLong(cf, "durationDays");

            var redeemCommit = new Dictionary<string, object>
            {
                { "writes", new object[]
                    {
                        new Dictionary<string, object>
                        {
                            { "update", new Dictionary<string, object>
                                {
                                    { "name", $"projects/{ProjectId}/databases/(default)/documents/coupons/{code}" },
                                    { "fields", new Dictionary<string, object>
                                        {
                                            { "used", FsBool(true) },
                                            { "usedByUid", FsStr(LocalStore.Current.CloudUid) },
                                            { "usedByEmail", FsStr(LocalStore.Current.CloudEmail) },
                                            { "usedByName", FsStr(LocalStore.Current.CloudDisplayName) },
                                            { "usedAtMs", FsInt(now) },
                                            { "usedDevice", FsStr("Windows " + Environment.OSVersion.Version) }
                                        }
                                    }
                                }
                            },
                            { "updateMask", new Dictionary<string, object> { { "fieldPaths", new[] { "used", "usedByUid", "usedByEmail", "usedByName", "usedAtMs", "usedDevice" } } } }
                        },
                        new Dictionary<string, object>
                        {
                            { "update", new Dictionary<string, object>
                                {
                                    { "name", $"projects/{ProjectId}/databases/(default)/documents/pro_entitlements/{LocalStore.Current.CloudUid}" },
                                    { "fields", new Dictionary<string, object>
                                        {
                                            { "uid", FsStr(LocalStore.Current.CloudUid) },
                                            { "isPro", FsBool(true) },
                                            { "revoked", FsBool(false) },
                                            { "planType", FsStr(planType) },
                                            { "durationDays", FsInt(durDays) },
                                            { "couponCode", FsStr(code) },
                                            { "email", FsStr(LocalStore.Current.CloudEmail) },
                                            { "displayName", FsStr(LocalStore.Current.CloudDisplayName) },
                                            { "device", FsStr("Windows " + Environment.OSVersion.Version) },
                                            { "activatedAtMs", FsInt(now) }
                                        }
                                    }
                                }
                            },
                            { "updateTransforms", new object[]
                                {
                                    new Dictionary<string, object> { { "fieldPath", "activatedAt" }, { "setToServerValue", "REQUEST_TIME" } }
                                }
                            }
                        }
                    }
                }
            };
            var rResp = await AuthedSendAsync(HttpMethod.Post, $"{FirestoreBase}:commit", redeemCommit);
            if (!rResp.IsSuccessStatusCode)
                return (false, false, "Coupon redemption failed: " + await rResp.Content.ReadAsStringAsync());

            await SyncEntitlementAndRoleAsync();
            return (true, false, $"FocusLock Pro ({planType}) Unlocked!");
        }

        public static string GenerateSecureCode(string prefix = "FL")
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            byte[] buf = new byte[8];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(buf);
            char[] c = new char[8];
            for (int i = 0; i < 8; i++) c[i] = alphabet[buf[i] % alphabet.Length];
            return $"{prefix}-{new string(c, 0, 4)}-{new string(c, 4, 4)}";
        }

        public static async Task<(bool Ok, string Message)> OwnerCreateCouponAsync(string code, int durationDays, string note)
        {
            long now = ScheduleMath.NowUnixMs();
            string planType = durationDays <= 0 ? "LIFETIME" : (durationDays == 30 ? "MONTHLY" : (durationDays == 365 ? "YEARLY" : "CUSTOM"));
            var doc = new Dictionary<string, object>
            {
                { "fields", new Dictionary<string, object>
                    {
                        { "code", FsStr(code) },
                        { "active", FsBool(true) },
                        { "used", FsBool(false) },
                        { "planType", FsStr(planType) },
                        { "durationDays", FsInt(durationDays) },
                        { "discountPercent", FsInt(100) },
                        { "note", FsStr(note ?? "") },
                        { "createdAtMs", FsInt(now) },
                        { "createdBy", FsStr(LocalStore.Current.CloudEmail) },
                        { "createdByUid", FsStr(LocalStore.Current.CloudUid) },
                        { "createdByRole", FsStr("OWNER") },
                        { "expiresAtMs", FsInt(0) },
                        { "usedByUid", FsStr("") },
                        { "usedByEmail", FsStr("") },
                        { "usedByName", FsStr("") },
                        { "usedAtMs", FsInt(0) },
                        { "usedDevice", FsStr("") }
                    }
                }
            };
            var resp = await AuthedSendAsync(PatchMethod, $"{FirestoreBase}/coupons/{Uri.EscapeDataString(code)}", doc);
            return resp.IsSuccessStatusCode ? (true, $"Created coupon {code}") : (false, await resp.Content.ReadAsStringAsync());
        }

        public static async Task<(bool Ok, string Message)> OwnerCreateAdminInviteAsync(string code, int credits, string note)
        {
            long now = ScheduleMath.NowUnixMs();
            var doc = new Dictionary<string, object>
            {
                { "fields", new Dictionary<string, object>
                    {
                        { "code", FsStr(code) },
                        { "active", FsBool(true) },
                        { "used", FsBool(false) },
                        { "initialCredits", FsInt(Math.Max(1, credits)) },
                        { "note", FsStr(note ?? "") },
                        { "createdAtMs", FsInt(now) },
                        { "createdBy", FsStr(LocalStore.Current.CloudEmail) },
                        { "expiresAtMs", FsInt(now + 7L * 86_400_000L) },
                        { "usedByUid", FsStr("") },
                        { "usedByEmail", FsStr("") },
                        { "usedByName", FsStr("") },
                        { "usedAtMs", FsInt(0) },
                        { "usedDevice", FsStr("") }
                    }
                }
            };
            var resp = await AuthedSendAsync(PatchMethod, $"{FirestoreBase}/admin_invites/{Uri.EscapeDataString(code)}", doc);
            return resp.IsSuccessStatusCode ? (true, $"Created 1-time Admin Invite {code} ({credits} credits)") : (false, await resp.Content.ReadAsStringAsync());
        }

        public static async Task<List<CouponRecord>> FetchCouponsAsync()
        {
            var list = new List<CouponRecord>();
            try
            {
                var resp = await AuthedSendAsync(HttpMethod.Get, $"{FirestoreBase}/coupons?pageSize=100");
                if (!resp.IsSuccessStatusCode) return list;
                var map = Json.Deserialize<Dictionary<string, object>>(await resp.Content.ReadAsStringAsync());
                if (map == null || !map.ContainsKey("documents")) return list;
                var docs = map["documents"] as System.Collections.IEnumerable;
                if (docs == null) return list;
                foreach (var obj in docs)
                {
                    var f = GetFields(obj as Dictionary<string, object>);
                    list.Add(new CouponRecord
                    {
                        Code = GetStr(f, "code", ""),
                        Active = GetBool(f, "active"),
                        Used = GetBool(f, "used"),
                        PlanType = GetStr(f, "planType", ""),
                        DurationDays = (int)GetLong(f, "durationDays"),
                        Note = GetStr(f, "note", ""),
                        CreatedBy = GetStr(f, "createdBy", ""),
                        UsedByEmail = GetStr(f, "usedByEmail", ""),
                        CreatedAtMs = GetLong(f, "createdAtMs")
                    });
                }
            }
            catch { }
            return list.OrderByDescending(c => c.CreatedAtMs).ToList();
        }

        public static async Task<List<SubAdminRecord>> FetchSubAdminsAsync()
        {
            var list = new List<SubAdminRecord>();
            try
            {
                var resp = await AuthedSendAsync(HttpMethod.Get, $"{FirestoreBase}/admins?pageSize=100");
                if (!resp.IsSuccessStatusCode) return list;
                var map = Json.Deserialize<Dictionary<string, object>>(await resp.Content.ReadAsStringAsync());
                if (map == null || !map.ContainsKey("documents")) return list;
                var docs = map["documents"] as System.Collections.IEnumerable;
                if (docs == null) return list;
                foreach (var obj in docs)
                {
                    var f = GetFields(obj as Dictionary<string, object>);
                    list.Add(new SubAdminRecord
                    {
                        Uid = GetStr(f, "uid", ""),
                        Email = GetStr(f, "email", ""),
                        DisplayName = GetStr(f, "displayName", ""),
                        Active = GetBool(f, "active"),
                        Credits = (int)GetLong(f, "credits"),
                        CouponsCreatedCount = (int)GetLong(f, "couponsCreatedCount")
                    });
                }
            }
            catch { }
            return list;
        }

        private static Dictionary<string, object> FsStr(string v) => new Dictionary<string, object> { { "stringValue", v ?? "" } };
        private static Dictionary<string, object> FsBool(bool v) => new Dictionary<string, object> { { "booleanValue", v } };
        private static Dictionary<string, object> FsInt(long v) => new Dictionary<string, object> { { "integerValue", v.ToString() } };

        private static Dictionary<string, object> GetFields(Dictionary<string, object> doc)
            => doc != null && doc.ContainsKey("fields") ? doc["fields"] as Dictionary<string, object> : null;

        private static string GetStr(Dictionary<string, object> f, string key, string def = "")
        {
            if (f == null || !f.ContainsKey(key)) return def;
            var d = f[key] as Dictionary<string, object>;
            return d != null && d.ContainsKey("stringValue") ? Convert.ToString(d["stringValue"]) : def;
        }

        private static bool GetBool(Dictionary<string, object> f, string key)
        {
            if (f == null || !f.ContainsKey(key)) return false;
            var d = f[key] as Dictionary<string, object>;
            return d != null && d.ContainsKey("booleanValue") && Convert.ToBoolean(d["booleanValue"]);
        }

        private static long GetLong(Dictionary<string, object> f, string key, long def = 0)
        {
            if (f == null || !f.ContainsKey(key)) return def;
            var d = f[key] as Dictionary<string, object>;
            if (d == null || !d.ContainsKey("integerValue")) return def;
            return long.TryParse(Convert.ToString(d["integerValue"]), out long v) ? v : def;
        }

        private static void WriteHtml(HttpListenerResponse resp, string html)
        {
            byte[] b = Encoding.UTF8.GetBytes(html);
            resp.ContentType = "text/html; charset=utf-8";
            resp.ContentLength64 = b.Length;
            resp.OutputStream.Write(b, 0, b.Length);
            resp.Close();
        }
    }
}

using System.Collections.Concurrent;
using System.Security.Cryptography;

sealed record Login(string Username, string Password);
sealed record WebSession(Account Account, DateTimeOffset Expires);
sealed class Access(LocalAccountStore accounts)
{
    // The tab selects a cookie. Only its HttpOnly token authenticates the request.
    static string Cookie(HttpContext c)
    {
        var tab = c.Request.Headers["X-Release-Tab"].ToString();
        if (tab.Length == 0) return "unity_release_session";
        if (!Guid.TryParseExact(tab, "N", out var id)) throw new ApiError(400, "无效的登录页标识。");
        return $"unity_release_session_{id:N}";
    }
    readonly ConcurrentDictionary<string, WebSession> sessions = new();
    public Account? Session(HttpContext c)
    {
        if (c.Request.Cookies[Cookie(c)] is not { } key || !sessions.TryGetValue(key, out var session)) return null;
        if (session.Expires > DateTimeOffset.UtcNow && accounts.Read().Find(session.Account.SameSession) is {} current) return current;
        Drop(key); return null;
    }

    public void Login(HttpContext c, Login form)
    {
        if (string.IsNullOrWhiteSpace(form.Username) || form.Username.Length > 128 || string.IsNullOrEmpty(form.Password) || form.Password.Length > 1024)
            throw new ApiError(400, "请填写账号和密码。");
        var account = accounts.Authenticate(form.Username, form.Password) ?? throw new ApiError(401, "账号或密码错误。");
        StartSession(c, account);
    }

    public void LoginGuest(HttpContext c) => StartSession(c, accounts.Read().Single(a => a.IsGuest));

    void StartSession(HttpContext c, Account account)
    {
        foreach (var pair in sessions) if (pair.Value.Expires <= DateTimeOffset.UtcNow) Drop(pair.Key);
        if (c.Request.Cookies[Cookie(c)] is { } previous) Drop(previous);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var expires = DateTimeOffset.UtcNow.AddHours(8);
        sessions[token] = new(account, expires);
        c.Response.Cookies.Append(Cookie(c), token, new CookieOptions
        {
            HttpOnly = true,
            Secure = c.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            Expires = expires
        });
    }

    public void Logout(HttpContext c)
    {
        if (c.Request.Cookies[Cookie(c)] is { } key) Drop(key);
        c.Response.Cookies.Delete(Cookie(c), new CookieOptions { Path = "/" });
    }
    void Drop(string key) => sessions.TryRemove(key, out _);
}

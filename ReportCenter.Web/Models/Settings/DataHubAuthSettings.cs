using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace ReportCenter.Web.Models.Settings;

/// <summary>
/// DataHubApi 登入設定 — 對應 appsettings 的 DataHubAuth 區段。
/// 帳密驗證與 Refresh Token 都由 DataHubApi 負責（與 PKPortal 共用），
/// 本站只用公鑰驗證 DataHubApi 發出的 RS256 JWT，再發自己的 Cookie。
/// </summary>
public class DataHubAuthSettings
{
    public const string SectionName = "DataHubAuth";

    /// <summary>DataHubApi 的 API 根網址（含 /api），例如 https://datahubapi.prokits.com.tw/api</summary>
    public string ApiBaseUrl { get; set; } = "";

    /// <summary>JWT 發行者，須與 DataHubApi 的 Jwt:Issuer 相同</summary>
    public string Issuer { get; set; } = "DataHubApi";

    /// <summary>
    /// JWT 使用對象（本站在 DataHubApi Jwt:Clients 登記的名稱）；登入頁呼叫 Refresh 時也帶同一個值，
    /// DataHubApi 才會簽發這個 aud
    /// </summary>
    public string Audience { get; set; } = "ReportCenter";

    /// <summary>DataHubApi 的 RS256 公鑰（PEM，換行寫成 \n）；公鑰不是機密</summary>
    public string PublicKeyPem { get; set; } = "";

    /// <summary>本站登入 Cookie 有效小時數，期間內有使用就會延長</summary>
    public int CookieHours { get; set; } = 8;

    /// <summary>
    /// 呼叫 DataHubApi Sessions/Validate 用的站台金鑰（REPORTCENTER），放站台機密檔，不進版控。
    /// 開發環境未設定時不做伺服器端登入確認
    /// </summary>
    public string SessionApiKey { get; set; } = "";

    /// <summary>每隔幾分鐘向 DataHubApi 確認一次登入是否仍有效</summary>
    public int SessionCheckMinutes { get; set; } = 5;

    /// <summary>PKPortal 統一登入頁網址，例如 https://portal.prokits.com.tw/login.html</summary>
    public string CentralLoginUrl { get; set; } = "";

    /// <summary>
    /// 本站對外的 origin（https://主機[:port]，不含路徑），組統一登入頁的 returnUrl 用；
    /// 必須與 DataHubApi Jwt:Clients 登記的 Origin 相同。刻意不從 Host header 取得
    /// </summary>
    public string SiteOrigin { get; set; } = "";

    /// <summary>
    /// 緊急開關：true 時不導向統一登入頁，改顯示本站帳密表單（PKPortal 長時間無法使用時才開）
    /// </summary>
    public bool LocalLoginFallback { get; set; }

    /// <summary>由公鑰建立驗證用金鑰；未設定或格式錯誤時回傳 null</summary>
    public RsaSecurityKey? GetValidationKey()
    {
        if (string.IsNullOrWhiteSpace(PublicKeyPem))
            return null;

        var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(PublicKeyPem);
        }
        catch (ArgumentException)
        {
            rsa.Dispose();
            return null;
        }

        return new RsaSecurityKey(rsa);
    }

    /// <summary>
    /// 非開發環境的啟動檢查：API 網址必須是 https，公鑰必須可解析，必須設定站台金鑰；
    /// 使用統一登入頁時（LocalLoginFallback=false），統一登入頁網址與本站 origin 也必須是 https
    /// </summary>
    public bool IsValidForProduction()
        => IsHttpsUrl(ApiBaseUrl)
           && GetValidationKey() != null
           && CookieHours > 0
           && !string.IsNullOrWhiteSpace(SessionApiKey)
           && SessionCheckMinutes > 0
           && (LocalLoginFallback || (IsHttpsUrl(CentralLoginUrl) && IsOrigin(SiteOrigin)));

    private static bool IsHttpsUrl(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    /// <summary>https 且只有 scheme + host + port（不含路徑、查詢字串）</summary>
    private static bool IsOrigin(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps
           && uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);
}

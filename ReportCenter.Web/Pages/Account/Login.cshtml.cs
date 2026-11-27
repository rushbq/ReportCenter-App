using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using ReportCenter.Web.Models.Settings;
using ReportCenter.Web.Services;

namespace ReportCenter.Web.Pages.Account;

/// <summary>
/// 登入頁 — 先以 DataHubApi 的 Refresh Token 自動登入 (在 PKPortal 等站台登入過即可免登)，
/// 失敗就導向 PKPortal 統一登入頁，登入後再導回本頁重試一次 Refresh。
/// 緊急開關 DataHubAuth:LocalLoginFallback=true 時改顯示本站帳密表單 (帳密直接送 DataHubApi，不經過本站伺服器)。
/// 本站只負責驗證 DataHubApi 發出的 JWT 並發本站 Cookie。
/// </summary>
[AllowAnonymous]
public class LoginModel : PageModel
{
    private readonly IDataHubTokenValidator _validator;
    private readonly TimeProvider _time;
    private readonly int _sessionCheckMinutes;
    private readonly DataHubAuthSettings _auth;
    private readonly ILogger<LoginModel> _logger;

    /// <summary>從統一登入頁導回時 from 參數的值</summary>
    public const string FromCentral = "central";

    public LoginModel(
        IDataHubTokenValidator validator,
        IOptions<DataHubAuthSettings> authSettings,
        IOptions<SiteSettings> siteSettings,
        TimeProvider time,
        ILogger<LoginModel> logger)
    {
        _validator = validator;
        _time = time;
        _sessionCheckMinutes = authSettings.Value.SessionCheckMinutes;
        _auth = authSettings.Value;
        _logger = logger;
        ApiBaseUrl = authSettings.Value.ApiBaseUrl;
        Audience = authSettings.Value.Audience;
        SiteTitle = siteSettings.Value.Title;
    }

    /// <summary>DataHubApi 的 API 根網址 (前端呼叫 Login / Refresh 用)</summary>
    public string ApiBaseUrl { get; }

    /// <summary>本站在 DataHubApi 登記的 audience (前端呼叫 Login / Refresh 時帶上)</summary>
    public string Audience { get; }

    /// <summary>站台名稱</summary>
    public string SiteTitle { get; }

    /// <summary>登入後要導回的站內網址</summary>
    public string ReturnUrl { get; private set; } = "/";

    /// <summary>是否剛登出 (剛登出時不做自動登入)</summary>
    public bool LoggedOut { get; private set; }

    /// <summary>是否顯示本站帳密表單 (緊急開關 LocalLoginFallback)</summary>
    public bool LocalLoginFallback => _auth.LocalLoginFallback;

    /// <summary>Refresh 失敗時前端的處理方式</summary>
    public RefreshFailureAction OnRefreshFailure { get; private set; }

    /// <summary>導向統一登入頁的網址 (OnRefreshFailure = RedirectToCentral 時才有值)</summary>
    public string? CentralLoginRedirectUrl { get; private set; }

    /// <summary>「重新登入」按鈕的網址：回到本頁、不帶 from / loggedOut，Refresh 失敗會再導向統一登入頁一次</summary>
    public string ReloginUrl => "/Account/Login?returnUrl=" + Uri.EscapeDataString(ReturnUrl);

    public IActionResult OnGet(string? returnUrl, bool loggedOut = false, string? from = null)
    {
        ReturnUrl = SafeReturnUrl(returnUrl);
        LoggedOut = loggedOut;

        if (!loggedOut && User.Identity?.IsAuthenticated == true)
            return LocalRedirect(ReturnUrl);

        OnRefreshFailure = DecideRefreshFailure(_auth.LocalLoginFallback, string.Equals(from, FromCentral, StringComparison.Ordinal));
        if (OnRefreshFailure == RefreshFailureAction.RedirectToCentral)
            CentralLoginRedirectUrl = BuildCentralLoginUrl(_auth.CentralLoginUrl, _auth.SiteOrigin, ReturnUrl);

        return Page();
    }

    /// <summary>
    /// Refresh 失敗時怎麼做：緊急開關開啟 → 本站表單；剛從統一登入頁回來還是失敗 → 顯示錯誤 (防止無限循環)；
    /// 其他 → 導向統一登入頁
    /// </summary>
    public static RefreshFailureAction DecideRefreshFailure(bool localLoginFallback, bool fromCentral)
        => localLoginFallback ? RefreshFailureAction.ShowLocalForm
            : fromCentral ? RefreshFailureAction.ShowCentralError
            : RefreshFailureAction.RedirectToCentral;

    /// <summary>
    /// 組統一登入頁網址：{centralLoginUrl}?returnUrl={本站 origin}/Account/Login?returnUrl={站內網址}&amp;from=central。
    /// origin 取自設定 (不信任 Host header)，PKPortal 只接受登記在 DataHubApi Jwt:Clients 的 origin
    /// </summary>
    public static string BuildCentralLoginUrl(string centralLoginUrl, string siteOrigin, string localReturnUrl)
    {
        var back = siteOrigin.TrimEnd('/') + "/Account/Login?returnUrl=" + Uri.EscapeDataString(localReturnUrl)
                   + "&from=" + FromCentral;
        var separator = centralLoginUrl.Contains('?') ? '&' : '?';
        return centralLoginUrl + separator + "returnUrl=" + Uri.EscapeDataString(back);
    }

    /// <summary>以 DataHubApi 發出的 JWT 登入本站</summary>
    public async Task<IActionResult> OnPostSignInAsync([FromForm] string? token, [FromForm] string? returnUrl)
    {
        var info = await _validator.ValidateAsync(token);
        if (info == null)
        {
            return new JsonResult(new { success = false, message = "登入憑證無效，請重新登入" })
            {
                StatusCode = StatusCodes.Status401Unauthorized
            };
        }

        // sid 供 OnValidatePrincipal 定期向 DataHubApi 確認登入是否仍有效；剛拿到 JWT 等於剛確認過
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, info.Account), new Claim(SessionPrincipalValidator.SidClaim, info.Sid)],
            CookieAuthenticationDefaults.AuthenticationScheme);
        var properties = new AuthenticationProperties { IsPersistent = true };
        SessionPrincipalValidator.ScheduleNextCheck(properties, _time.GetUtcNow().AddMinutes(_sessionCheckMinutes));
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            properties);

        _logger.LogInformation("使用者 {Account} 登入報表中心", info.Account);
        return new JsonResult(new { success = true, redirect = SafeReturnUrl(returnUrl) });
    }

    /// <summary>只接受站內相對網址，避免被當成開放轉址</summary>
    private string SafeReturnUrl(string? url)
        => !string.IsNullOrEmpty(url) && Url.IsLocalUrl(url) && !url.StartsWith("/Account/", StringComparison.OrdinalIgnoreCase)
            ? url
            : "/";
}

/// <summary>登入頁 Refresh 失敗時的處理方式</summary>
public enum RefreshFailureAction
{
    /// <summary>導向 PKPortal 統一登入頁</summary>
    RedirectToCentral,
    /// <summary>從統一登入頁回來仍失敗：顯示錯誤說明與「重新登入」按鈕，不再導回去</summary>
    ShowCentralError,
    /// <summary>緊急開關開啟：顯示本站帳密表單</summary>
    ShowLocalForm,
}

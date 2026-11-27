namespace ReportCenter.Web.Services;

using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using ReportCenter.Web.Models.Settings;

/// <summary>
/// 本站 Cookie 的伺服器端登入確認（CookieAuthenticationEvents.OnValidatePrincipal）：
/// 每隔 DataHubAuth:SessionCheckMinutes 向 DataHubApi 確認 Cookie 裡的 sid 是否仍有效，
/// 讓 DataHubApi 撤銷登入或 AD 停用帳號後，本站在數分鐘內擋下請求（不再只靠前端 site.js）。
/// </summary>
public class SessionPrincipalValidator
{
    /// <summary>本站 Cookie 中存放 DataHubApi 登入識別碼（JWT 的 sid）的 claim</summary>
    public const string SidClaim = "dh_sid";

    /// <summary>下次要確認的時間（UTC ticks），存在 Cookie 的 AuthenticationProperties</summary>
    public const string NextCheckItem = ".dh_next_check";

    /// <summary>DataHubApi 暫時無法確認時，多久後再試</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

    private readonly IDataHubSessionValidator _sessions;
    private readonly DataHubAuthSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<SessionPrincipalValidator> _logger;

    public SessionPrincipalValidator(
        IDataHubSessionValidator sessions,
        IOptions<DataHubAuthSettings> settings,
        TimeProvider time,
        ILogger<SessionPrincipalValidator> logger)
    {
        _sessions = sessions;
        _settings = settings.Value;
        _time = time;
        _logger = logger;
    }

    /// <summary>記錄下次確認時間（登入時呼叫：剛拿到 JWT 等於剛確認過）</summary>
    public static void ScheduleNextCheck(AuthenticationProperties properties, DateTimeOffset at)
        => properties.Items[NextCheckItem] = at.UtcTicks.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 確認 Cookie 是否仍有效：沒有 sid 或 DataHubApi 回覆失效 → 登出；
    /// DataHubApi 暫時無法確認 → 先放行（fail-open）、寫 Warning，1 分鐘後再試
    /// </summary>
    public async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        // 只有開發環境允許不設定金鑰（其他環境由啟動檢查擋下），此時不做伺服器端確認
        if (string.IsNullOrWhiteSpace(_settings.SessionApiKey))
            return;

        var account = context.Principal?.Identity?.Name;
        var sid = context.Principal?.FindFirst(SidClaim)?.Value;
        if (string.IsNullOrEmpty(account) || string.IsNullOrEmpty(sid))
        {
            // v2.9 以前發出的 Cookie：登出後登入頁會用 Refresh Token 自動登回，不用重新輸入帳密
            _logger.LogInformation("使用者 {Account} 的登入 Cookie 沒有 sid，要求重新登入", account);
            await RejectAsync(context);
            return;
        }

        var now = _time.GetUtcNow();
        if (GetNextCheck(context.Properties) is { } next && now < next)
            return;

        var result = await _sessions.ValidateAsync(sid, account, context.HttpContext.RequestAborted);
        switch (result.State)
        {
            case DataHubSessionState.Active:
                ScheduleNextCheck(context.Properties, now.AddMinutes(_settings.SessionCheckMinutes));
                context.ShouldRenew = true;
                break;

            case DataHubSessionState.Inactive:
                _logger.LogInformation("使用者 {Account} 的登入 {Sid} 已失效（{Reason}），登出報表中心",
                    account, sid, result.Detail);
                await RejectAsync(context);
                break;

            default:
                _logger.LogWarning(result.Exception,
                    "無法向 DataHubApi 確認使用者 {Account} 的登入狀態（{Detail}），先放行，{RetryMinutes} 分鐘後再試",
                    account, result.Detail, RetryDelay.TotalMinutes);
                ScheduleNextCheck(context.Properties, now.Add(RetryDelay));
                context.ShouldRenew = true;   // 把下次確認時間寫回 Cookie，避免每個請求都呼叫 DataHubApi
                break;
        }
    }

    private static DateTimeOffset? GetNextCheck(AuthenticationProperties properties)
        => properties.Items.TryGetValue(NextCheckItem, out var value)
           && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
           && ticks <= DateTimeOffset.MaxValue.UtcTicks
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : null;

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(context.Scheme.Name);
    }
}

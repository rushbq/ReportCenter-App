namespace ReportCenter.Web.Services;

/// <summary>
/// 向 DataHubApi 確認一次登入（sid）是否仍有效：被撤銷、過期、AD 帳號停用時回傳失效
/// </summary>
public interface IDataHubSessionValidator
{
    /// <summary>
    /// 呼叫 DataHubApi <c>POST /api/Auth/Sessions/Validate</c>。
    /// 連不上、逾時、503 或回應格式不對時回傳 <see cref="DataHubSessionState.Unavailable"/>，不拋出例外（呼叫端取消除外）
    /// </summary>
    Task<DataHubSessionResult> ValidateAsync(string sid, string account, CancellationToken cancellationToken);
}

/// <summary>確認結果</summary>
public enum DataHubSessionState
{
    /// <summary>登入仍有效</summary>
    Active,
    /// <summary>登入已失效（Revoked / Expired / AdDisabled / NotFound）</summary>
    Inactive,
    /// <summary>暫時無法確認（DataHubApi、AD 或資料庫連不上），呼叫端應先放行</summary>
    Unavailable,
}

/// <summary>確認結果與原因</summary>
/// <param name="State">確認結果</param>
/// <param name="Detail">失效原因（Inactive）或無法確認的原因（Unavailable），寫 log 用</param>
/// <param name="Exception">無法確認時的例外，寫 log 用</param>
public record DataHubSessionResult(DataHubSessionState State, string? Detail = null, Exception? Exception = null)
{
    /// <summary>登入仍有效</summary>
    public static readonly DataHubSessionResult Active = new(DataHubSessionState.Active);
}

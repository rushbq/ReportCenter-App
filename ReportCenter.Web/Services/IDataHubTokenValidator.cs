namespace ReportCenter.Web.Services;

/// <summary>
/// 驗證 DataHubApi 發出的 JWT（RS256），取出登入者工號與登入識別碼（sid）
/// </summary>
public interface IDataHubTokenValidator
{
    /// <summary>
    /// 驗證簽章、發行者、使用對象與有效期限；通過且帶有 sid 時回傳工號（已去除網域）與 sid，否則回傳 null
    /// </summary>
    Task<DataHubTokenInfo?> ValidateAsync(string? token);
}

/// <summary>JWT 驗證通過後取出的登入資訊</summary>
/// <param name="Account">工號（已去除網域）</param>
/// <param name="Sid">DataHubApi 的登入識別碼（Refresh Token 的 FamilyId），伺服器端確認登入狀態時使用</param>
public record DataHubTokenInfo(string Account, string Sid);

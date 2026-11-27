namespace ReportCenter.Web.Services;

using System.Net;
using System.Text.Json;

/// <summary>
/// 以站台金鑰（Header <c>X-Api-Key</c>，DataHubAuth:SessionApiKey）呼叫 DataHubApi 確認登入狀態。
/// typed HttpClient，BaseAddress、金鑰與逾時在 Program.cs 設定。
/// </summary>
public class DataHubSessionValidator : IDataHubSessionValidator
{
    private readonly HttpClient _http;

    public DataHubSessionValidator(HttpClient http) => _http = http;

    /// <inheritdoc />
    public async Task<DataHubSessionResult> ValidateAsync(string sid, string account, CancellationToken cancellationToken)
    {
        try
        {
            using var res = await _http.PostAsJsonAsync(
                "Auth/Sessions/Validate", new { sid, username = account }, cancellationToken);
            if (!res.IsSuccessStatusCode)
            {
                var detail = res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? $"HTTP {(int)res.StatusCode}，請確認 DataHubAuth:SessionApiKey 與 DataHubApi 的 REPORTCENTER 金鑰一致"
                    : $"HTTP {(int)res.StatusCode}";
                return new DataHubSessionResult(DataHubSessionState.Unavailable, detail);
            }

            var body = await res.Content.ReadFromJsonAsync<ValidateResponse>(JsonSerializerOptions.Web, cancellationToken);
            if (body?.Data == null)
                return new DataHubSessionResult(DataHubSessionState.Unavailable, "回應沒有 data");

            return body.Data.Active
                ? DataHubSessionResult.Active
                : new DataHubSessionResult(DataHubSessionState.Inactive, body.Data.Reason ?? "未提供原因");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;   // 使用者中斷請求，不是 DataHubApi 的問題
        }
        catch (Exception ex)
        {
            // 逾時 (TaskCanceledException)、連線失敗 (HttpRequestException)、回應不是 JSON (JsonException) 等；
            // 由呼叫端 (SessionPrincipalValidator) 連同例外寫 Warning log
            return new DataHubSessionResult(DataHubSessionState.Unavailable, ex.GetType().Name, ex);
        }
    }

    // DataHubApi 回應格式：{ statusCode, message, data: { active, reason } }
    private sealed record ValidateResponse(ValidateData? Data);
    private sealed record ValidateData(bool Active, string? Reason);
}

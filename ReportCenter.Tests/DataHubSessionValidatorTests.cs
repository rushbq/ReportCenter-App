using System.Net;
using System.Text;
using ReportCenter.Web.Services;

namespace ReportCenter.Tests;

/// <summary>呼叫 DataHubApi Sessions/Validate：解析結果、各種失敗都回 Unavailable（fail-open 的依據）</summary>
public class DataHubSessionValidatorTests
{
    private static (DataHubSessionValidator validator, StubHandler handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://dh.test/api/") };
        http.DefaultRequestHeaders.Add("X-Api-Key", "test-key");
        return (new DataHubSessionValidator(http), handler);
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json)
        => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task 有效_回傳Active並送出sid帳號與金鑰()
    {
        var (validator, handler) = Create(_ => Json(HttpStatusCode.OK,
            """{ "statusCode": 200, "message": "登入中", "data": { "active": true } }"""));

        var result = await validator.ValidateAsync("sid-1", "10308", CancellationToken.None);

        Assert.Equal(DataHubSessionState.Active, result.State);
        Assert.Equal("https://dh.test/api/Auth/Sessions/Validate", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal(HttpMethod.Post, handler.LastRequest.Method);
        Assert.Equal("test-key", handler.LastRequest.Headers.GetValues("X-Api-Key").Single());
        Assert.Contains("\"sid\":\"sid-1\"", handler.LastBody);
        Assert.Contains("\"username\":\"10308\"", handler.LastBody);
    }

    [Fact]
    public async Task 已失效_回傳Inactive與原因()
    {
        var (validator, _) = Create(_ => Json(HttpStatusCode.OK,
            """{ "statusCode": 200, "message": "登入已失效", "data": { "active": false, "reason": "Revoked" } }"""));

        var result = await validator.ValidateAsync("sid-1", "10308", CancellationToken.None);

        Assert.Equal(DataHubSessionState.Inactive, result.State);
        Assert.Equal("Revoked", result.Detail);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task 非200_回傳Unavailable(HttpStatusCode code)
    {
        var (validator, _) = Create(_ => Json(code, """{ "statusCode": 0, "message": "x" }"""));

        var result = await validator.ValidateAsync("sid-1", "10308", CancellationToken.None);

        Assert.Equal(DataHubSessionState.Unavailable, result.State);
        Assert.Contains(((int)code).ToString(), result.Detail);
    }

    [Fact]
    public async Task 連線失敗_回傳Unavailable()
    {
        var (validator, _) = Create(_ => throw new HttpRequestException("連不上"));

        var result = await validator.ValidateAsync("sid-1", "10308", CancellationToken.None);

        Assert.Equal(DataHubSessionState.Unavailable, result.State);
        Assert.IsType<HttpRequestException>(result.Exception);
    }

    [Fact]
    public async Task 逾時_回傳Unavailable()
    {
        // HttpClient 逾時時拋出的是 TaskCanceledException，但呼叫端並沒有取消
        var (validator, _) = Create(_ => throw new TaskCanceledException("逾時"));

        var result = await validator.ValidateAsync("sid-1", "10308", CancellationToken.None);

        Assert.Equal(DataHubSessionState.Unavailable, result.State);
    }

    [Fact]
    public async Task 回應不是JSON_回傳Unavailable()
    {
        var (validator, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>維護中</html>", Encoding.UTF8, "text/html")
        });

        var result = await validator.ValidateAsync("sid-1", "10308", CancellationToken.None);

        Assert.Equal(DataHubSessionState.Unavailable, result.State);
    }

    [Fact]
    public async Task 呼叫端取消_拋出例外而不是當成無法確認()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var (validator, _) = Create(_ => Json(HttpStatusCode.OK, """{ "data": { "active": true } }"""));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync("sid-1", "10308", cts.Token));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string LastBody { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastRequest = request;
            LastBody = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            return respond(request);
        }
    }
}

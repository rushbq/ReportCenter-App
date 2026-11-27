using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using ReportCenter.Web.Models.Settings;
using ReportCenter.Web.Services;

namespace ReportCenter.Tests;

/// <summary>OnValidatePrincipal：何時呼叫 DataHubApi、失效時登出、無法確認時 fail-open</summary>
public class SessionPrincipalValidatorTests
{
    private const string Sid = "6f1c2a8e-8f0e-4c55-9a43-3b3a6c1d2e4f";
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 9, 0, 0, TimeSpan.Zero);

    private readonly IDataHubSessionValidator _sessions = Substitute.For<IDataHubSessionValidator>();
    private readonly IAuthenticationService _auth = Substitute.For<IAuthenticationService>();

    private SessionPrincipalValidator CreateValidator(string apiKey = "test-key")
        => new(_sessions,
            Options.Create(new DataHubAuthSettings { SessionApiKey = apiKey, SessionCheckMinutes = 5 }),
            new FixedTimeProvider(Now),
            NullLogger<SessionPrincipalValidator>.Instance);

    private CookieValidatePrincipalContext CreateContext(string? sid = Sid, DateTimeOffset? nextCheck = null)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, "10308") };
        if (sid != null) claims.Add(new Claim(SessionPrincipalValidator.SidClaim, sid));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));

        var properties = new AuthenticationProperties();
        if (nextCheck != null) SessionPrincipalValidator.ScheduleNextCheck(properties, nextCheck.Value);

        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(_auth).BuildServiceProvider()
        };
        var scheme = new AuthenticationScheme(
            CookieAuthenticationDefaults.AuthenticationScheme, null, typeof(CookieAuthenticationHandler));
        var ticket = new AuthenticationTicket(principal, properties, scheme.Name);
        return new CookieValidatePrincipalContext(http, scheme, new CookieAuthenticationOptions(), ticket);
    }

    private static DateTimeOffset? NextCheckOf(CookieValidatePrincipalContext ctx)
        => ctx.Properties.Items.TryGetValue(SessionPrincipalValidator.NextCheckItem, out var v) && v != null
            ? new DateTimeOffset(long.Parse(v), TimeSpan.Zero)
            : null;

    private void AssertSignedOut(CookieValidatePrincipalContext ctx)
    {
        Assert.Null(ctx.Principal);
        _auth.Received(1).SignOutAsync(ctx.HttpContext, CookieAuthenticationDefaults.AuthenticationScheme, Arg.Any<AuthenticationProperties?>());
    }

    [Fact]
    public async Task 舊Cookie沒有sid_登出且不呼叫DataHubApi()
    {
        var ctx = CreateContext(sid: null, nextCheck: Now.AddMinutes(3));

        await CreateValidator().ValidateAsync(ctx);

        AssertSignedOut(ctx);
        await _sessions.DidNotReceiveWithAnyArgs().ValidateAsync(default!, default!, default);
    }

    [Fact]
    public async Task 還沒到確認時間_不呼叫DataHubApi也不更新Cookie()
    {
        var ctx = CreateContext(nextCheck: Now.AddMinutes(3));

        await CreateValidator().ValidateAsync(ctx);

        Assert.NotNull(ctx.Principal);
        Assert.False(ctx.ShouldRenew);
        await _sessions.DidNotReceiveWithAnyArgs().ValidateAsync(default!, default!, default);
    }

    [Fact]
    public async Task 到了確認時間且仍有效_更新確認時間並續期Cookie()
    {
        _sessions.ValidateAsync(Sid, "10308", Arg.Any<CancellationToken>()).Returns(DataHubSessionResult.Active);
        var ctx = CreateContext(nextCheck: Now.AddSeconds(-1));

        await CreateValidator().ValidateAsync(ctx);

        Assert.NotNull(ctx.Principal);
        Assert.True(ctx.ShouldRenew);
        Assert.Equal(Now.AddMinutes(5), NextCheckOf(ctx));
        await _auth.DidNotReceiveWithAnyArgs().SignOutAsync(default!, default, default);
    }

    [Fact]
    public async Task 沒有確認時間紀錄_立即確認()
    {
        _sessions.ValidateAsync(Sid, "10308", Arg.Any<CancellationToken>()).Returns(DataHubSessionResult.Active);
        var ctx = CreateContext(nextCheck: null);

        await CreateValidator().ValidateAsync(ctx);

        await _sessions.Received(1).ValidateAsync(Sid, "10308", Arg.Any<CancellationToken>());
        Assert.Equal(Now.AddMinutes(5), NextCheckOf(ctx));
    }

    [Theory]
    [InlineData("Revoked")]
    [InlineData("Expired")]
    [InlineData("AdDisabled")]
    [InlineData("NotFound")]
    public async Task 登入已失效_登出(string reason)
    {
        _sessions.ValidateAsync(Sid, "10308", Arg.Any<CancellationToken>())
            .Returns(new DataHubSessionResult(DataHubSessionState.Inactive, reason));
        var ctx = CreateContext(nextCheck: Now.AddMinutes(-1));

        await CreateValidator().ValidateAsync(ctx);

        AssertSignedOut(ctx);
    }

    [Fact]
    public async Task DataHubApi無法確認_先放行並在1分鐘後再試()
    {
        _sessions.ValidateAsync(Sid, "10308", Arg.Any<CancellationToken>())
            .Returns(new DataHubSessionResult(DataHubSessionState.Unavailable, "HTTP 503"));
        var ctx = CreateContext(nextCheck: Now.AddMinutes(-1));

        await CreateValidator().ValidateAsync(ctx);

        Assert.NotNull(ctx.Principal);
        Assert.True(ctx.ShouldRenew);
        Assert.Equal(Now.AddMinutes(1), NextCheckOf(ctx));
        await _auth.DidNotReceiveWithAnyArgs().SignOutAsync(default!, default, default);
    }

    [Fact]
    public async Task 未設定站台金鑰_開發環境不做確認()
    {
        var ctx = CreateContext(sid: null);

        await CreateValidator(apiKey: "").ValidateAsync(ctx);

        Assert.NotNull(ctx.Principal);
        await _sessions.DidNotReceiveWithAnyArgs().ValidateAsync(default!, default!, default);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

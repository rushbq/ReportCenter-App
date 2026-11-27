using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using ReportCenter.Web.Models.Settings;
using ReportCenter.Web.Pages.Account;
using ReportCenter.Web.Services;

namespace ReportCenter.Tests;

/// <summary>登入頁改用 PKPortal 統一登入頁：導向網址組法、from=central 防循環、緊急開關</summary>
public class LoginModelTests
{
    private const string Central = "https://portal.prokits.com.tw/login.html";
    private const string Origin = "https://reporthub.prokits.com.tw";

    private static LoginModel CreateModel(bool fallback = false, ClaimsPrincipal? user = null)
    {
        var auth = new DataHubAuthSettings
        {
            CentralLoginUrl = Central,
            SiteOrigin = Origin,
            LocalLoginFallback = fallback,
        };
        var http = new DefaultHttpContext { User = user ?? new ClaimsPrincipal(new ClaimsIdentity()) };
        // Host header 是攻擊者可控的，組 returnUrl 時不可使用
        http.Request.Host = new HostString("evil.example.com");
        var model = new LoginModel(
            Substitute.For<IDataHubTokenValidator>(),
            Options.Create(auth),
            Options.Create(new SiteSettings()),
            TimeProvider.System,
            NullLogger<LoginModel>.Instance)
        {
            PageContext = new PageContext { HttpContext = http },
        };
        model.Url = new UrlHelper(new ActionContext(http, new RouteData(), new ActionDescriptor()));
        return model;
    }

    [Fact]
    public void 組統一登入頁網址_returnUrl是本站絕對網址並帶from_central()
    {
        var url = LoginModel.BuildCentralLoginUrl(Central, Origin + "/", "/Favorites?tab=1");

        Assert.Equal(
            Central + "?returnUrl=" + Uri.EscapeDataString(Origin + "/Account/Login?returnUrl=%2FFavorites%3Ftab%3D1&from=central"),
            url);
    }

    [Fact]
    public void 組統一登入頁網址_統一登入頁已有查詢字串時用and接上()
    {
        var url = LoginModel.BuildCentralLoginUrl(Central + "?lang=zh", Origin, "/");

        Assert.StartsWith(Central + "?lang=zh&returnUrl=", url);
    }

    [Theory]
    [InlineData(false, false, RefreshFailureAction.RedirectToCentral)]
    [InlineData(false, true, RefreshFailureAction.ShowCentralError)]
    [InlineData(true, false, RefreshFailureAction.ShowLocalForm)]
    [InlineData(true, true, RefreshFailureAction.ShowLocalForm)]
    public void Refresh失敗的處理方式(bool fallback, bool fromCentral, RefreshFailureAction expected)
    {
        Assert.Equal(expected, LoginModel.DecideRefreshFailure(fallback, fromCentral));
    }

    [Fact]
    public void 未登入_導向統一登入頁_origin取自設定不取Host()
    {
        var model = CreateModel();

        model.OnGet("/Favorites");

        Assert.Equal(RefreshFailureAction.RedirectToCentral, model.OnRefreshFailure);
        Assert.Equal(LoginModel.BuildCentralLoginUrl(Central, Origin, "/Favorites"), model.CentralLoginRedirectUrl);
        Assert.DoesNotContain("evil.example.com", model.CentralLoginRedirectUrl);
    }

    [Fact]
    public void 從統一登入頁回來_不再導回去避免無限循環()
    {
        var model = CreateModel();

        model.OnGet("/Favorites", from: "central");

        Assert.Equal(RefreshFailureAction.ShowCentralError, model.OnRefreshFailure);
        Assert.Null(model.CentralLoginRedirectUrl);
        Assert.Equal("/Account/Login?returnUrl=%2FFavorites", model.ReloginUrl);
    }

    [Fact]
    public void 緊急開關開啟_顯示本站表單不導向統一登入頁()
    {
        var model = CreateModel(fallback: true);

        model.OnGet("/Favorites");

        Assert.Equal(RefreshFailureAction.ShowLocalForm, model.OnRefreshFailure);
        Assert.Null(model.CentralLoginRedirectUrl);
    }

    [Theory]
    [InlineData("https://evil.example.com/")]
    [InlineData("//evil.example.com/")]
    [InlineData("/Account/Logout")]
    [InlineData(null)]
    public void returnUrl只接受站內相對路徑(string? returnUrl)
    {
        var model = CreateModel();

        model.OnGet(returnUrl);

        Assert.Equal("/", model.ReturnUrl);
        Assert.Equal(LoginModel.BuildCentralLoginUrl(Central, Origin, "/"), model.CentralLoginRedirectUrl);
    }

    [Fact]
    public void 已登入_直接導回原頁()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "10308")], "Cookies"));
        var model = CreateModel(user: user);

        var result = model.OnGet("/Favorites", from: "central");

        Assert.Equal("/Favorites", Assert.IsType<LocalRedirectResult>(result).Url);
    }

    [Theory]
    [InlineData(false, Central, Origin, true)]
    [InlineData(false, "", Origin, false)]
    [InlineData(false, "http://portal.prokits.com.tw/login.html", Origin, false)]
    [InlineData(false, Central, "", false)]
    [InlineData(false, Central, "https://reporthub.prokits.com.tw/sub", false)]
    [InlineData(false, Central, "http://reporthub.prokits.com.tw", false)]
    [InlineData(true, "", "", true)]
    public void 啟動檢查_使用統一登入頁時網址必須正確(bool fallback, string central, string origin, bool valid)
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var settings = new DataHubAuthSettings
        {
            ApiBaseUrl = "https://datahubapi.prokits.com.tw/api",
            PublicKeyPem = rsa.ExportSubjectPublicKeyInfoPem(),
            SessionApiKey = "key",
            CentralLoginUrl = central,
            SiteOrigin = origin,
            LocalLoginFallback = fallback,
        };

        Assert.Equal(valid, settings.IsValidForProduction());
    }
}

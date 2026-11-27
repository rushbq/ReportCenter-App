using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ReportCenter.Web.Models.Settings;
using ReportCenter.Web.Services;

namespace ReportCenter.Tests;

/// <summary>登入 JWT 驗證：必須是本站的 aud，且必須帶 sid</summary>
public class DataHubTokenValidatorTests : IDisposable
{
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly DataHubTokenValidator _validator;

    public DataHubTokenValidatorTests()
    {
        var settings = new DataHubAuthSettings
        {
            Issuer = "DataHubApi",
            Audience = "ReportCenter",
            PublicKeyPem = _rsa.ExportSubjectPublicKeyInfoPem(),
        };
        _validator = new DataHubTokenValidator(Options.Create(settings), NullLogger<DataHubTokenValidator>.Instance);
    }

    public void Dispose() => _rsa.Dispose();

    private string CreateToken(string audience = "ReportCenter", string? sid = "sid-1", string name = "PROKITS\\10308")
    {
        var claims = new Dictionary<string, object> { [JwtRegisteredClaimNames.Name] = name };
        if (sid != null) claims["sid"] = sid;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "DataHubApi",
            Audience = audience,
            Claims = claims,
            Expires = DateTime.UtcNow.AddMinutes(15),
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(_rsa), SecurityAlgorithms.RsaSha256),
        });
    }

    [Fact]
    public async Task 有效Token_回傳工號與sid()
    {
        var info = await _validator.ValidateAsync(CreateToken());

        Assert.Equal(new DataHubTokenInfo("10308", "sid-1"), info);
    }

    [Fact]
    public async Task 沒有sid_拒絕()
    {
        Assert.Null(await _validator.ValidateAsync(CreateToken(sid: null)));
    }

    [Fact]
    public async Task 發給其他站台的Token_拒絕()
    {
        Assert.Null(await _validator.ValidateAsync(CreateToken(audience: "PKPortal")));
    }
}

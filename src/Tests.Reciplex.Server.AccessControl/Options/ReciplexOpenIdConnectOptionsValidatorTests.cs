using Microsoft.Extensions.Options;
using Reciplex.Server.AccessControl.Options;

namespace Tests.Reciplex.Server.AccessControl.Options;

public sealed class ReciplexOpenIdConnectOptionsValidatorTests
{
    private readonly ReciplexOpenIdConnectOptionsValidator _validator = new();

    [Fact]
    public void Validate_MissingAudienceWhenEnabled_Fails()
    {
        ReciplexOpenIdConnectOptions options = CreateOptions();
        options.Audience = "  ";

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_HttpsAuthorityAndOverride_Succeeds()
    {
        ReciplexOpenIdConnectOptions options = CreateOptions();
        options.BackChannelHostOverride = "https://pocketid.internal:8443/";

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_HttpsToHttpDowngradeWithOptIn_Succeeds()
    {
        ReciplexOpenIdConnectOptions options = CreateOptions();

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_HttpsToHttpDowngradeWithoutOptIn_Fails()
    {
        ReciplexOpenIdConnectOptions options = CreateOptions();
        options.InsecureDisableHttps = false;

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_HttpAuthorityWithoutOptIn_Fails()
    {
        ReciplexOpenIdConnectOptions options = CreateOptions();
        options.Authority = "http://idp.example.com";
        options.BackChannelHostOverride = "";
        options.InsecureDisableHttps = false;

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_HttpAuthorityWithOptIn_Succeeds()
    {
        ReciplexOpenIdConnectOptions options = new()
        {
            Enable = true,
            Authority = "http://localhost:1411/",
            Audience = "https://reciplex.example.com/api/v1/mcp",
            InsecureDisableHttps = true,
        };

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_AuthorityWithPath_Succeeds()
    {
        ReciplexOpenIdConnectOptions options = CreateOptions();
        options.Authority = "https://idp.example.com/tenant";

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("idp.example.com")]
    [InlineData("ftp://idp.example.com")]
    [InlineData("https://user:pass@idp.example.com")]
    [InlineData("https://idp.example.com?query=1")]
    [InlineData("https://idp.example.com#fragment")]
    [InlineData("https://*.example.com")]
    [InlineData(" https://idp.example.com")]
    public void Validate_InvalidAuthority_Fails(string authority)
    {
        ReciplexOpenIdConnectOptions options = CreateOptions();
        options.Authority = authority;

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData("pocketid:1411")]
    [InlineData("ftp://pocketid:1411")]
    [InlineData("http://user:pass@pocketid:1411")]
    [InlineData("http://pocketid:1411/prefix")]
    [InlineData("http://pocketid:1411/?query=1")]
    [InlineData("http://pocketid:1411#fragment")]
    [InlineData("http://*.internal:1411")]
    [InlineData(" http://pocketid:1411")]
    public void Validate_InvalidOverride_Fails(string backChannelHostOverride)
    {
        ReciplexOpenIdConnectOptions options = CreateOptions();
        options.BackChannelHostOverride = backChannelHostOverride;

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_CertificateBypassWithoutDowngradeOptIn_Fails()
    {
        ReciplexOpenIdConnectOptions options = CreateOptions();
        options.InsecureDisableHttps = false;
        options.InsecureAcceptAnyServerCertificate = true;

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_DisabledWithInvalidValues_Succeeds()
    {
        ReciplexOpenIdConnectOptions options = new()
        {
            Enable = false,
            Authority = "not a uri",
            Audience = "",
            BackChannelHostOverride = "http://pocketid:1411/prefix",
            InsecureDisableHttps = false,
        };

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Succeeded);
    }

    private ValidateOptionsResult Validate(ReciplexOpenIdConnectOptions options)
    {
        return _validator.Validate(Microsoft.Extensions.Options.Options.DefaultName, options);
    }

    private static ReciplexOpenIdConnectOptions CreateOptions()
    {
        return new ReciplexOpenIdConnectOptions
        {
            Enable = true,
            Authority = "https://idp.example.com",
            Audience = "https://reciplex.example.com/api/v1/mcp",
            BackChannelHostOverride = "http://pocketid:1411",
            InsecureDisableHttps = true,
        };
    }
}

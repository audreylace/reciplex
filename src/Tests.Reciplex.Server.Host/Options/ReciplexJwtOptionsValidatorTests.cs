using Microsoft.Extensions.Options;
using Reciplex.Server.Host.Options;

namespace Tests.Reciplex.Server.Host.Options;

public sealed class ReciplexJwtOptionsValidatorTests
{
    private readonly ReciplexJwtOptionsValidator _validator = new();

    [Fact]
    public void Validate_AcceptsDefaultsWhenEnabled()
    {
        ReciplexJwtOptions options = CreateOptions();

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_RejectsMissingAudienceWhenEnabled()
    {
        ReciplexJwtOptions options = CreateOptions();
        options.Audience = "  ";

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(301)]
    public void Validate_RejectsOutOfRangeClockSkew(int clockSkewSeconds)
    {
        ReciplexJwtOptions options = CreateOptions();
        options.ClockSkewSeconds = clockSkewSeconds;

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Theory]
    [InlineData("HS256")]
    [InlineData("none")]
    [InlineData("rs256")]
    [InlineData("")]
    public void Validate_RejectsUnsupportedAlgorithm(string algorithm)
    {
        ReciplexJwtOptions options = CreateOptions();
        options.AllowedAlgorithms = [algorithm];

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_RejectsEmptyAlgorithmList()
    {
        ReciplexJwtOptions options = CreateOptions();
        options.AllowedAlgorithms = [];

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_AcceptsNarrowedAsymmetricAlgorithmList()
    {
        ReciplexJwtOptions options = CreateOptions();
        options.AllowedAlgorithms = ["RS256", "ES256"];

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_SkipsValidationWhenDisabled()
    {
        ReciplexJwtOptions options = new()
        {
            Enable = false,
            Audience = "",
            ClockSkewSeconds = -1,
            AllowedAlgorithms = ["HS256"],
        };

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Succeeded);
    }

    private ValidateOptionsResult Validate(ReciplexJwtOptions options)
    {
        return _validator.Validate(Microsoft.Extensions.Options.Options.DefaultName, options);
    }

    private static ReciplexJwtOptions CreateOptions()
    {
        return new ReciplexJwtOptions { Enable = true, Audience = "reciplex-api" };
    }
}

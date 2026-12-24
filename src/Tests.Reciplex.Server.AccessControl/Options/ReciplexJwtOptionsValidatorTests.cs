using Microsoft.Extensions.Options;
using Reciplex.Server.AccessControl.Options;

namespace Tests.Reciplex.Server.AccessControl.Options;

public sealed class ReciplexJwtOptionsValidatorTests
{
    private readonly ReciplexJwtOptionsValidator _validator = new();

    [Fact]
    public void Validate_EnabledDefaults_Succeeds()
    {
        ReciplexJwtOptions options = CreateOptions();

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(301)]
    public void Validate_OutOfRangeClockSkew_Fails(int clockSkewSeconds)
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
    public void Validate_UnsupportedAlgorithm_Fails(string algorithm)
    {
        ReciplexJwtOptions options = CreateOptions();
        options.AllowedAlgorithms = [algorithm];

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_EmptyAlgorithmList_Fails()
    {
        ReciplexJwtOptions options = CreateOptions();
        options.AllowedAlgorithms = [];

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_NarrowedAsymmetricAlgorithms_Succeeds()
    {
        ReciplexJwtOptions options = CreateOptions();
        options.AllowedAlgorithms = ["RS256", "ES256"];

        ValidateOptionsResult result = Validate(options);

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_DisabledWithInvalidValues_Succeeds()
    {
        ReciplexJwtOptions options = new()
        {
            Enable = false,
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
        return new ReciplexJwtOptions { Enable = true };
    }
}

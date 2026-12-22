using Microsoft.Extensions.Primitives;
using Reciplex.Server.Mcp;

namespace Tests.Reciplex.Server.Mcp;

public sealed class StringValuesExtensionsTests
{
    [Fact]
    public void TryGetSingleHeaderValue_SingleValue_ReturnsTrue()
    {
        StringValues values = new("value");

        bool result = values.TryGetSingleHeaderValue(out string value);

        Assert.True(result);
        Assert.Equal("value", value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryGetSingleHeaderValue_SingleBlankValue_ReturnsFalse(string? input)
    {
        StringValues values = new(input);

        bool result = values.TryGetSingleHeaderValue(out string value);

        Assert.False(result);
        Assert.Equal("", value);
    }

    [Fact]
    public void TryGetSingleHeaderValue_NoValues_ReturnsFalse()
    {
        StringValues values = StringValues.Empty;

        bool result = values.TryGetSingleHeaderValue(out string value);

        Assert.False(result);
        Assert.Equal("", value);
    }

    [Fact]
    public void TryGetSingleHeaderValue_MultipleValues_ReturnsFalse()
    {
        StringValues values = new(["one", "two"]);

        bool result = values.TryGetSingleHeaderValue(out string value);

        Assert.False(result);
        Assert.Equal("", value);
    }
}

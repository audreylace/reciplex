using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;
using Reciplex.Server.Mcp.Models;

namespace Tests.Reciplex.Server.Mcp.Models;

public sealed class ToolDescriptorResponseTests
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    [Fact]
    public void Serialize_NullOptionalProperties_OmitsThem()
    {
        ToolDescriptorResponse descriptor = new()
        {
            Name = "test_tool",
            Category = "books",
            InputSchema = JsonSerializer.SerializeToElement(new { type = "object" }),
        };

        JsonElement serialized = JsonSerializer.SerializeToElement(descriptor, SerializerOptions);

        Assert.Equal(
            ["category", "inputSchema", "name"],
            serialized.EnumerateObject().Select(property => property.Name).Order().ToArray()
        );
    }

    [Fact]
    public void Serialize_NonNullOptionalProperties_IncludesThem()
    {
        ToolDescriptorResponse descriptor = new()
        {
            Name = "test_tool",
            Category = "books",
            Title = "Test tool",
            Description = "A test tool.",
            InputSchema = JsonSerializer.SerializeToElement(new { type = "object" }),
            OutputSchema = JsonSerializer.SerializeToElement(new { type = "string" }),
            Annotations = new ToolAnnotations { ReadOnlyHint = true },
        };

        JsonElement serialized = JsonSerializer.SerializeToElement(descriptor);

        Assert.Equal("Test tool", serialized.GetProperty("title").GetString());
        Assert.Equal("A test tool.", serialized.GetProperty("description").GetString());
        Assert.Equal(
            "string",
            serialized.GetProperty("outputSchema").GetProperty("type").GetString()
        );
        Assert.True(serialized.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
    }
}

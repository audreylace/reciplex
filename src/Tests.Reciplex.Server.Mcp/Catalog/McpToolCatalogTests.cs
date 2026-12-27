using System.Text.Json;
using FakeItEasy;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Tools;

namespace Tests.Reciplex.Server.Mcp.Catalog;

public sealed class McpToolCatalogTests
{
    [Fact]
    public async Task TryGetEntry_GatewayToolNames_ReturnsFalse()
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<ScopeTestTools>()
        );
        McpToolCatalog catalog = host.Services.GetRequiredService<McpToolCatalog>();

        string[] gatewayNames = [.. catalog.GatewayTools.Select(tool => tool.ProtocolTool.Name)];
        Assert.Equal(
            [
                GatewayTools.ToolNames.GetTool,
                GatewayTools.ToolNames.InvokeTool,
                GatewayTools.ToolNames.ListTools,
                GatewayTools.ToolNames.SearchTools,
            ],
            gatewayNames
        );
        foreach (string gatewayName in gatewayNames)
        {
            Assert.False(catalog.TryGetEntry(gatewayName, out _));
        }
    }

    [Fact]
    public void Constructor_MissingCategory_ThrowsValidationException()
    {
        McpServerTool tool = CreateWorkflowTool(
            "no_category",
            metadata: [new RequireMcpScopeAttribute(Scopes.BooksRead)]
        );

        ValidationException exception = Assert.Throws<ValidationException>(() =>
            CreateCatalog(tool)
        );

        AssertValidationError(
            exception,
            "MCP workflow tool 'no_category' must declare exactly one [McpToolCategory] attribute."
        );
    }

    [Fact]
    public void Constructor_MultipleCategoryAttributes_ThrowsValidationException()
    {
        McpServerTool tool = CreateWorkflowTool(
            "two_categories",
            metadata:
            [
                new McpToolCategoryAttribute { Category = McpToolCategories.Books },
                new McpToolCategoryAttribute { Category = McpToolCategories.Recipes },
                new RequireMcpScopeAttribute(Scopes.BooksRead),
            ]
        );

        ValidationException exception = Assert.Throws<ValidationException>(() =>
            CreateCatalog(tool)
        );

        AssertValidationError(
            exception,
            "MCP workflow tool 'two_categories' must declare exactly one [McpToolCategory] attribute."
        );
    }

    [Fact]
    public void Constructor_UnknownCategory_ThrowsValidationException()
    {
        McpServerTool tool = CreateWorkflowTool(
            "unknown_category",
            metadata:
            [
                new McpToolCategoryAttribute { Category = "not-a-category" },
                new RequireMcpScopeAttribute(Scopes.BooksRead),
            ]
        );

        ValidationException exception = Assert.Throws<ValidationException>(() =>
            CreateCatalog(tool)
        );

        AssertValidationError(
            exception,
            "MCP workflow tool 'unknown_category' has unknown category 'not-a-category'."
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_MissingDescription_ThrowsValidationException(string? description)
    {
        McpServerTool tool = CreateWorkflowTool(
            "no_description",
            description: description,
            metadata:
            [
                new McpToolCategoryAttribute { Category = McpToolCategories.Books },
                new RequireMcpScopeAttribute(Scopes.BooksRead),
            ]
        );

        ValidationException exception = Assert.Throws<ValidationException>(() =>
            CreateCatalog(tool)
        );

        AssertValidationError(
            exception,
            "MCP workflow tool 'no_description' must declare a non-empty [Description]."
        );
    }

    [Fact]
    public void Constructor_MissingScope_ThrowsValidationException()
    {
        McpServerTool tool = CreateWorkflowTool(
            "no_scope",
            metadata: [new McpToolCategoryAttribute { Category = McpToolCategories.Books }]
        );

        ValidationException exception = Assert.Throws<ValidationException>(() =>
            CreateCatalog(tool)
        );

        AssertValidationError(
            exception,
            "MCP workflow tool 'no_scope' must declare [RequireMcpScope]."
        );
    }

    [Fact]
    public void Constructor_AllowAnonymousMetadata_ThrowsValidationException()
    {
        McpServerTool tool = CreateWorkflowTool(
            "anonymous_tool",
            metadata:
            [
                new McpToolCategoryAttribute { Category = McpToolCategories.Books },
                new RequireMcpScopeAttribute(Scopes.BooksRead),
                new AllowAnonymousAttribute(),
            ]
        );

        ValidationException exception = Assert.Throws<ValidationException>(() =>
            CreateCatalog(tool)
        );

        AssertValidationError(
            exception,
            "MCP workflow tool 'anonymous_tool' must not declare [AllowAnonymous]."
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_EmptyToolName_ThrowsInvalidOperationException(string name)
    {
        McpServerTool tool = new StubTool(new Tool { Name = name, Description = "Invalid." }, []);

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            CreateCatalog(tool)
        );

        Assert.Equal("Registered MCP tool has an empty name.", exception.Message);
    }

    [Fact]
    public void Constructor_DuplicateGatewayNames_ThrowsInvalidOperationException()
    {
        McpServerTool first = CreateGatewayTool("duplicate_gateway");
        McpServerTool second = CreateGatewayTool("duplicate_gateway");

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            CreateCatalog(first, second)
        );

        Assert.Equal("Duplicate MCP gateway tool name 'duplicate_gateway'.", exception.Message);
    }

    [Fact]
    public void Constructor_WorkflowThenGatewayNameCollision_ThrowsInvalidOperationException()
    {
        McpServerTool workflow = CreateWorkflowTool("colliding_tool");
        McpServerTool gateway = CreateGatewayTool("colliding_tool");

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            CreateCatalog(workflow, gateway)
        );

        Assert.Equal(
            "MCP workflow tool 'colliding_tool' collides with a gateway tool name.",
            exception.Message
        );
    }

    [Fact]
    public void Constructor_DuplicateWorkflowNames_ThrowsInvalidOperationException()
    {
        McpServerTool first = CreateWorkflowTool("duplicate_tool");
        McpServerTool second = CreateWorkflowTool("duplicate_tool");

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() =>
            CreateCatalog(first, second)
        );

        Assert.Equal("Duplicate MCP tool name 'duplicate_tool'.", exception.Message);
    }

    private static McpToolCatalog CreateCatalog(params McpServerTool[] tools) =>
        new(tools, A.Fake<IAuthorizationService>(), A.Fake<IAuthorizationPolicyProvider>());

    private static StubTool CreateWorkflowTool(
        string name,
        string? description = "A workflow tool.",
        IReadOnlyList<object>? metadata = null
    )
    {
        object[] toolMetadata =
        [
            new McpToolCategoryAttribute { Category = McpToolCategories.Books },
            new RequireMcpScopeAttribute(Scopes.BooksRead),
        ];
        return new StubTool(
            new Tool { Name = name, Description = description },
            metadata ?? toolMetadata
        );
    }

    private static StubTool CreateGatewayTool(string name) =>
        new StubTool(
            new Tool { Name = name, Description = "A gateway tool." },
            [new McpGatewayToolAttribute()]
        );

    private static void AssertValidationError(
        ValidationException exception,
        string expectedErrorMessage
    )
    {
        var error = Assert.Single(exception.Errors);
        Assert.Equal(expectedErrorMessage, error.ErrorMessage);
    }

    private sealed class StubTool(Tool protocolTool, IReadOnlyList<object> metadata) : McpServerTool
    {
        public override Tool ProtocolTool { get; } = protocolTool;

        public override IReadOnlyList<object> Metadata { get; } = metadata;

        public override ValueTask<CallToolResult> InvokeAsync(
            RequestContext<CallToolRequestParams> request,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }
}

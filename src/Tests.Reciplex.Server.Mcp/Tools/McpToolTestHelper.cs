using System.Text.Json;
using System.Text.Json.Nodes;
using FakeItEasy;
using FluentValidation.Results;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Database.RecipesDomain;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Tools;
using Reciplex.Server.SearchExporter;

namespace Tests.Reciplex.Server.Mcp.Tools;

internal static class McpToolTestHelper
{
    public const string Authority = "https://issuer.test";

    public static Task<CallToolResult> InvokeWorkflowToolAsync(
        McpTestClient client,
        string toolName,
        Dictionary<string, object?> arguments
    ) =>
        CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?> { ["name"] = toolName, ["arguments"] = arguments }
        );

    public static async Task<CallToolResult> CallGatewayAsync(
        McpTestClient client,
        string name,
        IReadOnlyDictionary<string, object?>? arguments = null,
        CancellationToken cancellationToken = default
    )
    {
        CallToolRequestParams parameters = new()
        {
            Name = name,
            Arguments = ToArguments(arguments),
        };
        return await client.Client.CallToolAsync(parameters, cancellationToken);
    }

    public static async Task<CallToolResult> CallToolAsync(
        string[] scopes,
        string toolName,
        object? arguments = null,
        IUsersService? usersService = null,
        IRecipeBooksService? recipeBooksService = null,
        IRecipesService? recipesService = null,
        ISearchIndexFacade? searchIndexFacade = null,
        bool trustForwardedHeaders = false,
        string subject = "alice"
    )
    {
        await using McpTestHost host = await McpTestHost.StartAsync(
            scopes: scopes,
            usersService: usersService ?? CreateAliceUsersService(),
            recipeBooksService: recipeBooksService,
            recipesService: recipesService,
            searchIndexFacade: searchIndexFacade,
            trustForwardedHeaders: trustForwardedHeaders
        );
        await using McpTestClient client = await host.ConnectAsync(
            subject: subject,
            configureClient: trustForwardedHeaders
                ? static httpClient =>
                {
                    httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                        "X-Forwarded-Proto",
                        "https"
                    );
                    httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                        "X-Forwarded-Host",
                        "recipes.example"
                    );
                    httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                        "X-Forwarded-For",
                        "203.0.113.10"
                    );
                }
                : null
        );
        return await InvokeWorkflowToolAsync(client, toolName, ToObjectArguments(arguments));
    }

    public static Task<CallToolResult> InvokeTargetAsync(
        McpTestClient client,
        string targetName,
        Dictionary<string, object?> targetArguments,
        CancellationToken cancellationToken = default
    ) =>
        CallGatewayAsync(
            client,
            GatewayTools.ToolNames.InvokeTool,
            new Dictionary<string, object?>
            {
                ["name"] = targetName,
                ["arguments"] = targetArguments,
            },
            cancellationToken
        );

    public static Task<McpTestHost> StartPagingHostAsync() =>
        McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<PagingTestTools>()
        );

    public static Task<McpTestHost> StartScopeHostAsync(string[] scopes) =>
        McpTestHost.StartAsync(
            scopes: scopes,
            configureMcp: mcp => mcp.WithTools<ScopeTestTools>()
        );

    public static Task<McpTestHost> StartBehaviorHostAsync() =>
        McpTestHost.StartAsync(
            scopes: [Scopes.BooksRead],
            configureMcp: mcp => mcp.WithTools<GatewayBehaviorTestTools>()
        );

    public static IUsersService CreateAliceUsersService()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(
                Task.FromResult(
                    new List<UserDao>
                    {
                        new()
                        {
                            Id = 1,
                            DisplayName = "Alice",
                            ConcurrencyTag = "v1",
                        },
                    }
                )
            );
        return usersService;
    }

    public static IUsersService CreateExplicitAccountUsersService(
        long accountId = 2,
        string displayName = "Alice Work"
    )
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<SuccessResult<UserDao>, UserNotFoundResult, ForbiddenResult> allowed =
            new SuccessResult<UserDao>(
                new()
                {
                    Id = accountId,
                    DisplayName = displayName,
                    ConcurrencyTag = "v2",
                }
            );
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(
                    Authority,
                    "alice",
                    accountId,
                    A<CancellationToken>._
                )
            )
            .Returns(Task.FromResult(allowed));
        return usersService;
    }

    public static IUsersService CreateValidatingUsersService(out Func<CreateUserArgs?> getCaptured)
    {
        IUsersService usersService = A.Fake<IUsersService>();
        CreateUserArgs? capturedArgs = null;
        DatabaseResultVariant<SuccessResult<UserDao>, ValidationFailureResult> created =
            new SuccessResult<UserDao>(
                new()
                {
                    Id = 7,
                    DisplayName = "Alice",
                    ConcurrencyTag = "v1",
                }
            );
        A.CallTo(() => usersService.CreateUserAsync(A<CreateUserArgs>._, A<CancellationToken>._))
            .ReturnsLazily(call =>
            {
                CreateUserArgs captured = call.GetArgument<CreateUserArgs>(0)!;
                capturedArgs = captured;
                ValidationResult validation = new CreateUserArgsValidator().Validate(captured);
                return Task.FromResult<
                    DatabaseResultVariant<SuccessResult<UserDao>, ValidationFailureResult>
                >(
                    validation.IsValid
                        ? created
                        : new ValidationFailureResult(validation.ToDictionary())
                );
            });
        getCaptured = () => capturedArgs;
        return usersService;
    }

    public static JsonElement GetStructured(CallToolResult result)
    {
        Assert.NotNull(result.StructuredContent);
        return result.StructuredContent.Value;
    }

    public static void AssertError(CallToolResult result, string expectedCode)
    {
        Assert.True(result.IsError);
        JsonElement structured = GetStructured(result);
        JsonElement error = structured.GetProperty("error");
        Assert.Equal(expectedCode, error.GetProperty("code").GetString());
        TextContentBlock textBlock = Assert.IsType<TextContentBlock>(Assert.Single(result.Content));
        Assert.Equal(structured.GetRawText(), textBlock.Text);
    }

    public static JsonElement GetErrorDetails(CallToolResult result)
    {
        Assert.True(result.IsError);
        return GetStructured(result).GetProperty("error").GetProperty("details");
    }

    public static string[] ErrorEnvelopeShape(CallToolResult result)
    {
        JsonElement error = GetStructured(result).GetProperty("error");
        return error
            .EnumerateObject()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    public static string[] ItemNames(JsonElement structured) =>
        structured
            .GetProperty("items")
            .EnumerateArray()
            .Select(item => item.GetProperty("name").GetString()!)
            .ToArray();

    public static void AssertJsonEqual(JsonElement expected, JsonElement actual)
    {
        JsonNode? expectedNode = JsonNode.Parse(expected.GetRawText());
        JsonNode? actualNode = JsonNode.Parse(actual.GetRawText());
        Assert.True(
            JsonNode.DeepEquals(expectedNode, actualNode),
            $"Expected {expectedNode?.ToJsonString()} but got {actualNode?.ToJsonString()}."
        );
    }

    private static Dictionary<string, JsonElement> ToArguments(object? arguments)
    {
        if (arguments is null)
        {
            return new Dictionary<string, JsonElement>();
        }

        JsonElement serialized = JsonSerializer.SerializeToElement(arguments);
        return serialized.Deserialize<Dictionary<string, JsonElement>>()!;
    }

    private static Dictionary<string, object?> ToObjectArguments(object? arguments)
    {
        if (arguments is null)
        {
            return new Dictionary<string, object?>();
        }

        JsonElement serialized = JsonSerializer.SerializeToElement(arguments);
        return serialized.Deserialize<Dictionary<string, object?>>()!;
    }
}

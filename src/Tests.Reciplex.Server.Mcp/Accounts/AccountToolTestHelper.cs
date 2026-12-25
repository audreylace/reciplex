using System.Text.Json;
using FakeItEasy;
using FluentValidation.Results;
using ModelContextProtocol.Protocol;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Tools;

namespace Tests.Reciplex.Server.Mcp.Accounts;

internal static class AccountToolTestHelper
{
    public const string Authority = "https://issuer.test";

    public static Task<CallToolResult> InvokeAccountToolAsync(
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
        IReadOnlyDictionary<string, object?>? arguments = null
    )
    {
        CallToolRequestParams parameters = new()
        {
            Name = name,
            Arguments = ToArguments(arguments),
        };
        return await client.Client.CallToolAsync(parameters);
    }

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

    private static Dictionary<string, JsonElement> ToArguments(
        IReadOnlyDictionary<string, object?>? arguments
    )
    {
        if (arguments is null || arguments.Count == 0)
        {
            return new Dictionary<string, JsonElement>();
        }

        JsonElement serialized = JsonSerializer.SerializeToElement(arguments);
        return serialized.Deserialize<Dictionary<string, JsonElement>>()!;
    }
}

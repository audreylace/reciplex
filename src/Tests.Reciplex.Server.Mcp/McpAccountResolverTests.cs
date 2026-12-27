using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using FakeItEasy;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;
using Reciplex.Server.Mcp;
using Reciplex.Server.Mcp.Errors;
using static Tests.Reciplex.Server.Mcp.Tools.McpToolTestHelper;

namespace Tests.Reciplex.Server.Mcp;

public sealed class McpAccountResolverTests
{
    private static readonly ClaimsPrincipal Alice = new(
        new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Iss, Authority),
                new Claim(JwtRegisteredClaimNames.Sub, "alice"),
            ],
            "test"
        )
    );

    [Fact]
    public async Task ResolveAsync_ExplicitAccount_ReturnsAuthorizedAccountWithoutListing()
    {
        IUsersService usersService = CreateExplicitAccountUsersService();
        McpAccountResolver resolver = new(usersService, new TestStringIdProvider());

        McpAccountResolver.ResolvedAccount resolved = await resolver.ResolveAsync(
            Alice,
            "key-2",
            CancellationToken.None
        );

        Assert.Equal(2, resolved.UserId);
        Assert.Equal("key-2", resolved.AccountKey);
        Assert.Equal("Alice Work", resolved.DisplayName);
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData("not-a-key")]
    [InlineData("key--1")]
    public async Task ResolveAsync_InvalidExplicitAccountKey_ThrowsNotFound(string account)
    {
        IUsersService usersService = A.Fake<IUsersService>();
        McpAccountResolver resolver = new(usersService, new TestStringIdProvider());

        McpToolException exception = await Assert.ThrowsAsync<McpToolException>(() =>
            resolver.ResolveAsync(Alice, account, CancellationToken.None)
        );

        Assert.Equal(McpToolException.NotFoundCode, exception.Code);
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(
                    A<string>._,
                    A<string>._,
                    A<long>._,
                    A<CancellationToken>._
                )
            )
            .MustNotHaveHappened();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResolveAsync_ExplicitAccountNotAccessible_ThrowsNotFound(
        bool notFoundInsteadOfForbidden
    )
    {
        IUsersService usersService = A.Fake<IUsersService>();
        DatabaseResultVariant<SuccessResult<UserDao>, UserNotFoundResult, ForbiddenResult> result =
            notFoundInsteadOfForbidden ? new UserNotFoundResult(99) : new ForbiddenResult();
        A.CallTo(() =>
                usersService.CheckAuthorizationAsync(Authority, "alice", 99, A<CancellationToken>._)
            )
            .Returns(Task.FromResult(result));
        McpAccountResolver resolver = new(usersService, new TestStringIdProvider());

        McpToolException exception = await Assert.ThrowsAsync<McpToolException>(() =>
            resolver.ResolveAsync(Alice, "key-99", CancellationToken.None)
        );

        Assert.Equal(McpToolException.NotFoundCode, exception.Code);
    }

    [Fact]
    public async Task ResolveAsync_SingleInferredAccount_ReturnsAccount()
    {
        IUsersService usersService = CreateAliceUsersService();
        McpAccountResolver resolver = new(usersService, new TestStringIdProvider());

        McpAccountResolver.ResolvedAccount resolved = await resolver.ResolveAsync(
            Alice,
            null,
            CancellationToken.None
        );

        Assert.Equal(1, resolved.UserId);
        Assert.Equal("key-1", resolved.AccountKey);
        Assert.Equal("Alice", resolved.DisplayName);
    }

    [Fact]
    public async Task ResolveAsync_NoAccounts_ThrowsAccountRequired()
    {
        IUsersService usersService = A.Fake<IUsersService>();
        A.CallTo(() =>
                usersService.GetUsersBySubjectAsync(Authority, "alice", A<CancellationToken>._)
            )
            .Returns(Task.FromResult(new List<UserDao>()));
        McpAccountResolver resolver = new(usersService, new TestStringIdProvider());

        McpToolException exception = await Assert.ThrowsAsync<McpToolException>(() =>
            resolver.ResolveAsync(Alice, null, CancellationToken.None)
        );

        Assert.Equal(McpToolException.AccountRequiredCode, exception.Code);
        Assert.Equal("create_account", exception.Details!["suggestedTool"]!.GetValue<string>());
    }

    [Fact]
    public async Task ResolveAsync_MultipleAccounts_ThrowsAccountAmbiguous()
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
                        new()
                        {
                            Id = 2,
                            DisplayName = "Alice Work",
                            ConcurrencyTag = "v2",
                        },
                    }
                )
            );
        McpAccountResolver resolver = new(usersService, new TestStringIdProvider());

        McpToolException exception = await Assert.ThrowsAsync<McpToolException>(() =>
            resolver.ResolveAsync(Alice, null, CancellationToken.None)
        );

        Assert.Equal(McpToolException.AccountAmbiguousCode, exception.Code);
        JsonElement accounts = JsonSerializer.SerializeToElement(exception.Details!["accounts"]);
        Assert.Equal(2, accounts.GetArrayLength());
        Assert.Equal("key-1", accounts[0].GetProperty("accountKey").GetString());
        Assert.Equal("Alice Work", accounts[1].GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task ResolveAsync_MissingCredentials_ThrowsInvalidOperation()
    {
        McpAccountResolver resolver = new(A.Fake<IUsersService>(), new TestStringIdProvider());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            resolver.ResolveAsync(new ClaimsPrincipal(), null, CancellationToken.None)
        );
    }
}

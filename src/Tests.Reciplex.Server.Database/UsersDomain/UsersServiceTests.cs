using FakeItEasy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Reciplex.Server.Abstractions.ConcurrencyTagProvider;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.Results;
using Reciplex.Server.Database.UsersDomain;

namespace Tests.Reciplex.Server.Database.UsersDomain;

public sealed class UsersServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private ServiceProvider _serviceProvider = null!;
    private UsersService _usersService = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        ServiceCollection services = new();
        services.AddDbContextFactory<ApplicationDbContext>(options =>
            options.UseSqlite(_connection)
        );
        _serviceProvider = services.BuildServiceProvider();
        IDbContextFactory<ApplicationDbContext> dbFactory = _serviceProvider.GetRequiredService<
            IDbContextFactory<ApplicationDbContext>
        >();

        await using (ApplicationDbContext dbContext = await dbFactory.CreateDbContextAsync())
        {
            await dbContext.Database.EnsureCreatedAsync();
        }

        _usersService = new UsersService(
            dbFactory,
            A.Fake<IConcurrencyTagProvider>(),
            A.Fake<IClock>()
        );
    }

    public async Task DisposeAsync()
    {
        await _serviceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task GetUsersBySubjectAsync_MixedUsers_ReturnsActiveMatchingUsersInCreationOrder()
    {
        await using (
            ApplicationDbContext dbContext = await _serviceProvider
                .GetRequiredService<IDbContextFactory<ApplicationDbContext>>()
                .CreateDbContextAsync()
        )
        {
            dbContext.Users.AddRange(
                CreateUser(30, "Third", "https://issuer.test", "alice", isDeleted: false),
                CreateUser(10, "First", "https://issuer.test", "alice", isDeleted: false),
                CreateUser(20, "Deleted", "https://issuer.test", "alice", isDeleted: true),
                CreateUser(5, "Other subject", "https://issuer.test", "bob", isDeleted: false),
                CreateUser(7, "Other authority", "https://other.test", "alice", isDeleted: false),
                CreateUser(40, "Fourth", "https://issuer.test", "alice", isDeleted: false)
            );
            await dbContext.SaveChangesAsync();
        }

        List<UserDao> users = await _usersService.GetUsersBySubjectAsync(
            "https://issuer.test",
            "alice",
            CancellationToken.None
        );

        Assert.Equal([10, 30, 40], users.Select(user => user.Id));
        Assert.Equal(["First", "Third", "Fourth"], users.Select(user => user.DisplayName));
    }

    [Fact]
    public async Task CreateUserAsync_InvalidDisplayName_ReturnsValidationFailure()
    {
        var result = await _usersService.CreateUserAsync(
            new CreateUserArgs
            {
                DisplayName = " ",
                Authority = "https://issuer.test",
                Subject = "alice",
            },
            CancellationToken.None
        );

        ValidationFailureResult failure = Assert.IsType<ValidationFailureResult>(result.Result);
        Assert.Contains("DisplayName", failure.Errors.Keys);
    }

    [Fact]
    public async Task UpdateUserAsync_TooLongDisplayName_ReturnsValidationFailure()
    {
        var result = await _usersService.UpdateUserAsync(
            1,
            "tag-1",
            new UpdateUserArgs
            {
                DisplayName = new string('a', UserDbObject.DisplayNameMaxLength + 1),
            },
            CancellationToken.None
        );

        ValidationFailureResult failure = Assert.IsType<ValidationFailureResult>(result.Result);
        Assert.Contains("DisplayName", failure.Errors.Keys);
    }

    [Fact]
    public async Task QueueUserDeleteAsync_StaleConcurrencyTag_ReturnsConflictWithCurrentTag()
    {
        await AddUserAsync();

        var deleteResult = await _usersService.QueueUserDeleteAsync(
            1,
            "stale-tag",
            CancellationToken.None
        );

        ConflictResult deleteConflict = Assert.IsType<ConflictResult>(deleteResult.Result);
        Assert.Equal("tag-1", deleteConflict.CurrentConcurrencyTag);
    }

    [Fact]
    public async Task UpdateUserAsync_StaleConcurrencyTag_ReturnsConflictWithCurrentTag()
    {
        await AddUserAsync();

        var updateResult = await _usersService.UpdateUserAsync(
            1,
            "stale-tag",
            new UpdateUserArgs { DisplayName = "Updated" },
            CancellationToken.None
        );

        ConflictResult updateConflict = Assert.IsType<ConflictResult>(updateResult.Result);
        Assert.Equal("tag-1", updateConflict.CurrentConcurrencyTag);
    }

    private async Task AddUserAsync()
    {
        await using ApplicationDbContext dbContext = await _serviceProvider
            .GetRequiredService<IDbContextFactory<ApplicationDbContext>>()
            .CreateDbContextAsync();
        dbContext.Users.Add(
            CreateUser(1, "Alice", "https://issuer.test", "alice", isDeleted: false)
        );
        await dbContext.SaveChangesAsync();
    }

    private static UserDbObject CreateUser(
        long id,
        string displayName,
        string authority,
        string subject,
        bool isDeleted
    ) =>
        new()
        {
            Id = id,
            DisplayName = displayName,
            Authority = authority,
            Subject = subject,
            ConcurrencyTag = $"tag-{id}",
            Created = id,
            LastModified = id,
            IsDeleted = isDeleted,
        };
}

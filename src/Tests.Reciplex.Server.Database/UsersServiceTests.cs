using FakeItEasy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Reciplex.Server.Abstractions.ConcurrencyTagProvider;
using Reciplex.Server.Database;
using Reciplex.Server.Database.DbObjects;
using Reciplex.Server.Database.UsersDomain;

namespace Tests.Reciplex.Server.Database;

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
    public async Task GetUsersBySubjectAsyncFiltersIdentityAndReturnsCreationOrder()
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

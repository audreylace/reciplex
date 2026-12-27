using Reciplex.Server.Database.RecipeBooksDomain;
using Reciplex.Server.Mcp.Mappers;

namespace Tests.Reciplex.Server.Mcp.Mappers;

public sealed class McpSharingMapperTests
{
    [Theory]
    [InlineData(RequestAccessToRecipeBookStatus.NoRequestInProgress, "no_request")]
    [InlineData(RequestAccessToRecipeBookStatus.Pending, "pending")]
    [InlineData(RequestAccessToRecipeBookStatus.Approved, "approved")]
    public void MapAccessStatus_Statuses_ReturnsExpectedStatus(
        RequestAccessToRecipeBookStatus status,
        string expectedStatus
    )
    {
        McpSharingMapper mapper = new(new TestStringIdProvider());

        var view = mapper.MapAccessStatus(
            new RecipeBookAccessRequestStatus
            {
                BookId = 10,
                Name = "Book",
                ShortDescription = "Description",
                Status = status,
                MayEditBook = true,
            }
        );

        Assert.Equal("key-10", view.BookKey);
        Assert.Equal("Book", view.Name);
        Assert.Equal("Description", view.ShortDescription);
        Assert.Equal(expectedStatus, view.Status);
        Assert.Equal(
            status == RequestAccessToRecipeBookStatus.Approved ? true : null,
            view.MayEdit
        );
    }

    [Fact]
    public void MapAccessStatus_ApprovedReadOnly_ReturnsMayEditFalse()
    {
        McpSharingMapper mapper = new(new TestStringIdProvider());

        var view = mapper.MapAccessStatus(
            new RecipeBookAccessRequestStatus
            {
                BookId = 10,
                Name = "Book",
                ShortDescription = "Description",
                Status = RequestAccessToRecipeBookStatus.Approved,
                MayEditBook = false,
            }
        );

        Assert.False(view.MayEdit);
    }

    [Theory]
    [InlineData(false, false, false, "pending", false)]
    [InlineData(true, true, true, "approved", true)]
    [InlineData(true, true, false, "approved", false)]
    [InlineData(true, false, false, "denied", false)]
    public void MapAccessEntry_DerivesStatusAndMayEditFromEntry(
        bool reviewed,
        bool mayView,
        bool mayEdit,
        string expectedStatus,
        bool expectedMayEdit
    )
    {
        McpSharingMapper mapper = new(new TestStringIdProvider());
        RecipeBookUserPermissionsDao entry = new()
        {
            Id = 101,
            UserId = 21,
            BookId = 10,
            UserDisplayName = "Bob",
            Reviewed = reviewed,
            MayViewBook = mayView,
            MayEditBook = mayEdit,
            Created = 1_700_000_000,
            ConcurrencyTag = "entry-tag",
        };

        var mapped = mapper.MapAccessEntry(entry);

        Assert.Equal("key-21", mapped.CollaboratorKey);
        Assert.Equal("Bob", mapped.DisplayName);
        Assert.Equal(expectedStatus, mapped.Status);
        Assert.Equal(expectedMayEdit, mapped.MayEdit);
    }
}

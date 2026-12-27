using System.Reflection;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Authorization;
using Reciplex.Server.Mcp.Catalog;
using Reciplex.Server.Mcp.Tools;

namespace Tests.Reciplex.Server.Mcp.Catalog;

public sealed class ProductionToolMetadataTests
{
    public static TheoryData<Type, string, string[], string> WorkflowTools =>
        new()
        {
            {
                typeof(AccountsTools),
                nameof(AccountsTools.ListMyAccountsAsync),
                [Scopes.UsersRead],
                McpToolCategories.Accounts
            },
            {
                typeof(AccountsTools),
                nameof(AccountsTools.CreateAccountAsync),
                [Scopes.UsersRead, Scopes.UsersWrite],
                McpToolCategories.Accounts
            },
            {
                typeof(AccountsTools),
                nameof(AccountsTools.UpdateAccountAsync),
                [Scopes.UsersRead, Scopes.UsersWrite],
                McpToolCategories.Accounts
            },
            {
                typeof(AccountsTools),
                nameof(AccountsTools.DeleteAccountAsync),
                [Scopes.UsersRead, Scopes.UsersWrite],
                McpToolCategories.Accounts
            },
            {
                typeof(BooksTools),
                nameof(BooksTools.ListBooksAsync),
                [Scopes.BooksRead],
                McpToolCategories.Books
            },
            {
                typeof(BooksTools),
                nameof(BooksTools.GetBookAsync),
                [Scopes.BooksRead],
                McpToolCategories.Books
            },
            {
                typeof(BooksTools),
                nameof(BooksTools.CreateBookAsync),
                [Scopes.BooksRead, Scopes.BooksWrite],
                McpToolCategories.Books
            },
            {
                typeof(BooksTools),
                nameof(BooksTools.UpdateBookAsync),
                [Scopes.BooksRead, Scopes.BooksWrite],
                McpToolCategories.Books
            },
            {
                typeof(BooksTools),
                nameof(BooksTools.DeleteBookAsync),
                [Scopes.BooksRead, Scopes.BooksWrite],
                McpToolCategories.Books
            },
            {
                typeof(BooksTools),
                nameof(BooksTools.RotateBookShareLinkAsync),
                [Scopes.BooksRead, Scopes.BooksWrite],
                McpToolCategories.Books
            },
            {
                typeof(BooksTools),
                nameof(BooksTools.DisableBookShareLinkAsync),
                [Scopes.BooksRead, Scopes.BooksWrite],
                McpToolCategories.Books
            },
            {
                typeof(RecipesTools),
                nameof(RecipesTools.ListRecipesAsync),
                [Scopes.BooksRead],
                McpToolCategories.Recipes
            },
            {
                typeof(RecipesTools),
                nameof(RecipesTools.GetRecipeAsync),
                [Scopes.BooksRead],
                McpToolCategories.Recipes
            },
            {
                typeof(RecipesTools),
                nameof(RecipesTools.CreateRecipeAsync),
                [Scopes.BooksRead, Scopes.BooksWrite],
                McpToolCategories.Recipes
            },
            {
                typeof(RecipesTools),
                nameof(RecipesTools.UpdateRecipeAsync),
                [Scopes.BooksRead, Scopes.BooksWrite],
                McpToolCategories.Recipes
            },
            {
                typeof(RecipesTools),
                nameof(RecipesTools.DeleteRecipeAsync),
                [Scopes.BooksRead, Scopes.BooksWrite],
                McpToolCategories.Recipes
            },
            {
                typeof(AuthoringTools),
                nameof(AuthoringTools.GetRecipeAuthoringGuideAsync),
                [Scopes.BooksRead, Scopes.BooksWrite],
                McpToolCategories.Recipes
            },
            {
                typeof(DiscoveryTools),
                nameof(DiscoveryTools.SearchLibraryAsync),
                [Scopes.BooksRead],
                McpToolCategories.Discovery
            },
            {
                typeof(SharingTools),
                nameof(SharingTools.CheckBookAccessAsync),
                [Scopes.ShareRequestsRead],
                McpToolCategories.Sharing
            },
            {
                typeof(SharingTools),
                nameof(SharingTools.RequestBookAccessAsync),
                [Scopes.ShareRequestsWrite],
                McpToolCategories.Sharing
            },
            {
                typeof(SharingTools),
                nameof(SharingTools.WithdrawBookAccessAsync),
                [Scopes.ShareRequestsWrite],
                McpToolCategories.Sharing
            },
            {
                typeof(SharingTools),
                nameof(SharingTools.ListBookAccessAsync),
                [Scopes.BooksRead, Scopes.BookAccessManage],
                McpToolCategories.Sharing
            },
            {
                typeof(SharingTools),
                nameof(SharingTools.ApproveBookAccessAsync),
                [Scopes.BooksRead, Scopes.BookAccessManage],
                McpToolCategories.Sharing
            },
            {
                typeof(SharingTools),
                nameof(SharingTools.DenyBookAccessAsync),
                [Scopes.BooksRead, Scopes.BookAccessManage],
                McpToolCategories.Sharing
            },
            {
                typeof(SharingTools),
                nameof(SharingTools.RevokeBookAccessAsync),
                [Scopes.BooksRead, Scopes.BookAccessManage],
                McpToolCategories.Sharing
            },
        };

    [Theory]
    [MemberData(nameof(WorkflowTools))]
    public void WorkflowToolMethods_DeclareExpectedScopesAndCategory(
        Type toolType,
        string methodName,
        string[] expectedScopes,
        string expectedCategory
    )
    {
        MethodInfo method = toolType.GetMethod(methodName)!;

        string[] actualScopes =
        [
            .. method
                .GetCustomAttributes<RequireMcpScopeAttribute>(inherit: true)
                .SelectMany(attribute => attribute.Scopes),
        ];

        Assert.Equal(expectedScopes, actualScopes);
        McpToolCategoryAttribute category = Assert.Single(
            method.GetCustomAttributes<McpToolCategoryAttribute>(inherit: true)
        );
        Assert.Equal(expectedCategory, category.Category);
    }
}

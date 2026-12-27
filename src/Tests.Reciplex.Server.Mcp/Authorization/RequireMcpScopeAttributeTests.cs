using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Reciplex.Server.AccessControl;
using Reciplex.Server.Mcp.Authorization;

namespace Tests.Reciplex.Server.Mcp.Authorization;

public sealed class RequireMcpScopeAttributeTests
{
    [Fact]
    public void GetRequirements_MultipleScopes_ReturnsRequirementPerScope()
    {
        RequireMcpScopeAttribute attribute = new(Scopes.BooksRead, Scopes.UsersRead);

        IAuthorizationRequirement[] requirements = attribute.GetRequirements().ToArray();

        Assert.Equal(
            [Scopes.BooksRead, Scopes.UsersRead],
            requirements.Cast<McpScopeRequirement>().Select(requirement => requirement.Scope)
        );
    }

    [Fact]
    public void Constructor_NoScopes_ThrowsArgumentException()
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            new RequireMcpScopeAttribute()
        );

        Assert.Equal("scopes", exception.ParamName);
        Assert.Contains("At least one non-empty scope is required.", exception.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" \t ")]
    public void Constructor_BlankScope_ThrowsArgumentException(string scope)
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            new RequireMcpScopeAttribute(scope)
        );

        Assert.Equal("scopes", exception.ParamName);
        Assert.Contains("At least one non-empty scope is required.", exception.Message);
    }

    [Fact]
    public void Constructor_NullScope_ThrowsArgumentException()
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() =>
            new RequireMcpScopeAttribute(new string[] { null! })
        );

        Assert.Equal("scopes", exception.ParamName);
    }

    [Fact]
    public void Constructor_DuplicateScopes_DeduplicatesScopes()
    {
        RequireMcpScopeAttribute attribute = new(
            Scopes.BooksRead,
            Scopes.UsersRead,
            Scopes.BooksRead
        );

        Assert.Equal([Scopes.BooksRead, Scopes.UsersRead], attribute.Scopes);
        Assert.Equal(
            [Scopes.BooksRead, Scopes.UsersRead],
            attribute
                .GetRequirements()
                .Cast<McpScopeRequirement>()
                .Select(requirement => requirement.Scope)
        );
    }

    [Fact]
    public void AttributeUsage_AllowsMultipleAttributesOnToolMethod()
    {
        MethodInfo method = typeof(ScopeTestTools).GetMethod(nameof(ScopeTestTools.BookSplitDual))!;

        RequireMcpScopeAttribute[] attributes = method
            .GetCustomAttributes<RequireMcpScopeAttribute>(inherit: true)
            .ToArray();

        Assert.Equal(2, attributes.Length);
        Assert.Equal([Scopes.BooksRead], attributes[0].Scopes);
        Assert.Equal([Scopes.BooksWrite], attributes[1].Scopes);
    }
}

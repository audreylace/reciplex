using Reciplex.Server.AccessControl;

namespace Tests.Reciplex.Server.AccessControl;

public sealed class ScopesTests
{
    [Theory]
    [InlineData(Scopes.TrashRead)]
    [InlineData(Scopes.TrashRestore)]
    [InlineData(Scopes.TrashPurge)]
    public void TrashScopes_AreRegisteredInSupportedAndBrowserSession(string scope)
    {
        Assert.Contains(scope, Scopes.Supported);
        Assert.Contains(scope, Scopes.BrowserSession);
    }
}

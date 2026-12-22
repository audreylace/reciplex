using Microsoft.AspNetCore.Mvc.Filters;

namespace Reciplex.Server.AccessControl.Antiforgery;

/// <summary>
/// Validates anti-forgery tokens for cookie-authenticated requests while allowing
/// requests authenticated with JWT bearer tokens.
/// </summary>
[AttributeUsage(
    AttributeTargets.Class | AttributeTargets.Method,
    AllowMultiple = false,
    Inherited = true
)]
public sealed class ValidateAntiforgeryTokenUnlessJwtAttribute
    : Attribute,
        IFilterFactory,
        IOrderedFilter
{
    /// <inheritdoc />
    public bool IsReusable => true;

    /// <inheritdoc />
    public int Order => 1000;

    /// <inheritdoc />
    public IFilterMetadata CreateInstance(IServiceProvider serviceProvider)
    {
        return new ValidateAntiforgeryTokenUnlessJwtFilter();
    }
}

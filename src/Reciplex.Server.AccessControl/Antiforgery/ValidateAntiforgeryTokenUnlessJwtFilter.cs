using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace Reciplex.Server.AccessControl.Antiforgery;

internal sealed class ValidateAntiforgeryTokenUnlessJwtFilter : IAsyncAuthorizationFilter
{
    /// <inheritdoc />
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (IsAuthenticatedWithJwtBearer(context.HttpContext))
        {
            return;
        }

        IAntiforgery antiforgery =
            context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();

        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = new AntiforgeryValidationFailedResult();
        }
    }

    internal static bool IsAuthenticatedWithJwtBearer(HttpContext context)
    {
        return context.User.Identities.Any(identity =>
            identity.IsAuthenticated
            && string.Equals(
                identity.AuthenticationType,
                JwtBearerDefaults.AuthenticationScheme,
                StringComparison.Ordinal
            )
        );
    }
}

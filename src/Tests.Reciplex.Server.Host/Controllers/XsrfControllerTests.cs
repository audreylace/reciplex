using FakeItEasy;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Reciplex.Server.Host.Controllers;
using Reciplex.Server.Host.Models;

namespace Tests.Reciplex.Server.Host.Controllers;

public sealed class XsrfControllerTests
{
    [Fact]
    public void PostGetXsrfToken_InvalidHeader_ReturnsBadRequest()
    {
        IAntiforgery antiforgery = A.Fake<IAntiforgery>();
        XsrfController controller = CreateController(antiforgery);

        Results<Ok<XsrfResponse>, BadRequest> result = controller.PostGetXsrfToken("wrong header");

        Assert.IsType<BadRequest>(result.Result);
        A.CallTo(() => antiforgery.GetAndStoreTokens(A<HttpContext>._)).MustNotHaveHappened();
    }

    [Fact]
    public void PostGetXsrfToken_ValidHeader_ReturnsXsrfToken()
    {
        IAntiforgery antiforgery = A.Fake<IAntiforgery>();
        XsrfController controller = CreateController(antiforgery);
        A.CallTo(() => antiforgery.GetAndStoreTokens(controller.HttpContext))
            .Returns(new AntiforgeryTokenSet("request-token", "", "", ""));

        Results<Ok<XsrfResponse>, BadRequest> result = controller.PostGetXsrfToken("reciplex js");

        XsrfResponse response = Assert.IsType<Ok<XsrfResponse>>(result.Result).Value!;
        Assert.Equal("request-token", response.XsrfToken);
    }

    private static XsrfController CreateController(IAntiforgery antiforgery)
    {
        return new XsrfController(antiforgery)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }
}

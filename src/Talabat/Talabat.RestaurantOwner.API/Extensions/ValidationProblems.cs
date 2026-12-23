using Microsoft.AspNetCore.Mvc;
using Talabat.Application.Common.Results;

namespace Talabat.RestaurantOwner.API.Extensions;

/// <summary>
/// A request refused by its DTO attributes (or by unreadable JSON) answers like every other error: a ProblemDetails with
/// a root <c>errorCode</c>. ASP.NET Core's default has the field errors but no <c>errorCode</c>.
/// </summary>
public static class ValidationProblems
{
    public static IActionResult ToBadRequest(ActionContext context)
    {
        var problem = new ValidationProblemDetails(context.ModelState)
        {
            Status = StatusCodes.Status400BadRequest,
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1"
        };
        problem.Extensions["errorCode"] = ApplicationErrorCodes.ValidationFailed;
        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    }
}

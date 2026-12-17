using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Clip.Api.Operators;

/// <summary>
/// Refuses a change that does not carry the header the web app sends with every one.
/// </summary>
/// <remarks>
/// An operator's session is a cookie, and a browser attaches a cookie to a request that some
/// other page started. SameSite stops that from another site, but not from another site
/// under the same registrable domain, such as any other application on Clip's own domain.
/// A page cannot add a header of its own to a cross-origin request without the browser
/// asking this API first, and this API allows no other origin, so the header is proof the
/// request came from Clip's own web app.
/// </remarks>
[AttributeUsage(AttributeTargets.Method)]
public sealed class FromTheWebAppAttribute : ActionFilterAttribute
{
    public const string Header = "X-Clip-Request";

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (context.HttpContext.Request.Headers.ContainsKey(Header))
            return;

        context.Result = new ObjectResult(new ProblemDetails
        {
            Title = "That request did not come from the web app.",
            Detail = $"A change made as an operator carries the {Header} header.",
            Status = StatusCodes.Status400BadRequest
        })
        {
            StatusCode = StatusCodes.Status400BadRequest
        };
    }
}

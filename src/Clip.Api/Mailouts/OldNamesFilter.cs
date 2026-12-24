using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.Options;

namespace Clip.Api.Mailouts;

/// <summary>
/// Keeps <c>/dispatches</c> working exactly as it did before a dispatch was called a mailout and
/// a client an app: it reads and answers <c>dispatchId</c>, and its errors use the old words.
/// </summary>
/// <remarks>
/// The controllers know only the new names. Everything that serves a program still using the old
/// ones is here, on the routes that begin with <c>dispatches</c>, on
/// <see cref="MailoutRequest.DispatchId"/> and in GET /me. When no program uses them, all of it
/// can be deleted.
/// </remarks>
public sealed partial class OldNamesFilter(
    IOptions<JsonOptions> json, IUrlHelperFactory urls) : IActionFilter, IAlwaysRunResultFilter
{
    private const string OldRoute = "dispatches";

    // The words of a sentence only. A domain or a handle that an error quotes, such as
    // 'app.example.org', is left as it is.
    [GeneratedRegex(@"(?<![\w.@'-])(an app|mailout|app)(?![\w@-]|\.\w|'(?!s\b))", RegexOptions.IgnoreCase)]
    private static partial Regex NewWords();

    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!IsOldRoute(context))
            return;

        foreach (var request in context.ActionArguments.Values.OfType<MailoutRequest>())
            request.MailoutId = request.DispatchId;
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (!IsOldRoute(context) || context.Result is not ObjectResult result)
            return;

        // The address of what was created is the old one, for a program that follows it.
        if (result is CreatedAtActionResult created)
        {
            var request = context.HttpContext.Request;
            var at = urls.GetUrlHelper(context).Action(
                created.ActionName, created.ControllerName, created.RouteValues,
                request.Scheme, request.Host.ToUriComponent());
            context.Result = result = new CreatedResult(
                at?.Replace("/mailouts/", $"/{OldRoute}/", StringComparison.Ordinal), created.Value);
        }

        if (result.Value is ProblemDetails problem)
            Reword(problem);
        else if (result.Value is MailoutResponse or AppendResponse)
            result.Value = Rename(result.Value);
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }

    private static bool IsOldRoute(FilterContext context) =>
        context.ActionDescriptor.AttributeRouteInfo?.Template?.StartsWith(OldRoute, StringComparison.Ordinal) == true;

    /// <summary>The same answer with <c>mailoutId</c> called <c>dispatchId</c>, in its old place.</summary>
    private JsonObject Rename(object answer)
    {
        var source = JsonSerializer.SerializeToNode(answer, answer.GetType(), json.Value.JsonSerializerOptions)!.AsObject();
        var renamed = new JsonObject();

        foreach (var (name, value) in source.ToList())
        {
            source.Remove(name);
            renamed[name == "mailoutId" ? "dispatchId" : name] = value;
        }

        return renamed;
    }

    private static void Reword(ProblemDetails problem)
    {
        problem.Title = Reword(problem.Title);
        problem.Detail = Reword(problem.Detail);

        if (problem is not ValidationProblemDetails validation)
            return;

        foreach (var (field, messages) in validation.Errors.ToList())
        {
            validation.Errors.Remove(field);
            validation.Errors[field == "mailoutId" ? "dispatchId" : field] = [.. messages.Select(x => Reword(x)!)];
        }
    }

    private static string? Reword(string? text) =>
        text is null ? null : NewWords().Replace(text, match =>
        {
            var old = match.Value.ToLowerInvariant() switch
            {
                "an app" => "a client",
                "app" => "client",
                _ => "dispatch"
            };

            return char.IsUpper(match.Value[0]) ? char.ToUpperInvariant(old[0]) + old[1..] : old;
        });
}

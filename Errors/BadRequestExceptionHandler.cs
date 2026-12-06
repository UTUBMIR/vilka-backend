using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Diagnostics;

namespace Vilka.Errors;

public sealed partial class BadRequestExceptionHandler : IExceptionHandler {
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken) {

        if (exception is not BadHttpRequestException badRequest) {
            return false;
        }

        if (badRequest.StatusCode == StatusCodes.Status400BadRequest) {
            await Results.ValidationProblem(GetErrors(exception)).ExecuteAsync(httpContext);
            return true;
        }

        httpContext.Response.StatusCode = badRequest.StatusCode;
        await Results.Problem(statusCode: badRequest.StatusCode).ExecuteAsync(httpContext);
        return true;
    }

    private static Dictionary<string, string[]> GetErrors(Exception exception) {
        if (exception.InnerException is JsonException { Path: { Length: > 0 } path } json) {
            return new() {
                [path.TrimStart('$', '.')] = [json.Message]
            };
        }

        var match = BindParameterPattern().Match(exception.Message);
        if (match.Success) {
            var parameter = match.Groups["parameter"].Value;
            var name = parameter.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? parameter;
            var value = match.Groups["value"].Value;

            return new() {
                [name] = [$"The value '{value}' is not valid for {name}."]
            };
        }

        return new() {
            ["request"] = [exception.Message]
        };
    }

    [GeneratedRegex("""Failed to bind parameter "(?<parameter>[^"]+)" from "(?<value>[^"]*)"\.""")]
    private static partial Regex BindParameterPattern();
}

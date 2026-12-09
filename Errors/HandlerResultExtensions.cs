using Microsoft.AspNetCore.Http.HttpResults;

namespace Vilka.Errors;

// The HTTP edge maps a handler result to a response; handlers themselves never
// return TypedResults, otherwise the split would buy nothing
public static class HandlerResultExtensions {
    public static Results<Ok<T>, NotFound, ValidationProblem, ProblemHttpResult> ToHttp<T>(this HandlerResult<T> result) {
        if (result.NotFound) return TypedResults.NotFound();

        if (result.ForbiddenReason is not null) {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: result.ForbiddenReason);
        }

        if (result.Errors is not null) return TypedResults.ValidationProblem(result.Errors);

        return TypedResults.Ok(result.Value!);
    }
}

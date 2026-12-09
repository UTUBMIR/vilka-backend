namespace Vilka.Errors;

// Plain outcome of a handler call - no HTTP concepts, so handlers stay testable
// and reusable from jobs or webhooks
public sealed record HandlerResult<T>(T? Value, Dictionary<string, string[]>? Errors = null, bool NotFound = false, string? ForbiddenReason = null) {
    public bool Succeeded => !NotFound && Errors is null && ForbiddenReason is null;

    public static HandlerResult<T> Ok(T value) => new(value);

    public static HandlerResult<T> Invalid(string field, string message) =>
        new(default, new Dictionary<string, string[]> { [field] = [message] });

    public static HandlerResult<T> Invalid(Dictionary<string, string[]> errors) => new(default, errors);

    public static HandlerResult<T> Missing() => new(default, NotFound: true);

    public static HandlerResult<T> Denied(string reason) => new(default, ForbiddenReason: reason);
}

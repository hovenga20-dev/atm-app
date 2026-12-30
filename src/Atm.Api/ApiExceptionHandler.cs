using Atm.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Atm.Api;

/// <summary>
/// Turns client mistakes into 4xx responses with a message: business-rule violations (404 for a
/// missing account, 409 for a reused idempotency key, otherwise 400) and unreadable requests (the framework's own status, e.g. 400).
/// Anything else stays a 500.
/// </summary>
public class ApiExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, detail) = exception switch
        {
            AccountNotFoundException => (StatusCodes.Status404NotFound, exception.Message),
            IdempotencyKeyConflictException => (StatusCodes.Status409Conflict, exception.Message),
            DomainException => (StatusCodes.Status400BadRequest, exception.Message),
            // A null, truncated or non-numeric body; the framework already picked the right status.
            BadHttpRequestException bad => (bad.StatusCode, "The request body is missing or is not valid JSON for this endpoint."),
            _ => (0, "")
        };

        if (status == 0)
            return false;

        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(
            new ProblemDetails { Status = status, Title = exception.GetType().Name, Detail = detail },
            ct);
        return true;
    }
}

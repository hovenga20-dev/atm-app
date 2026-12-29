using Atm.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Atm.Api;

/// <summary>Turns business-rule violations into 400 (404 for a missing account) with the message as detail.</summary>
public class DomainExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not DomainException)
            return false; // anything else stays a 500

        var status = exception is AccountNotFoundException
            ? StatusCodes.Status404NotFound
            : StatusCodes.Status400BadRequest;

        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(
            new ProblemDetails { Status = status, Title = exception.GetType().Name, Detail = exception.Message },
            ct);
        return true;
    }
}

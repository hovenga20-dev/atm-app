using Atm.Domain;

namespace Atm.Api;

/// <summary>Raised when a money request has no usable Idempotency-Key header; answered with 400.</summary>
public sealed class IdempotencyKeyRequiredException()
    : DomainException($"The {IdempotencyKeys.HeaderName} header is required and must be a GUID, " +
                      "unique for each new request (send the same value only when retrying).");

public static class IdempotencyKeys
{
    public const string HeaderName = "Idempotency-Key";

    /// <summary>Parses the header value; missing, not a GUID, or all zeros is rejected.</summary>
    public static Guid Require(string? headerValue) =>
        Guid.TryParse(headerValue, out var key) && key != Guid.Empty
            ? key
            : throw new IdempotencyKeyRequiredException();
}

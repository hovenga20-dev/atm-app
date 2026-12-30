using System.Net.Http.Json;
using System.Text.Json;
using Atm.Contracts;

namespace Atm.Client;

/// <summary>Thrown when a request fails; the message is ready to show to the user.</summary>
/// <param name="outcomeUnknown">
/// True when a money request may or may not have been applied (connection lost, timeout, server error).
/// Retrying with the SAME idempotency key is then safe. False for any definite answer.
/// </param>
public class AtmApiException(string message, bool outcomeUnknown = false) : Exception(message)
{
    public bool OutcomeUnknown { get; } = outcomeUnknown;
}

/// <summary>The only class in the client that knows about URLs and HTTP.</summary>
public class AtmApiClient(HttpClient http)
{
    private const string KeyHeader = "Idempotency-Key";

    private sealed record ProblemBody(string? Detail);

    public async Task<List<AccountDto>> GetAccountsAsync()
    {
        var response = await SendAsync(() => http.GetAsync("api/accounts"), isMoney: false);
        return (await response.Content.ReadFromJsonAsync<List<AccountDto>>())!;
    }

    public async Task<List<TransactionDto>> GetHistoryAsync(Guid accountId)
    {
        var response = await SendAsync(() => http.GetAsync($"api/accounts/{accountId}/transactions"), isMoney: false);
        return (await response.Content.ReadFromJsonAsync<List<TransactionDto>>())!;
    }

    public Task DepositAsync(Guid accountId, decimal amount, Guid idempotencyKey) =>
        PostMoneyAsync($"api/accounts/{accountId}/deposit", new AmountRequest(amount), idempotencyKey);

    public Task WithdrawAsync(Guid accountId, decimal amount, Guid idempotencyKey) =>
        PostMoneyAsync($"api/accounts/{accountId}/withdraw", new AmountRequest(amount), idempotencyKey);

    public Task TransferAsync(Guid fromId, Guid toId, decimal amount, Guid idempotencyKey) =>
        PostMoneyAsync("api/transfers", new TransferRequest(fromId, toId, amount), idempotencyKey);

    private Task PostMoneyAsync<T>(string url, T body, Guid idempotencyKey) =>
        SendAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
            request.Headers.Add(KeyHeader, idempotencyKey.ToString());
            return http.SendAsync(request);
        }, isMoney: true);

    private static async Task<HttpResponseMessage> SendAsync(Func<Task<HttpResponseMessage>> call, bool isMoney)
    {
        HttpResponseMessage response;
        try
        {
            response = await call();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // The request may or may not have reached the server.
            throw isMoney
                ? new AtmApiException(UnknownOutcomeMessage, outcomeUnknown: true)
                : new AtmApiException("Cannot reach the ATM server. Please try again.");
        }

        if (response.IsSuccessStatusCode)
            return response;

        // A server error on a money request: it may have been applied before failing, so treat it as unknown.
        if (isMoney && (int)response.StatusCode >= 500)
            throw new AtmApiException(UnknownOutcomeMessage, outcomeUnknown: true);

        throw new AtmApiException(await ReadErrorAsync(response));
    }

    private const string UnknownOutcomeMessage =
        "We could not confirm whether this went through. Press the button again to retry: it will not be applied twice.";

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemBody>();
            if (!string.IsNullOrWhiteSpace(problem?.Detail))
                return problem.Detail;
        }
        catch (JsonException) { } // not a ProblemDetails body; fall through to the status code
        return $"The request failed ({(int)response.StatusCode}).";
    }
}

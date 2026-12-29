using System.Net.Http.Json;
using System.Text.Json;
using Atm.Contracts;

namespace Atm.Client;

/// <summary>Thrown when a request fails; the message is ready to show to the user.</summary>
public class AtmApiException(string message) : Exception(message);

/// <summary>The only class in the client that knows about URLs and HTTP.</summary>
public class AtmApiClient(HttpClient http)
{
    private sealed record ProblemBody(string? Detail);

    public async Task<List<AccountDto>> GetAccountsAsync()
    {
        var response = await SendAsync(() => http.GetAsync("api/accounts"));
        return (await response.Content.ReadFromJsonAsync<List<AccountDto>>())!;
    }

    public async Task<List<TransactionDto>> GetHistoryAsync(Guid accountId)
    {
        var response = await SendAsync(() => http.GetAsync($"api/accounts/{accountId}/transactions"));
        return (await response.Content.ReadFromJsonAsync<List<TransactionDto>>())!;
    }

    public Task DepositAsync(Guid accountId, decimal amount) =>
        SendAsync(() => http.PostAsJsonAsync($"api/accounts/{accountId}/deposit", new AmountRequest(amount)));

    public Task WithdrawAsync(Guid accountId, decimal amount) =>
        SendAsync(() => http.PostAsJsonAsync($"api/accounts/{accountId}/withdraw", new AmountRequest(amount)));

    public Task TransferAsync(Guid fromId, Guid toId, decimal amount) =>
        SendAsync(() => http.PostAsJsonAsync("api/transfers", new TransferRequest(fromId, toId, amount)));

    private static async Task<HttpResponseMessage> SendAsync(Func<Task<HttpResponseMessage>> call)
    {
        HttpResponseMessage response;
        try
        {
            response = await call();
        }
        catch (HttpRequestException)
        {
            throw new AtmApiException("Cannot reach the ATM server. Please try again.");
        }

        if (response.IsSuccessStatusCode)
            return response;

        throw new AtmApiException(await ReadErrorAsync(response));
    }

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

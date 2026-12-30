using System.Net;
using System.Net.Http.Json;
using Atm.Client;

namespace Atm.Tests;

/// <summary>Client logic that needs no browser: key handling and the HTTP client against a fake server.</summary>
public class ClientTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request;
            return respond(request);
        }
    }

    private static (AtmApiClient Client, FakeHandler Handler) ClientWith(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> respond)
    {
        var handler = new FakeHandler(respond);
        return (new AtmApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") }), handler);
    }

    private static Task<HttpResponseMessage> Respond(HttpStatusCode status, string? json = null) =>
        Task.FromResult(new HttpResponseMessage(status)
        {
            Content = json is null ? null : new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });

    // ---- IdempotentAttempt: one key per user intent ----

    [Fact]
    public void SameFingerprint_ReusesTheKey_UntilCompleted()
    {
        var attempt = new IdempotentAttempt();

        var first = attempt.KeyFor("deposit|A|25");
        var retry = attempt.KeyFor("deposit|A|25");

        Assert.Equal(first, retry);
    }

    [Fact]
    public void ChangedFingerprint_GetsANewKey()
    {
        var attempt = new IdempotentAttempt();

        var first = attempt.KeyFor("deposit|A|25");
        var edited = attempt.KeyFor("deposit|A|30");

        Assert.NotEqual(first, edited);
    }

    [Fact]
    public void AfterComplete_TheSameRequestIsANewIntent_WithANewKey()
    {
        var attempt = new IdempotentAttempt();
        var first = attempt.KeyFor("deposit|A|25");

        attempt.Complete(); // a definite answer arrived
        var second = attempt.KeyFor("deposit|A|25"); // the user deliberately deposits 25 again

        Assert.NotEqual(first, second);
    }

    // ---- AtmApiClient ----

    [Fact]
    public async Task Deposit_SendsTheKeyInTheIdempotencyKeyHeader()
    {
        var (client, handler) = ClientWith(_ => Respond(HttpStatusCode.OK, """{"id":"11111111-1111-1111-1111-111111111111","name":"A","balance":1}"""));
        var key = Guid.NewGuid();

        await client.DepositAsync(Guid.NewGuid(), 10m, key);

        Assert.Equal(key.ToString(), handler.LastRequest!.Headers.GetValues("Idempotency-Key").Single());
    }

    [Fact]
    public async Task Transfer_SendsTheKeyInTheIdempotencyKeyHeader()
    {
        var (client, handler) = ClientWith(_ => Respond(HttpStatusCode.NoContent));
        var key = Guid.NewGuid();

        await client.TransferAsync(Guid.NewGuid(), Guid.NewGuid(), 10m, key);

        Assert.Equal(key.ToString(), handler.LastRequest!.Headers.GetValues("Idempotency-Key").Single());
    }

    [Fact]
    public async Task MoneyCall_NetworkFailure_IsOutcomeUnknown_AndSaysRetryIsSafe()
    {
        var (client, _) = ClientWith(_ => throw new HttpRequestException("connection dropped"));

        var ex = await Assert.ThrowsAsync<AtmApiException>(() => client.WithdrawAsync(Guid.NewGuid(), 10m, Guid.NewGuid()));

        Assert.True(ex.OutcomeUnknown);
        Assert.Contains("not be applied twice", ex.Message);
    }

    [Fact]
    public async Task MoneyCall_Timeout_IsOutcomeUnknown()
    {
        var (client, _) = ClientWith(_ => throw new TaskCanceledException("timed out"));

        var ex = await Assert.ThrowsAsync<AtmApiException>(() => client.DepositAsync(Guid.NewGuid(), 10m, Guid.NewGuid()));

        Assert.True(ex.OutcomeUnknown);
    }

    [Fact]
    public async Task MoneyCall_ServerError500_IsOutcomeUnknown()
    {
        var (client, _) = ClientWith(_ => Respond(HttpStatusCode.InternalServerError));

        var ex = await Assert.ThrowsAsync<AtmApiException>(() => client.DepositAsync(Guid.NewGuid(), 10m, Guid.NewGuid()));

        Assert.True(ex.OutcomeUnknown);
    }

    [Fact]
    public async Task MoneyCall_BadRequest400_IsADefiniteAnswer_WithTheApiMessage()
    {
        var (client, _) = ClientWith(_ => Respond(HttpStatusCode.BadRequest, """{"detail":"Insufficient funds: balance is 10.00, requested 50.00."}"""));

        var ex = await Assert.ThrowsAsync<AtmApiException>(() => client.WithdrawAsync(Guid.NewGuid(), 50m, Guid.NewGuid()));

        Assert.False(ex.OutcomeUnknown);
        Assert.Equal("Insufficient funds: balance is 10.00, requested 50.00.", ex.Message);
    }

    [Fact]
    public async Task Conflict409_IsADefiniteAnswer()
    {
        var (client, _) = ClientWith(_ => Respond(HttpStatusCode.Conflict, """{"detail":"key reused"}"""));

        var ex = await Assert.ThrowsAsync<AtmApiException>(() => client.DepositAsync(Guid.NewGuid(), 10m, Guid.NewGuid()));

        Assert.False(ex.OutcomeUnknown);
    }

    [Fact]
    public async Task ReadCall_NetworkFailure_IsNotOutcomeUnknown_BecauseNothingWasChanged()
    {
        var (client, _) = ClientWith(_ => throw new HttpRequestException("down"));

        var ex = await Assert.ThrowsAsync<AtmApiException>(() => client.GetAccountsAsync());

        Assert.False(ex.OutcomeUnknown);
        Assert.Contains("Cannot reach", ex.Message);
    }
}

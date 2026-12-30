using System.Net;
using System.Net.Http.Json;
using Atm.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Atm.Tests;

public sealed class ApiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "atm-api-tests-" + Guid.NewGuid());
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public ApiTests()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseSetting("Data:Path", Path.Combine(_dir, "data.json")));
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private async Task<List<AccountDto>> GetAccounts() =>
        (await _client.GetFromJsonAsync<List<AccountDto>>("/api/accounts"))!;

    [Fact]
    public async Task GetAccounts_ReturnsTwoSeededAccounts()
    {
        var accounts = await GetAccounts();

        Assert.Equal(["Checking", "Savings"], accounts.Select(a => a.Name));
        Assert.All(accounts, a => Assert.Equal(1000m, a.Balance));
    }

    [Fact]
    public async Task Deposit_ReturnsUpdatedBalance_AndAppearsInHistory()
    {
        var id = (await GetAccounts())[0].Id;

        var response = await _client.PostAsJsonAsync($"/api/accounts/{id}/deposit", new AmountRequest(25.50m));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1025.50m, (await response.Content.ReadFromJsonAsync<AccountDto>())!.Balance);
        var history = await _client.GetFromJsonAsync<List<TransactionDto>>($"/api/accounts/{id}/transactions");
        var tx = Assert.Single(history!);
        Assert.Equal("Deposit", tx.Type);
        Assert.Equal(1025.50m, tx.BalanceAfter);
    }

    [Fact]
    public async Task Withdraw_TooMuch_Returns400_WithMessage()
    {
        var id = (await GetAccounts())[0].Id;

        var response = await _client.PostAsJsonAsync($"/api/accounts/{id}/withdraw", new AmountRequest(5000m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("Insufficient funds", problem!.Detail);
        Assert.Equal(1000m, (await GetAccounts())[0].Balance);
    }

    [Fact]
    public async Task Deposit_InvalidAmount_Returns400()
    {
        var id = (await GetAccounts())[0].Id;

        var response = await _client.PostAsJsonAsync($"/api/accounts/{id}/deposit", new AmountRequest(10.005m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Transfer_Success_UpdatesBothBalances()
    {
        var accounts = await GetAccounts();

        var response = await _client.PostAsJsonAsync("/api/transfers",
            new TransferRequest(accounts[0].Id, accounts[1].Id, 300m));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var after = await GetAccounts();
        Assert.Equal(700m, after[0].Balance);
        Assert.Equal(1300m, after[1].Balance);
    }

    [Fact]
    public async Task Transfer_ToSameAccount_Returns400()
    {
        var id = (await GetAccounts())[0].Id;

        var response = await _client.PostAsJsonAsync("/api/transfers", new TransferRequest(id, id, 10m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"amount\":")]
    [InlineData("{\"amount\":1e30}")]
    [InlineData("{\"amount\":79228162514264337593543950335}")]
    public async Task Deposit_MalformedOrHugeBody_Returns400_NotServerError(string body)
    {
        var id = (await GetAccounts())[0].Id;
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PostAsync($"/api/accounts/{id}/deposit", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1000m, (await GetAccounts())[0].Balance);
    }

    [Fact]
    public async Task Deposit_BadBody_InProduction_Returns400_WithTheSameMessageAsInDevelopment()
    {
        // The framework handles bad bodies itself outside Development, so this must be checked there too.
        using var production = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("Data:Path", Path.Combine(_dir, "production-data.json"));
        });
        using var client = production.CreateClient();
        var id = (await client.GetFromJsonAsync<List<AccountDto>>("/api/accounts"))![0].Id;
        var content = new StringContent("null", System.Text.Encoding.UTF8, "application/json");

        var response = await client.PostAsync($"/api/accounts/{id}/deposit", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("request body", problem!.Detail);
    }

    [Fact]
    public async Task Deposit_WithoutJsonContentType_Returns415()
    {
        var id = (await GetAccounts())[0].Id;
        var content = new StringContent("{\"amount\":10}", System.Text.Encoding.UTF8, "text/plain");

        var response = await _client.PostAsync($"/api/accounts/{id}/deposit", content);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task UnknownApiPath_Returns404_NotTheIndexPage()
    {
        var response = await _client.GetAsync("/api/nope");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Transfer_InsufficientFunds_Returns400_AndChangesNothing()
    {
        var accounts = await GetAccounts();

        var response = await _client.PostAsJsonAsync("/api/transfers",
            new TransferRequest(accounts[0].Id, accounts[1].Id, 5000m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.All(await GetAccounts(), a => Assert.Equal(1000m, a.Balance));
        foreach (var a in accounts)
            Assert.Empty((await _client.GetFromJsonAsync<List<TransactionDto>>($"/api/accounts/{a.Id}/transactions"))!);
    }

    [Fact]
    public async Task UnknownAccount_Returns404()
    {
        var response = await _client.PostAsJsonAsync($"/api/accounts/{Guid.NewGuid()}/deposit", new AmountRequest(10m));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

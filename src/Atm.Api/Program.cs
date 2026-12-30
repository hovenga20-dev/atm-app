using Atm.Api;
using Atm.Application;
using Atm.Contracts;
using Atm.Infrastructure;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

// The data file path is read lazily so tests can point it at a temp file.
builder.Services.AddSingleton<IAccountRepository>(sp =>
    new JsonAccountRepository(sp.GetRequiredService<IConfiguration>()["Data:Path"] ?? "data/data.json"));
builder.Services.AddScoped<AtmService>();
// By default the framework answers bad request bodies itself (with an empty 400) outside Development.
// Throwing in every environment sends them through our handler, so the message is always there.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();

// Serve the Blazor WebAssembly client from this same app.
app.UseBlazorFrameworkFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api");

api.MapGet("/accounts", async (AtmService atm) =>
    (await atm.GetAccountsAsync()).Select(a => a.ToDto()));

api.MapGet("/accounts/{id:guid}/transactions", async (Guid id, AtmService atm) =>
    (await atm.GetHistoryAsync(id)).Select(t => t.ToDto()));

api.MapPost("/accounts/{id:guid}/deposit", async (Guid id, AmountRequest request,
    [FromHeader(Name = IdempotencyKeys.HeaderName)] string? idempotencyKey, AtmService atm) =>
    (await atm.DepositAsync(id, request.Amount, IdempotencyKeys.Require(idempotencyKey))).ToDto());

api.MapPost("/accounts/{id:guid}/withdraw", async (Guid id, AmountRequest request,
    [FromHeader(Name = IdempotencyKeys.HeaderName)] string? idempotencyKey, AtmService atm) =>
    (await atm.WithdrawAsync(id, request.Amount, IdempotencyKeys.Require(idempotencyKey))).ToDto());

api.MapPost("/transfers", async (TransferRequest request,
    [FromHeader(Name = IdempotencyKeys.HeaderName)] string? idempotencyKey, AtmService atm) =>
{
    await atm.TransferAsync(request.FromAccountId, request.ToAccountId, request.Amount, IdempotencyKeys.Require(idempotencyKey));
    return Results.NoContent();
});

// Unknown /api/... paths are real 404s, not the client's index page.
api.MapMethods("/{**path}", ["GET"], () => Results.NotFound());
// Any other path is a client-side route (e.g. /transfer): hand it to the Blazor app.
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program; // lets the tests start the app in memory

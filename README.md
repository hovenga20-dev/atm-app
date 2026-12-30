# ATM App

A web ATM for a single user with two bank accounts (Checking and Savings). It supports deposit, withdraw and transfer between the accounts, and it tracks balances and transaction history.

**Stack:** .NET 10, ASP.NET Core minimal API, Blazor WebAssembly, JSON file storage, xUnit.

## Run it

```
dotnet run --project src/Atm.Api
```

Open <http://localhost:5286>. The API also serves the Blazor client, so there is nothing else to start.

```
dotnet test
```

Data is stored in `data/data.json`, created on first run with both accounts at 1000.00. Delete the file to reset. Change the location with the `Data:Path` setting.

## Architecture

```
Atm.Client (Blazor WASM) --HTTP--> Atm.Api --> Atm.Application --> Atm.Domain
                                       |             ^
                                       +--> Atm.Infrastructure (JSON file)
Atm.Contracts: DTOs shared by Atm.Client and Atm.Api
```

Dependencies point inward. The Domain knows nothing about HTTP or storage code. One deliberate exception: `Account` carries a `[JsonConstructor]` so the file can rebuild it, which avoids a separate storage model and mapping code at the cost of tying the file format to the entity.

| Project | Responsibility |
|---|---|
| `Atm.Domain` | `Account` and `Transaction`. All money rules live here. |
| `Atm.Application` | `AtmService` use cases and the `IAccountRepository` interface. |
| `Atm.Infrastructure` | `JsonAccountRepository`, storage in one JSON file. |
| `Atm.Contracts` | Request and response DTOs. |
| `Atm.Api` | Endpoints, error mapping, and hosting of the client. |
| `Atm.Client` | Blazor pages and `AtmApiClient`, the only class that does HTTP. |
| `Atm.Tests` | Domain, service, repository and API tests. |

API: `GET /api/accounts`, `GET /api/accounts/{id}/transactions`, `POST /api/accounts/{id}/deposit`, `POST /api/accounts/{id}/withdraw`, `POST /api/transfers`.

## Design decisions and trade-offs

- **Money is `decimal`.** Amounts must be greater than 0, at most 1,000,000.00, and have at most 2 decimal places. `10.005` is rejected rather than silently rounded; the cap also keeps absurd values from overflowing.
- **The Domain owns the rules.** `Account` validates before it changes anything, so a failed operation leaves balance and history untouched. The UI repeats no rules and shows the API's message.
- **Atomic operations.** The repository has no separate save. `ExecuteAsync(operation)` takes a lock, loads the file, runs the operation, and saves only if it did not throw. So a transfer never half-applies, and two concurrent withdrawals cannot both spend the same balance.
- **Safe file writes.** Data is written to a temp file, flushed to disk, and then moved over `data.json`, so neither a crash nor a power cut mid-write leaves a half-written file.
- **A transfer is two linked records** (`TransferOut`, `TransferIn`) sharing a `TransferId`. Each account's history stays complete and reads as a plain list.
- **Errors are mapped in one place.** Domain exceptions become HTTP 400 (404 for an unknown account) and unreadable request bodies become 400, each with a message. Anything else stays a 500. Reads (history) never rewrite the data file.
- **Blazor WebAssembly plus a REST API**, served from one origin. This is a realistic separation of UI and backend with no CORS setup, at the cost of a second project and DTOs.
- **A repository interface** keeps the storage choice out of the Domain and Application layers, and the tests use a fake behind it. It is not a drop-in database switch: `ExecuteAsync` loads every account and hands them to the operation, which is fine for two accounts. A SQL Server version would run it inside a transaction (serializable, or optimistic with a row version plus retry), and a larger system would load only the accounts involved.
- **Layered, not vertical slices.** Rules in the Domain, use cases in Application, storage and HTTP at the edges. That isolates the rules and keeps them testable, but it is heavier than this size needs (six projects for a few hundred lines of backend). With vertical slices, each use case (deposit, withdraw, transfer, history) would sit in one folder with its endpoint and logic, with the money rules still shared in `Account`.

## Deliberate non-goals

No authentication or multiple users, no overdraft, no currencies, and no support for several server instances (the lock is in-process).

## Known gaps

- **No idempotency.** If the server applies a withdrawal and the connection drops before the reply, the client shows "Cannot reach the ATM server", and a retry applies it twice. The fix is a client-generated key sent with each submit, with the server remembering the key and its result and replaying that result on a repeat.
- The Blazor client has no automated tests. The API and rules beneath it do.
- A corrupt or hand-edited `data.json` (not JSON, no accounts, a missing history) makes the app fail with an error message naming the file (HTTP 500) instead of recovering. This is deliberate, because silently re-seeding would destroy data.
- History is not paged, and all of it is returned at once.
- Amounts such as `10.000` are accepted and keep their trailing zeros in the stored data (the UI shows two decimals).
- The data file path `data/data.json` is relative to the working directory, so running from another folder creates the file there.
- The client turns server and connection errors into messages, but a request timeout shows Blazor's generic error bar.
- In History, switching accounts very quickly can briefly show the older account's response.
- JSON string amounts (`"10"`) are accepted, as the framework's default JSON settings allow.
- A transfer request with no ids reports "accounts must be different", because both ids default to empty.

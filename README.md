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

Dependencies point inward. The Domain knows nothing about HTTP or files.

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

- **Money is `decimal`.** Amounts must be greater than 0 and have at most 2 decimal places. `10.005` is rejected rather than silently rounded.
- **The Domain owns the rules.** `Account` validates before it changes anything, so a failed operation leaves balance and history untouched. The UI repeats no rules and shows the API's message.
- **Atomic operations.** The repository has no separate save. `ExecuteAsync(operation)` takes a lock, loads the file, runs the operation, and saves only if it did not throw. So a transfer never half-applies, and two concurrent withdrawals cannot both spend the same balance.
- **Safe file writes.** Data is written to a temp file and then moved over `data.json`, so a crash mid-write cannot corrupt it.
- **A transfer is two linked records** (`TransferOut`, `TransferIn`) sharing a `TransferId`. Each account's history stays complete and reads as a plain list.
- **Errors are mapped in one place.** Domain exceptions become HTTP 400 (404 for an unknown account) with the message in the response. Anything else stays a 500.
- **Blazor WebAssembly plus a REST API**, served from one origin. This is a realistic separation of UI and backend with no CORS setup, at the cost of a second project and DTOs.
- **A repository interface** keeps storage swappable. A real database could replace the JSON file without touching the Domain or Application layers.

## Deliberate non-goals

No authentication or multiple users, no overdraft, no currencies, and no support for several server instances (the lock is in-process).

## Known gaps

- The Blazor client has no automated tests. The API and rules beneath it do.
- A corrupt `data.json` makes the app fail with a clear error instead of recovering. This is deliberate, because silently re-seeding would destroy data.
- History is not paged, and all of it is returned at once.

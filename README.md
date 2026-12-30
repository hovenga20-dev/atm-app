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
| `Atm.Tests` | Domain, service, repository, idempotency, API and client-logic tests. |

API: `GET /api/accounts`, `GET /api/accounts/{id}/transactions`, `POST /api/accounts/{id}/deposit`, `POST /api/accounts/{id}/withdraw`, `POST /api/transfers`.

The three `POST` endpoints require an `Idempotency-Key` header: a GUID, unique for each new request (see below). Without one they answer 400.

## Design decisions and trade-offs

- **Money is `decimal`.** Amounts must be greater than 0, at most 1,000,000.00, and have at most 2 decimal places. `10.005` is rejected rather than silently rounded; the cap also keeps absurd values from overflowing.
- **The Domain owns the rules.** `Account` validates before it changes anything, so a failed operation leaves balance and history untouched. The UI repeats no rules and shows the API's message.
- **Atomic operations.** The repository has no separate save. `ExecuteAsync(operation)` takes a lock, loads the file, runs the operation, and saves only if it did not throw. So a transfer never half-applies, and two concurrent withdrawals cannot both spend the same balance.
- **Safe file writes.** Data is written to a temp file, flushed to disk, and then moved over `data.json`, so neither a crash nor a power cut mid-write leaves a half-written file.
- **A transfer is two linked records** (`TransferOut`, `TransferIn`) sharing a `TransferId`. Each account's history stays complete and reads as a plain list.
- **Idempotent money requests.** If a withdrawal is applied but the reply is lost, the user cannot tell whether it went through, and a naive retry would withdraw twice. So every deposit, withdrawal and transfer carries an `Idempotency-Key`. The key is stored on the transaction record, in the same atomic write as the balance change, so the key and its effect are saved together or not at all, and the lock makes parallel repeats safe. A repeat of the same request changes nothing and returns the account's *current* state (same status as the first call). The same key for a *different* request (another amount, account or operation) is a client bug and gets 409. A request that failed (say, insufficient funds) does not use up its key. The client keeps one key per user intent: after a lost connection, a timeout or a server error it keeps the key, so pressing the button again is a safe retry; after any definite answer, or when the form is edited, the next submit gets a new key.
- **Errors are mapped in one place.** Domain exceptions become HTTP 400 (404 for an unknown account, 409 for a reused idempotency key) and unreadable request bodies become 400, each with a message. Anything else stays a 500. Reads (history) never rewrite the data file.
- **Blazor WebAssembly plus a REST API**, served from one origin. This is a realistic separation of UI and backend with no CORS setup, at the cost of a second project and DTOs.
- **A repository interface** keeps the storage choice out of the Domain and Application layers, and the tests use a fake behind it. It is not a drop-in database switch: `ExecuteAsync` loads every account and hands them to the operation, which is fine for two accounts. A SQL Server version would run it inside a transaction (serializable, or optimistic with a row version plus retry), and a larger system would load only the accounts involved.
- **Layered, not vertical slices.** Rules in the Domain, use cases in Application, storage and HTTP at the edges. That isolates the rules and keeps them testable, but it is heavier than this size needs (six projects for a few hundred lines of backend). With vertical slices, each use case (deposit, withdraw, transfer, history) would sit in one folder with its endpoint and logic, with the money rules still shared in `Account`.

## Deliberate non-goals

No authentication or multiple users, no overdraft, no currencies, and no support for several server instances (the lock is in-process).

## Known gaps

- Idempotency keys are kept for as long as the history (there is no expiry), which is fine at this size. A replay returns the account's current balance, not the balance at the time of the first call.
- The Blazor pages themselves have no automated tests (the Razor wiring and what the user sees). The key logic, the HTTP client and the API and rules beneath them do, and the pages were checked by hand.
- A corrupt or hand-edited `data.json` (not JSON, no accounts, a missing history) makes the app fail with an error message naming the file (HTTP 500) instead of recovering. This is deliberate, because silently re-seeding would destroy data.
- History is not paged, and all of it is returned at once.
- Amounts such as `10.000` are accepted and keep their trailing zeros in the stored data (the UI shows two decimals).
- The data file path `data/data.json` is relative to the working directory, so running from another folder creates the file there.
- In History, switching accounts very quickly can briefly show the older account's response.
- JSON string amounts (`"10"`) are accepted, as the framework's default JSON settings allow.
- A transfer request with no ids reports "accounts must be different", because both ids default to empty.

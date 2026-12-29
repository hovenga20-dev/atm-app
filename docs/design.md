# ATM App - Design

## Intent
Web-based ATM for a single user with two bank accounts: deposit, withdraw, transfer between them, view balances and transaction history. Coding exercise judged on design/architecture; the author must be able to explain every choice.

## Goals
- Clear layering, business rules isolated and unit-tested.
- Correct money handling and consistent state (a transfer never half-applies).
- Small enough to fully understand and defend.

## Non-goals
Authentication, multiple users, currencies, overdraft, concurrency across multiple server instances, polished UX.

## Approaches considered (frontend)
- Plain HTML/JS: least to defend. Not chosen (user picked Blazor).
- **Blazor (chosen by user).**
  - A) Blazor Server, no REST API - least code. Not chosen.
  - B) **Blazor WebAssembly + REST API (chosen by user)** - real-world separation of UI and backend; costs a second project, DTOs and HTTP plumbing.
- React/Vue: second toolchain. Rejected.

## Design
**Solution layout**
- `Atm.Domain` - `Account`, `Transaction`, `TransactionType`, domain exceptions. Rules live here.
- `Atm.Application` - `IAccountRepository`, `AtmService` (Deposit, Withdraw, Transfer, GetAccounts, GetHistory).
- `Atm.Infrastructure` - `JsonAccountRepository` (single JSON file).
- `Atm.Api` - ASP.NET Core minimal API host; also serves the WASM client's static files. Endpoints: `GET /api/accounts`, `GET /api/accounts/{id}/transactions`, `POST /api/accounts/{id}/deposit`, `POST /api/accounts/{id}/withdraw`, `POST /api/transfers`. Domain exceptions map to 400 ProblemDetails.
- `Atm.Contracts` - request/response DTOs shared by the API and the client.
- `Atm.Client` - Blazor WebAssembly app: pages for Dashboard (balances), Deposit/Withdraw, Transfer, History; talks to the API via `HttpClient`.
- `Atm.Tests` - xUnit: domain rules, service flows, repository round-trip, a few API tests.

**Rules**
- Amount > 0, max 2 decimals; money is `decimal`.
- No overdraft: withdraw/transfer rejected if balance is insufficient.
- Transfer requires two different existing accounts.
- Every operation appends a `Transaction` (id, type, amount, timestamp, balanceAfter). A transfer writes two records (TransferOut / TransferIn) sharing a `TransferId`.

**Storage**
- One `data.json` holding both accounts and their transactions; seeded on first run (two accounts, e.g. Checking/Savings).
- Atomic writes (write temp file, then replace). A `SemaphoreSlim` serializes operations, so each operation is load -> mutate -> save as one unit.
- Repository sits behind an interface so a real DB can replace it.

**Errors**
Domain exceptions (`InsufficientFunds`, `InvalidAmount`, ...) become 400 ProblemDetails in the API; the client shows the message.

## Left to the builder
Page styling, seed balances, exact file location of `data.json`.

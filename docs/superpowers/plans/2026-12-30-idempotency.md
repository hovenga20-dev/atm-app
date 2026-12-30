# Idempotency (safe against double submission) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.
>
> **Supervision rule (from the user):** stop after every task, explain what was written and why, and wait for approval before the next. Test first, watch it fail for the right reason, then implement.

**Goal:** A deposit, withdrawal or transfer that is sent twice with the same key is applied once; the repeat returns the original outcome. The `Idempotency-Key` header is required on the three POST endpoints.

**Architecture:** The key is stored on the `Transaction` record, inside the same `ExecuteAsync` that moves the money, so key and effect are saved together or not at all. The existing lock serializes duplicate requests: the second one finds the first one's key. No separate store.

**Tech Stack:** unchanged (.NET 10, xUnit, Blazor WASM).

**Spec:** `docs/design.md` plus the decisions below (agreed in conversation 2026-12-30).

## Decisions (agreed)

- Header name `Idempotency-Key`, value a non-empty GUID, **required** on `POST /api/accounts/{id}/deposit`, `/withdraw` and `POST /api/transfers`. Missing or not a GUID -> 400 with a clear message.
- Same key, same operation and payload -> no second effect; returns the same status as the first call. **Decision (mine, change if you prefer):** the body of a replay shows the account's **current** balance, not the balance at the time.
- Same key but a different operation, account or amount -> **409 Conflict** (a client bug, never silently applied).
- For a transfer the key is stored on the `TransferOut` record only.
- Old `data.json` files (no key field) still load; the field is nullable.
- Client: one key per user intent. Keep the key after an unknown outcome (network failure), so a retry replays; use a new key after any definite answer (success or 4xx) or when the user changes the form.

## Global Constraints

- Existing rules unchanged: `decimal`, > 0, <= 1,000,000.00, 2 decimals, no overdraft, atomic operations.
- Dependencies keep pointing inward; no new packages.
- All existing tests keep passing (mechanical edits to pass a key are allowed).

## Review Focus

- Same key sent 8 times in parallel -> exactly one effect (Task 3).
- Same key after the server restarted (new repository instance over the same file) -> still replays (Task 3).
- A failed first attempt (e.g. insufficient funds) must NOT consume the key: a retry after fixing the cause can succeed (Task 2).
- Replay of a transfer writes one pair of records, not two (Task 2).
- Header missing, empty, `Guid.Empty`, or not a GUID -> 400 (Task 4).

---

### Task 1: Domain - key on the transaction

**Files:** Modify `src/Atm.Domain/Transaction.cs`, `src/Atm.Domain/Account.cs`, `src/Atm.Domain/DomainExceptions.cs`; Test `tests/Atm.Tests/AccountTests.cs`, `tests/Atm.Tests/JsonAccountRepositoryTests.cs`.

**Interfaces:** Produces
- `record Transaction(..., Guid? TransferId, Guid? IdempotencyKey = null)` (last parameter, optional, so old JSON still loads).
- `Account.Deposit(decimal amount, Guid? transferId = null, Guid? idempotencyKey = null)` and `Account.Withdraw(...)` likewise; the key is copied onto the recorded `Transaction`.
- `IdempotencyKeyConflictException(Guid key) : DomainException` ("This Idempotency-Key was already used for a different request.").

- [ ] **Step 1:** Write failing tests: `Deposit_WithKey_RecordsKeyOnTransaction`, `Withdraw_WithKey_RecordsKeyOnTransaction`, repository `Key_SurvivesSaveAndReload`, repository `OldFileWithoutKeyField_StillLoads` (hand-written JSON with no `idempotencyKey` property loads and the transaction's key is null).
- [ ] **Step 2:** `dotnet test` - expected: compile error / FAIL (members missing).
- [ ] **Step 3:** Implement the signatures above.
- [ ] **Step 4:** `dotnet test` - expected: all PASS.
- [ ] **Step 5:** Commit `"domain: idempotency key on transactions"`. **Stop for review.**

### Task 2: Application - replay logic

**Files:** Modify `src/Atm.Application/AtmService.cs`; Test `tests/Atm.Tests/AtmServiceTests.cs` (update existing calls to pass a key).

**Interfaces:** Consumes Task 1. Produces
- `DepositAsync(Guid accountId, decimal amount, Guid idempotencyKey)` and `WithdrawAsync(...)` -> `Task<Account>`; `TransferAsync(Guid fromId, Guid toId, decimal amount, Guid idempotencyKey)` -> `Task`.
- Inside the single `ExecuteAsync` call: find an existing transaction with this key across all accounts. None -> apply normally with the key. Found and it matches (same type, account, amount; for transfers the `TransferOut` record on `fromId` with the same amount and a `TransferIn` on `toId`) -> return without changing anything. Found but different -> throw `IdempotencyKeyConflictException`.

- [ ] **Step 1:** Write failing tests: `Deposit_SameKeyTwice_AppliesOnce_AndReturnsAccount`, `Deposit_DifferentKeys_AppliesTwice`, `Withdraw_SameKeyTwice_AppliesOnce`, `Transfer_SameKeyTwice_WritesOnePairOfRecords`, `SameKey_DifferentAmount_Throws_Conflict`, `SameKey_DifferentOperation_Throws_Conflict` (deposit then withdraw), `SameKey_DifferentAccount_Throws_Conflict`, `FailedFirstAttempt_DoesNotConsumeTheKey` (insufficient funds, then the same key succeeds after a deposit).
- [ ] **Step 2:** `dotnet test` - expected: FAIL (compile, then behavior).
- [ ] **Step 3:** Implement. Keep the lookup in one private helper.
- [ ] **Step 4:** `dotnet test` - expected: all PASS.
- [ ] **Step 5:** Commit `"application: replay requests with a known idempotency key"`. **Stop for review.**

### Task 3: Real-repository idempotency tests

**Files:** Test `tests/Atm.Tests/IdempotencyTests.cs` (real `JsonAccountRepository` on a temp file + `AtmService`). No production code expected; if a test fails, fix the cause.

- [ ] **Step 1:** Write tests: `SameKey_InParallel_HasExactlyOneEffect` (8 parallel deposits, one key; balance +amount once; one transaction), `SameKey_AfterRestart_StillReplays` (apply, build a new repository and service over the same file, send again, balance unchanged).
- [ ] **Step 2:** `dotnet test` - expected: PASS (these pin Task 2 against real storage). If one fails, that is a finding: debug, do not weaken the test.
- [ ] **Step 3:** Commit `"tests: idempotency against the real repository"`. **Stop for review.**

### Task 4: API - required header, 409, replay

**Files:** Modify `src/Atm.Api/Program.cs`, `src/Atm.Api/ApiExceptionHandler.cs`; create `src/Atm.Api/IdempotencyKeys.cs`; Test `tests/Atm.Tests/ApiTests.cs` (existing money POSTs gain the header).

**Interfaces:** Produces `IdempotencyKeys.Require(string? header) -> Guid` (throws `IdempotencyKeyRequiredException : DomainException` when missing, not a GUID, or `Guid.Empty`; message names the header and says it must be a GUID). `ApiExceptionHandler` maps `IdempotencyKeyConflictException` to 409. Endpoints read `[FromHeader(Name = "Idempotency-Key")] string? idempotencyKey`.

- [ ] **Step 1:** Write failing tests: `Deposit_WithoutKey_Returns400_NamingTheHeader`, `Deposit_KeyNotAGuid_Returns400`, `Deposit_EmptyGuidKey_Returns400`, `Deposit_SameKeyTwice_Returns200Twice_BalanceChangesOnce`, `Transfer_SameKeyTwice_Returns204Twice_MovesMoneyOnce`, `Deposit_SameKeyDifferentAmount_Returns409`, `Withdraw_FailedThenRetrySameKey_Succeeds`. Update the existing deposit/withdraw/transfer tests to send a fresh key.
- [ ] **Step 2:** `dotnet test` - expected: FAIL.
- [ ] **Step 3:** Implement the helper, the handler mapping and the endpoint parameters.
- [ ] **Step 4:** `dotnet test` - expected: all PASS.
- [ ] **Step 5:** Commit `"api: require Idempotency-Key on money endpoints"`. **Stop for review.**

### Task 5: Blazor client

**Files:** Modify `src/Atm.Client/AtmApiClient.cs`, `Pages/Operate.razor`, `Pages/Transfer.razor`; create `src/Atm.Client/IdempotentAttempt.cs`. (No automated client tests; verified by build and a manual walkthrough.)

**Interfaces:** Produces
- `AtmApiException.OutcomeUnknown` (true for network failures and timeouts, false for any server answer).
- `AtmApiClient.DepositAsync/WithdrawAsync(Guid accountId, decimal amount, Guid key)`, `TransferAsync(Guid from, Guid to, decimal amount, Guid key)`; the key goes in the `Idempotency-Key` header.
- `IdempotentAttempt { Guid KeyFor(string fingerprint); void Complete(); }`: returns the same key while the fingerprint (operation + ids + amount) is unchanged and the last attempt had an unknown outcome; a new key otherwise.
- Pages: on `OutcomeUnknown` keep the key and show "Could not confirm whether it went through. Press the button again to retry safely; it will not be applied twice."

- [ ] **Step 1:** Implement the client changes. [ ] **Step 2:** `dotnet build` and `dotnet test` - expected: succeeded, all PASS. [ ] **Step 3:** Manual check with the user: stop the server mid-request or block the call and retry (a clear manual script is given in the hand-off). [ ] **Step 4:** Commit `"client: send idempotency keys, retry safely"`. **Stop for review.**

### Task 6: README, work log, push

- [ ] Remove "No idempotency" from Known gaps; add a short "Idempotency" design bullet (header, key on the transaction, 409, replay semantics, current-balance decision); update the work-log entry and index row; `dotnet test` all green; commit; push to GitLab (normal push). **Stop.**

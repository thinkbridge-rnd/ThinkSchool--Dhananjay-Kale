# Day 2: Refresh tokens with rotation (requirement evidence)

This file maps every requirement of the Day 2 refresh-token task to the code that implements it and the automated test that proves it. Paths are relative to `Day2-JWT-Auth/`. Line numbers were checked against the source on `day17-backend-sqlserver-azure` (2026-12-26) and can shift when the code changes.

PR #4 first merged the refresh-token feature into `practice`. This branch makes it reviewable and verifiable:

- Refresh-token times now come from the injected `IClock`, so they can be tested exactly.
- New tests cover every requirement, including the A → B → C reuse scenario, the security log and SQL Server.
- A redundant transaction is removed and duplicated family-revocation code is consolidated.
- Security events have named IDs.
- Comments explain each design decision.
- This document.

## Where the implementation lives

| Area | File | Members (line) |
|---|---|---|
| Token issuing and hashing | `QuotesApi/Auth/TokenService.cs` | `RefreshTokenLifetime` (33), `Issue` (42), `HashRefreshToken` (92), `CreateRefreshToken` (102) |
| Access-token lifetime setting | `QuotesApi/Auth/JwtOptions.cs`, `QuotesApi/appsettings.json` | `AccessTokenMinutes = 15` (28), `"AccessTokenMinutes": 15` (45) |
| Access-token validation | `QuotesApi/Infrastructure/AuthenticationExtensions.cs` | `ValidateLifetime = true`, `ClockSkew = TimeSpan.Zero` (107-108) |
| Login, refresh, logout endpoints | `QuotesApi/Endpoints/AuthEndpointExtensions.cs` | `/login` (32), `/refresh` (66), `/logout` (88) |
| Token storage, rotation, reuse detection, revocation | `QuotesApi/Auth/RefreshTokenService.cs` | `StartSessionAsync` (69), `RefreshAsync` (86), `RevokeAsync` (214), `RevokeFamilyAsync` (238), security event IDs (56-61) |
| Entity | `QuotesApi/Models/RefreshToken.cs` | `Token`, `ExpiresAt`, `RevokedAt`, `ReplacedByToken`, `FamilyId`, `IsExpired`, `WasRotated`, `Revoke` |
| EF Core mapping | `QuotesApi/Data/ApplicationDbContext.cs` | `RefreshTokens` DbSet (19), `Entity<RefreshToken>` (97-120) |
| Schema (SQL Server) | `QuotesApi.SqlServerMigrations/Migrations/20261209184550_InitialSqlServer.cs` | `RefreshTokens` (77-114) |
| Contracts | `QuotesApi/Contracts/AuthContracts.cs` | `LoginResponse` (16), `RefreshRequest` (21), `RefreshResponse` (27), `LogoutRequest` (32) |

## Rotation flow

```mermaid
flowchart TD
    R[POST /api/auth/refresh<br/>raw token] --> H[hash = SHA-256 raw]
    H --> F{row with Token = hash?}
    F -- no --> U1[401]
    F -- yes --> V{RevokedAt set?}
    V -- "yes, ReplacedByToken set<br/>(already rotated = REUSE)" --> RF[revoke every active token<br/>WHERE FamilyId = family] --> L[log SECURITY EVENT 4001] --> U2[401]
    V -- "yes, no replacement<br/>(logged out)" --> U3[401]
    V -- no --> E{ExpiresAt <= now?}
    E -- yes --> U4[401]
    E -- no --> I[issue new access + refresh token<br/>same FamilyId]
    I --> T[BEGIN TRAN<br/>UPDATE old SET RevokedAt = now, ReplacedByToken = hash new<br/>WHERE Id = old AND RevokedAt IS NULL AND ExpiresAt > now]
    T -- 1 row --> N[INSERT new row: hash new, ExpiresAt = now + 7d<br/>COMMIT] --> OK[200 new pair]
    T -- "0 rows<br/>(a concurrent request won)" --> C[revoke family, log 4002, COMMIT] --> U5[401]
```

## The A → B → C reuse scenario

This is the test `AuthEndpointTests.Refresh_WhenEarlierTokenInChainIsReused_RevokesEveryTokenInFamilyAndForcesLogin`. `RefreshTokenSqlServerTests.RotationAndReuse_OnSqlServer_RevokesEveryTokenInFamily` covers the same flow in the integration project. Both run on SQL Server.

| Time (test clock) | Action | Result | Rows in family F after the step |
|---|---|---|---|
| 09:00 | login | 200, token A | A: active |
| 09:00 | second login (unrelated) | 200, token X in family G | (G: X active) |
| 10:00 | refresh with A | 200, token B | A: revoked 10:00, ReplacedBy = hash(B); B: active |
| 11:00 | refresh with B | 200, token C | B: revoked 11:00, ReplacedBy = hash(C); C: active |
| 12:00 | **refresh with A again** | **401** + SECURITY EVENT | A, B unchanged; **C: revoked 12:00**; no new row |
| 12:00 | refresh with A, B, C | 401 each | all revoked |
| 12:00 | inspect family G | | X still active |
| 12:00 | login again | 200, new family ≠ F; its refresh works | |

## Requirement to evidence

Test projects: **API** = `QuotesApi.Tests` (full HTTP pipeline on SQL Server via Testcontainers, injected `FakeClock`; needs Docker), **Unit** = `Quotes.Tests.Unit`, **SQL** = `Quotes.Tests.Integration` (SQL Server via Testcontainers; needs Docker).

| # | Requirement | Implementation | Test (class.method) | Expected behaviour | Result |
|---|---|---|---|---|---|
| 1 | Access token expires exactly 15 min after issue | `TokenService.Issue` sets `Expires = now + AccessTokenMinutes` (53, 69); validated with `ClockSkew = 0` | API `AuthEndpointTests.Login_AccessToken_ExpiresExactly15MinutesAfterIssue`; API `Login_WithValidCredentials_ReturnsTokens`; API `CreateQuote_WithExpiredToken_Returns401WithInvalidTokenChallenge`; API `CreateQuote_WithTokenExpiredSecondsAgo_Returns401BecauseClockSkewIsZero`; Unit `TokenServiceTests.Issue_FifteenMinuteOption_AccessTokenLivesExactly15Minutes` | JWT `exp - iat = 900 s`, `expires_in = 900`; a token expired only 2 s ago gets 401 (the default 5-minute skew would accept it) | Pass |
| 2 | Refresh token expires exactly 7 days after issue | `TokenService.RefreshTokenLifetime = 7 days` (33); `RefreshTokenService`: login `now + 7d` (78), rotation `now + 7d` (200), rejection `IsExpired(now)` (128) and `ExpiresAt > now` (154) | API `Login_RefreshToken_ExpiresExactlySevenDaysAfterIssue`; API `Refresh_AtSevenDayBoundary_AcceptsJustBeforeAndRejectsAtExpiry`; API `Refresh_WithValidToken_RevokesOldTokenAndStoresReplacementHash`; Unit `RefreshTokenLifetime_Default_IsSevenDays`; Unit `RefreshTokenTests.IsExpired_*` | `ExpiresAt == clock + 7d` exactly; works at 7d − 1 s, 401 at exactly 7d | Pass |
| 3 | Generated securely; only SHA-256 hash stored | `TokenService`: `CreateRefreshToken`, 64 bytes from `RandomNumberGenerator` (102), and `HashRefreshToken`, SHA-256 hex (92); `RefreshTokenService`: only `RefreshTokenHash` persisted (75, 197) | API `Login_StoresHashedRefreshTokenInDatabase`; API `Refresh_WithValidToken_RevokesOldTokenAndStoresReplacementHash`; Unit `HashRefreshToken_KnownInput_ReturnsSha256UppercaseHex`; Unit `Issue_NewSession_RefreshTokenIs64RandomBytesBase64UrlEncoded`; Unit `Issue_NewSession_ReturnsHashOfRawRefreshTokenNotRawValue`; Unit `Issue_CalledTwice_GeneratesUniqueRefreshTokens` | Stored `Token` = SHA-256(raw), 64 hex chars; no raw value in any row | Pass |
| 4 | Table has Token, UserId, ExpiresAt, RevokedAt, ReplacedByToken | SQL Server migration `InitialSqlServer` columns (82-87), including `FamilyId`; unique index on Token; foreign key to Users | The refresh-token API tests read these columns from the migrated schema (`Program.cs` → `ApplyDatabaseMigrationsAsync`); SQL `SqlServerIntegrationTests.SqlServerStartup_AppliesSqlServerMigrationSet_WithNoPendingModelChanges` | Schema applied by migrations, columns readable | Pass (SQL Server) |
| 5 | Login returns both tokens | `AuthEndpointExtensions`: `/login` returns `LoginResponse` (56) | API `Login_WithValidCredentials_ReturnsTokens` | 200 with `access_token`, `refresh_token`, `expires_in` | Pass |
| 6 | Refresh validates existence, expiry, revocation | `RefreshTokenService`: existence (100), expiry (128), revocation (108) | API `Refresh_WithUnknownToken_Returns401WithoutCreatingToken`; API `Refresh_WithExpiredPersistedToken_Returns401WithoutReplacement`; API `Refresh_AtSevenDayBoundary_...`; API `Refresh_WithLoggedOutToken_Returns401WithoutReplacement` | 401, no row created or changed | Pass |
| 7 | Successful refresh issues a new access and refresh token | `RefreshTokenService`: `Issue(user, familyId)` (141); `AuthEndpointExtensions`: `RefreshResponse` (78) | API `Refresh_WithValidToken_RevokesOldTokenAndStoresReplacementHash` (the new access token creates a quote: 201); API `Refresh_WithValidToken_RotatesRefreshToken` | Both tokens differ from the old ones and work | Pass |
| 8 | Previous refresh token is revoked | `RefreshTokenService`: conditional `ExecuteUpdateAsync` sets `RevokedAt` in a transaction (147-161), committed after the replacement is saved (204) | API `Refresh_WithValidToken_RevokesOldTokenAndStoresReplacementHash`; API `RefreshTokenRaceTests.Refresh_WhenAnotherRequestConsumesToken_RejectsAndRevokesFamily`; SQL `ConcurrentRefreshWithSameToken_OnSqlServer_OnlyOneWinsAndFamilyIsRevoked` | `old.RevokedAt == rotation time`; a token is redeemed at most once | Pass (SQL Server) |
| 9 | `ReplacedByToken` holds the replacement's hash | `RefreshTokenService`: `SetProperty(ReplacedByToken, tokens.RefreshTokenHash)` (158-160) | API `Refresh_WithValidToken_RevokesOldTokenAndStoresReplacementHash`; API `Refresh_WhenEarlierTokenInChainIsReused_...` (chain links) | `old.ReplacedByToken == SHA-256(new raw)`; the raw value is never stored | Pass |
| 10 | Logout revokes the refresh token | `/logout` → `RefreshTokenService.RevokeAsync` → `token.Revoke(clock now)` (226) | API `Logout_WithValidToken_RevokesTokenAndRejectsReplay`; API `Logout_StampsRevokedAtFromClock`; API `Refresh_WithLoggedOutToken_...`; API `Logout_WithUnknownToken_...` | `RevokedAt == clock`, no replacement; refresh and a second logout get 401 | Pass |
| 11 | Reuse of an already-replaced token is detected | `RefreshTokenService`: `IsRevoked` and `WasRotated` (108-115); concurrent case `consumed == 0` and `ReplacedByToken` set (164-178) | API `Refresh_WhenOldTokenIsReused_RevokesTokenFamily`; API `Refresh_WhenEarlierTokenInChainIsReused_...`; API `RefreshTokenRaceTests.Refresh_WhenAnotherRequestConsumesToken_...` | 401 and family revocation | Pass |
| 12 | Whole family revoked, all generations | `RefreshTokenService.RevokeFamilyAsync` (238): one `UPDATE ... WHERE FamilyId = @f AND RevokedAt IS NULL` | API `Refresh_WhenEarlierTokenInChainIsReused_...`; SQL `RotationAndReuse_OnSqlServer_...` | Every row of family F revoked; A and B keep their rotation times, C is stamped at the reuse time | Pass (SQL Server) |
| 13 | No token of the revoked family is usable | `RefreshTokenService`: reuse is rejected and issues nothing (124); revoked tokens are rejected (108-111); the endpoint returns 401 | API `Refresh_WhenEarlierTokenInChainIsReused_...` (A, B, C each 401; row count unchanged) | 401 for every family token | Pass |
| 14 | An unrelated family is unaffected | `RefreshTokenService`: the revocation is scoped by `FamilyId` (244) | API `Refresh_WhenEarlierTokenInChainIsReused_...` (X stays active); SQL `RotationAndReuse_OnSqlServer_...` (X still refreshes) | other family still active | Pass (SQL Server) |
| 15 | Security event logged without secrets | `RefreshTokenService`: `LogWarning(RefreshTokenReuseDetected = 4001, "SECURITY EVENT: ... UserId, FamilyId")` (118), category `RefreshTokenSecurity` (53); concurrent variant 4002 (180) | API `SerilogCorrelationTests.RefreshTokenReuse_LogsSecurityEventWithUserAndFamily`; API `Logs_DoNotContainPasswordsTokensOrQuoteText` | Exactly one Warning with EventId 4001, UserId, FamilyId and the request's correlation id; none for a normal rotation; neither the raw token nor its hash appears | Pass |

## Design decisions

- **Clock.** Login, refresh and logout read the injected `IClock` (`SystemClock` in production) for `ExpiresAt` and `RevokedAt`, so tests control time exactly. The JWT's own `iat`/`exp` stay on system time on purpose: the bearer handler validates lifetime against system time, and a different clock would make access tokens invalid on arrival.
- **Atomic single use.** The old token is consumed with a conditional UPDATE (`RevokedAt IS NULL AND ExpiresAt > now`), and the replacement is inserted in the same transaction. If two requests race, only one UPDATE affects the row. The loser sees 0 rows, finds `ReplacedByToken` set, and treats it as reuse.
- **Family revocation.** One set-based UPDATE that touches only still-active rows, so the rotation chain (`RevokedAt`, `ReplacedByToken`) stays intact for auditing. In the plain reuse path it is a single statement and needs no explicit transaction (the earlier one-statement transaction was removed). In the concurrent path it runs inside the rotation transaction.
- **Security log.** It contains UserId, FamilyId, an EventId (4001 reuse, 4002 concurrent reuse) and the request correlation id. It never contains the raw token or its hash.

## How the tests were checked to catch regressions (historical)

These observations are from an earlier test run. The failures were caused on purpose by temporary changes, and the counts reflect the tests that existed then. They are not current failures or current test counts; see the results after the move to SQL Server only for those.

Each change was applied temporarily, the tests were run, and the file was restored to an identical hash:
- Family revocation disabled: 3 reuse tests failed.
- Raw token written to `ReplacedByToken`: 2 rotation tests failed.
- `ClockSkew = TimeSpan.Zero` removed: `CreateQuote_WithTokenExpiredSecondsAgo_Returns401BecauseClockSkewIsZero` failed, while the older 5-minutes-expired test still passed.

The SQL Server concurrency test was checked to see which path it exercises. In every one of its 5 rounds the server logged `SECURITY EVENT: Concurrent refresh token reuse detected` (EventId 4002), so the two requests really did race in the database and the conditional UPDATE decided the winner.

## How to run

```sh
dotnet test Day2-JWT-Auth/QuotesApi.Tests             # requires Docker
dotnet test Day2-JWT-Auth/Quotes.Tests.Unit
dotnet test Day2-JWT-Auth/Tests.Domain
dotnet test Day2-JWT-Auth/Quotes.Tests.Integration   # requires Docker
```

Refresh-token tests only:

```sh
dotnet test Day2-JWT-Auth/QuotesApi.Tests --filter "FullyQualifiedName~AuthEndpointTests|FullyQualifiedName~RefreshTokenRaceTests|FullyQualifiedName~RefreshTokenReuse"
dotnet test Day2-JWT-Auth/Quotes.Tests.Unit --filter "FullyQualifiedName~TokenServiceTests|FullyQualifiedName~RefreshTokenTests"
dotnet test Day2-JWT-Auth/Quotes.Tests.Integration --filter "FullyQualifiedName~RefreshTokenSqlServerTests|FullyQualifiedName~RefreshTokenServiceTests|FullyQualifiedName~RefreshTokenIntegrationTests"
```

## Results after the move to SQL Server only (2026-12-26)

SQLite, its migrations and its packages have been removed, so every test that stores data runs on SQL Server.

| Project | Passed | Failed | Skipped |
|---|---|---|---|
| QuotesApi.Tests | 157 | 0 | 0 |
| Quotes.Tests.Integration | 127 | 0 | 0 |
| Quotes.Tests.Unit | 79 | 0 | 0 |
| Tests.Domain | 48 | 0 | 0 |

## Original results (2026-12-20, historical)

At that time `QuotesApi.Tests` still ran on in-memory SQLite, and only the SQL Server tests used a container.

Run with Docker Desktop (engine 29.10.1, Linux containers) running, so the Testcontainers SQL Server tests executed against `mcr.microsoft.com/mssql/server:2022-latest`.

| Project | Passed | Failed | Skipped |
|---|---|---|---|
| QuotesApi.Tests | 116 | 0 | 0 |
| Quotes.Tests.Unit | 46 | 0 | 0 |
| Tests.Domain | 48 | 0 | 0 |
| Quotes.Tests.Integration (includes 3 SQL Server tests) | 21 | 0 | 0 |

`RefreshTokenSqlServerTests` was also run 5 more times in a row to check that the concurrency test is not flaky: 10 of 10 passed.

## Known limitations (by design)

- **Issued access tokens stay valid.** They are stateless JWTs. After a family is revoked, an access token that was already issued keeps working until it expires, at most 15 minutes later. Refresh is blocked right away.
- **Logout is per session.** It revokes the presented refresh token only, not its family or other sessions.
- **Logout racing a refresh.** Logout updates a tracked entity. If a refresh rotates the same token between logout's read and its save, logout overwrites `RevokedAt` with its own time. The token stays revoked and `ReplacedByToken` is kept, so security is unaffected.

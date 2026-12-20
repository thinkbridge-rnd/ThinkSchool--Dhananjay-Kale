# Why a Rich Domain Model for Quote?

The old `Quote` had public setters, so its rules depended on every caller remembering them. Now the entity guards itself: private setters, no public constructor, and `Quote.Create(author, text)` as the only entry point. Invariants belong in the entity because every path (endpoint, repository, future import job) has to go through it.

`Create` returns `Success(Quote)` or `Failure(QuoteError)`. A failure holds no `Quote`, so nothing invalid can reach `SaveChangesAsync`. The endpoint maps `QuoteError` to a 400 `ValidationProblem`.

`Text` has no public setter and no method that writes it, so a typo fix to the author can never rewrite what someone actually said. `Delete()` sets `IsDeleted` instead of removing the row. Reads hide the quote, but it stays for audit and recovery, and deleting twice is harmless.

**Bug prevented:** with the anemic model, a `PUT` handler that copied `request.Text` onto the entity would silently replace a saved quote. Now `PUT /api/quotes/{id}` with `"text": "Tampered"` changes only the author (covered by a test).

**What I learned:** the `[StringLength]` attributes on the request DTOs were rejecting long input before the domain ran, with a different message. I removed them, so the limits now exist once (`Quote.AuthorMaxLength`/`TextMaxLength`). A rule is only real if it has exactly one copy, proven by 1/200/201 boundary tests.

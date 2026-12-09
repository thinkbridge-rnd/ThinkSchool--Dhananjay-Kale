# Why: Quote Refactor

In Day 2, I changed the `Quote` entity from a simple class with properties into a class that controls its own rules.

Earlier, any part of the application could change the quote's Author or Text. This could cause invalid data or unwanted changes.

Now, `Quote.Create(author, text)` is used to create a quote. It checks that Author has 1–200 characters and Text has 1–1000 characters. If the data is invalid, it returns an error.

Once a quote is created, its Text cannot be changed. Only its Author can be updated. When a quote is deleted, it is not removed from the database. Instead, `IsDeleted` is set to true.

For example, earlier, a PUT request could change the Text of an existing quote by mistake. Now, the API only updates the Author, so the original Text stays safe.

I also added tests to check valid data, invalid data, text protection, and soft deletion.

I kept the existing Collection and CancellationToken code unchanged.

**Test Results:**
- Tests.Domain: 48 passed
- QuotesApi.Tests: 42 passed

The rich model keeps the rules in one place and helps prevent unwanted changes to quotes.
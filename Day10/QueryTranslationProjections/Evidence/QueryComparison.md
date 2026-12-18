
# EF Core Query Translation and Projection Evidence

## 1. Full Entity Query

- Retrieves all mapped Quote properties.
- Columns selected: Id, Author, CreatedAt, Text.
- Five records returned.

## 2. DTO Projection

- Uses Select() to create QuoteSummaryDto.
- Columns selected: Author, CreatedAt.
- Id and Text are not retrieved.
- Five records returned.

## 3. Accidental Client-Side Evaluation

### Before

- ToListAsync() materializes all five records.
- Filtering using IsAuthorStartingWithA() happens in .NET.
- SQL has no WHERE clause.
- Five records loaded; three remain after filtering.

### After

- Filtering is performed using IQueryable.Where().
- StartsWith("A") is translated into SQL LIKE 'A%'.
- Only three matching records are returned by SQLite.

## 4. Conclusion

DTO projection reduces unnecessary column retrieval.

Applying translatable filters before materialization allows the database to perform filtering instead of loading unnecessary records into application memory.

EF Core throws when an untranslatable expression is used in a Where() expression; it does not silently move that filter to client evaluation.

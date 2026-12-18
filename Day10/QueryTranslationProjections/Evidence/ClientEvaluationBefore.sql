-- All five records are loaded from the database.
-- Filtering happens in .NET after ToListAsync().
-- There is no WHERE clause in this SQL.

SELECT "q"."Id", "q"."Author", "q"."CreatedAt", "q"."Text"
FROM "Quotes" AS "q"
ORDER BY "q"."Id"
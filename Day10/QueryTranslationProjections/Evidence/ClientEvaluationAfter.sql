SELECT "q"."Id", "q"."Author", "q"."CreatedAt", "q"."Text"
FROM "Quotes" AS "q"
WHERE "q"."Author" LIKE 'A%'
ORDER BY "q"."Id"
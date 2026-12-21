
USE ThinkSchoolDay8;
GO

/*
    DAY 8 - COVERING INDEXES AND INCLUDED COLUMNS

    Table: dbo.SalesRecords
    Test CustomerId: 424

    Objective:
    1. Observe the Key Lookup before creating a covering index.
    2. Create a covering non-clustered index.
    3. Compare read performance.
    4. Inspect index storage.
    5. Evaluate index usage and redundancy.
*/

SET NOCOUNT ON;
GO

------------------------------------------------------------
-- 1. ENABLE PERFORMANCE STATISTICS
------------------------------------------------------------

SET STATISTICS IO ON;
SET STATISTICS TIME ON;
GO

------------------------------------------------------------
-- 2. BEFORE: QUERY WITHOUT THE COVERING INDEX
------------------------------------------------------------

-- Remove the covering index if it already exists.
-- This allows the baseline test to use the original index.

DROP INDEX IF EXISTS
    IX_SalesRecords_CustomerId_Covering
ON dbo.SalesRecords;
GO

-- Use the required columns instead of SELECT *.

SELECT
    CustomerId,
    OrderDate,
    ProductName,
    Amount,
    City,
    Status
FROM dbo.SalesRecords
WHERE CustomerId = 424;
GO

------------------------------------------------------------
-- 3. CREATE THE COVERING INDEX
------------------------------------------------------------

CREATE NONCLUSTERED INDEX
    IX_SalesRecords_CustomerId_Covering
ON dbo.SalesRecords (CustomerId)
INCLUDE
(
    OrderDate,
    ProductName,
    Amount,
    City,
    Status
);
GO

------------------------------------------------------------
-- 3A. VERIFY THE COVERING INDEX
------------------------------------------------------------

SELECT
    i.name AS IndexName,
    c.name AS ColumnName,
    ic.key_ordinal AS KeyOrdinal,
    ic.is_included_column AS IsIncludedColumn
FROM sys.indexes AS i
INNER JOIN sys.index_columns AS ic
    ON i.object_id = ic.object_id
    AND i.index_id = ic.index_id
INNER JOIN sys.columns AS c
    ON ic.object_id = c.object_id
    AND ic.column_id = c.column_id
WHERE i.object_id = OBJECT_ID('dbo.SalesRecords')
  AND i.name = 'IX_SalesRecords_CustomerId_Covering'
ORDER BY
    ic.key_ordinal,
    ic.index_column_id;
GO

------------------------------------------------------------
-- 4. AFTER: QUERY USING THE COVERING INDEX
------------------------------------------------------------

SELECT
    CustomerId,
    OrderDate,
    ProductName,
    Amount,
    City,
    Status
FROM dbo.SalesRecords
WHERE CustomerId = 424;
GO

SET STATISTICS IO OFF;
SET STATISTICS TIME OFF;
GO

------------------------------------------------------------
-- 5. INDEX STORAGE ANALYSIS
------------------------------------------------------------

SELECT
    i.name AS IndexName,
    SUM(ps.row_count) AS TotalRows,
    SUM(ps.reserved_page_count) AS ReservedPages,
    CAST(
        SUM(ps.reserved_page_count) * 8.0 / 1024
        AS DECIMAL(10, 2)
    ) AS ReservedSizeMB,
    SUM(ps.used_page_count) AS UsedPages,
    CAST(
        SUM(ps.used_page_count) * 8.0 / 1024
        AS DECIMAL(10, 2)
    ) AS UsedSizeMB
FROM sys.dm_db_partition_stats AS ps
INNER JOIN sys.indexes AS i
    ON ps.object_id = i.object_id
    AND ps.index_id = i.index_id
WHERE ps.object_id = OBJECT_ID('dbo.SalesRecords')
  AND i.name IN
  (
      'IX_SalesRecords_CustomerId',
      'IX_SalesRecords_CustomerId_Covering'
  )
GROUP BY i.name
ORDER BY i.name;
GO

------------------------------------------------------------
-- 6. INDEX USAGE AND REDUNDANCY ANALYSIS
------------------------------------------------------------

SELECT
    i.name AS IndexName,
    COALESCE(us.user_seeks, 0) AS UserSeeks,
    COALESCE(us.user_scans, 0) AS UserScans,
    COALESCE(us.user_lookups, 0) AS UserLookups,
    COALESCE(us.user_updates, 0) AS UserUpdates
FROM sys.indexes AS i
LEFT JOIN sys.dm_db_index_usage_stats AS us
    ON i.object_id = us.object_id
    AND i.index_id = us.index_id
    AND us.database_id = DB_ID()
WHERE i.object_id = OBJECT_ID('dbo.SalesRecords')
  AND i.name IN
  (
      'IX_SalesRecords_CustomerId',
      'IX_SalesRecords_CustomerId_Covering'
  )
ORDER BY i.name;
GO

------------------------------------------------------------
-- 7. WRITE-SIDE MAINTENANCE TEST
------------------------------------------------------------

-- The controlled write tests are in two separate scripts:
--
-- WriteMaintenance_WithCoveringIndex.sql
--     Creates the covering index if it does not exist.
-- WriteMaintenance_WithoutCoveringIndex.sql
--     Drops the covering index and leaves it dropped.
--
-- Each script runs the same UPDATE of Amount five times for
-- CustomerId 424. Each run updates 100 rows inside a
-- transaction and rolls it back to preserve the original data.
--
-- Each script compares sys.dm_db_index_operational_stats
-- counters from before and after the five runs.
--
-- Their Messages outputs are preserved in:
--
-- Evidence/WriteMaintenance_WithCoveringIndex.txt
-- Evidence/WriteMaintenance_WithoutCoveringIndex.txt

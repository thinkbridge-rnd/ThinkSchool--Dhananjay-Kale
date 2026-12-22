
USE ThinkSchoolDay8;
GO

SET NOCOUNT ON;

------------------------------------------------------------
-- 1. ENSURE THE COVERING INDEX EXISTS
------------------------------------------------------------

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.SalesRecords')
      AND name = 'IX_SalesRecords_CustomerId_Covering'
)
BEGIN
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
END;
GO

------------------------------------------------------------
-- 2. ENABLE PERFORMANCE STATISTICS
------------------------------------------------------------

SET STATISTICS IO ON;
SET STATISTICS TIME ON;
GO

------------------------------------------------------------
-- 3. CAPTURE INDEX OPERATIONAL COUNTERS BEFORE TEST
------------------------------------------------------------

IF OBJECT_ID('tempdb..#BeforeStats') IS NOT NULL
    DROP TABLE #BeforeStats;

CREATE TABLE #BeforeStats
(
    IndexId INT,
    IndexName SYSNAME,
    LeafInsertCount BIGINT,
    LeafUpdateCount BIGINT,
    LeafDeleteCount BIGINT,
    LeafAllocationCount BIGINT
);

INSERT INTO #BeforeStats
SELECT
    i.index_id,
    i.name,
    COALESCE(os.leaf_insert_count, 0),
    COALESCE(os.leaf_update_count, 0),
    COALESCE(os.leaf_delete_count, 0),
    COALESCE(os.leaf_allocation_count, 0)
FROM sys.indexes AS i
OUTER APPLY sys.dm_db_index_operational_stats
(
    DB_ID(),
    OBJECT_ID(N'dbo.SalesRecords'),
    i.index_id,
    NULL
) AS os
WHERE i.object_id = OBJECT_ID(N'dbo.SalesRecords')
  AND i.index_id > 0;
GO

------------------------------------------------------------
-- 4. REPEAT THE SAME UPDATE FIVE TIMES
--    EACH TRANSACTION IS ROLLED BACK
------------------------------------------------------------

DECLARE @Run INT = 1;
DECLARE @RowsAffected INT;

WHILE @Run <= 5
BEGIN
    BEGIN TRANSACTION;

    UPDATE dbo.SalesRecords
    SET Amount = Amount + 0.01
    WHERE CustomerId = 424;

    SET @RowsAffected = @@ROWCOUNT;

    ROLLBACK TRANSACTION;

    PRINT CONCAT(
        'Run ',
        @Run,
        ': ',
        @RowsAffected,
        ' rows updated and rolled back.'
    );

    SET @Run = @Run + 1;
END;
GO

------------------------------------------------------------
-- 5. CAPTURE INDEX OPERATIONAL COUNTERS AFTER TEST
------------------------------------------------------------

IF OBJECT_ID('tempdb..#AfterStats') IS NOT NULL
    DROP TABLE #AfterStats;

CREATE TABLE #AfterStats
(
    IndexId INT,
    IndexName SYSNAME,
    LeafInsertCount BIGINT,
    LeafUpdateCount BIGINT,
    LeafDeleteCount BIGINT,
    LeafAllocationCount BIGINT
);

INSERT INTO #AfterStats
SELECT
    i.index_id,
    i.name,
    COALESCE(os.leaf_insert_count, 0),
    COALESCE(os.leaf_update_count, 0),
    COALESCE(os.leaf_delete_count, 0),
    COALESCE(os.leaf_allocation_count, 0)
FROM sys.indexes AS i
OUTER APPLY sys.dm_db_index_operational_stats
(
    DB_ID(),
    OBJECT_ID(N'dbo.SalesRecords'),
    i.index_id,
    NULL
) AS os
WHERE i.object_id = OBJECT_ID(N'dbo.SalesRecords')
  AND i.index_id > 0;
GO

------------------------------------------------------------
-- 6. DISPLAY THE COUNTER DIFFERENCES
------------------------------------------------------------

SELECT
    b.IndexName,
    a.LeafInsertCount - b.LeafInsertCount
        AS LeafInsertDelta,
    a.LeafUpdateCount - b.LeafUpdateCount
        AS LeafUpdateDelta,
    a.LeafDeleteCount - b.LeafDeleteCount
        AS LeafDeleteDelta,
    a.LeafAllocationCount - b.LeafAllocationCount
        AS LeafAllocationDelta
FROM #BeforeStats AS b
INNER JOIN #AfterStats AS a
    ON b.IndexId = a.IndexId
ORDER BY b.IndexName;
GO

------------------------------------------------------------
-- 7. VERIFY ORIGINAL DATA REMAINS UNCHANGED
------------------------------------------------------------

SELECT
    COUNT(*) AS MatchingRows,
    MIN(Amount) AS MinimumAmount,
    MAX(Amount) AS MaximumAmount
FROM dbo.SalesRecords
WHERE CustomerId = 424;
GO

SET STATISTICS IO OFF;
SET STATISTICS TIME OFF;
GO

DROP TABLE #BeforeStats;
DROP TABLE #AfterStats;
GO

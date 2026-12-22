# Day 8 – Covering Indexes with Included Columns

## 1. Task Objective

The objective of this task is to understand and implement a covering nonclustered index in SQL Server using included columns.

This task demonstrates:

- How a covering index works.
- How included columns help SQL Server retrieve query results without requiring an additional Key Lookup.
- How to compare query performance before and after creating a covering index.
- How to measure index storage consumption.
- How to inspect index usage statistics.
- How to evaluate whether an existing nonclustered index is redundant.
- How additional indexes affect write-side maintenance.

## 2. Repository and PR Details

| Detail             | Information                                                                                                                      |
| ------------------ | -------------------------------------------------------------------------------------------------------------------------------- |
| Repository         | [https://github.com/thinkbridge-rnd/ThinkSchool--Dhananjay-Kale](https://github.com/thinkbridge-rnd/ThinkSchool--Dhananjay-Kale) |
| Task               | Day 8 – Covering Indexes with Included Columns                                                                                   |
| Working branch     | `day8-covering-indexes-review-improvements`                                                                                      |
| Target branch      | `practice`                                                                                                                       |
| Original task PR   | #23 (merged)                                                                                                                     |
| Review PR          | #25 (merged)                                                                                                                     |
| Database           | `ThinkSchoolDay8`                                                                                                                |
| Table              | `dbo.SalesRecords`                                                                                                               |

The original task implementation was submitted through PR #23. The first round of review improvements was merged through PR #25. The current corrections are being prepared on the working branch mentioned above and have not yet been submitted in a PR.

## 3. File and Folder Structure

```text
Day8/
└── CoveringIndexesIncludedColumns/
    │
    ├── CoveringIndex.sql
    │
    ├── README.md
    │
    ├── Results.txt
    │
    ├── WriteMaintenance_WithoutCoveringIndex.sql
    │
    ├── WriteMaintenance_WithCoveringIndex.sql
    │
    └── Evidence/
        │
        ├── Before_CoveringIndex_Plan.png
        ├── After_CoveringIndex_Plan.png
        ├── Before_LogicalReads.png
        ├── After_LogicalReads.png
        ├── WriteMaintenance_WithCoveringIndex.txt
        └── WriteMaintenance_WithoutCoveringIndex.txt
```

### File Responsibilities

| File                                        | Purpose                                                                                                               |
| ------------------------------------------- | --------------------------------------------------------------------------------------------------------------------- |
| `CoveringIndex.sql`                         | Runs the baseline query, creates the covering index, verifies its columns, and collects storage and usage statistics. |
| `WriteMaintenance_WithoutCoveringIndex.sql` | Measures index-maintenance activity when the covering index is absent.                                                |
| `WriteMaintenance_WithCoveringIndex.sql`    | Measures index-maintenance activity when the covering index is present.                                               |
| `Results.txt`                               | Contains query performance, index usage, storage, and write-maintenance results.                                      |
| `README.md`                                 | Documents the implementation, queries, observations, and conclusions.                                                 |
| `Evidence/`                                 | Stores execution plans, logical-read screenshots, and write-maintenance output.                                       |

## 4. Implementation and SQL Query Explanation

### 4.1 Baseline Query – Before Creating the Covering Index

```sql
SELECT
    CustomerId,
    OrderDate,
    ProductName,
    Amount,
    City,
    Status
FROM dbo.SalesRecords
WHERE CustomerId = 424;
```

**Explanation:**

- Retrieves the required columns from `SalesRecords`.
- Filters records using `CustomerId = 424`.
- Uses explicit column selection instead of `SELECT *`.
- Establishes the baseline performance before creating the covering index.

The existing `IX_SalesRecords_CustomerId` index can help locate matching CustomerId records. However, the query also needs other columns that are not stored in that index.

SQL Server therefore uses a Key Lookup to retrieve the remaining columns from the clustered index.

The actual execution plan (`Evidence/Before_CoveringIndex_Plan.png`) confirms this. It shows an Index Seek, a Key Lookup with 99% of the estimated cost, and a Nested Loops join.

### 4.2 Creating the Covering Index

```sql
CREATE NONCLUSTERED INDEX IX_SalesRecords_CustomerId_Covering
ON dbo.SalesRecords (CustomerId)
INCLUDE
(
    OrderDate,
    ProductName,
    Amount,
    City,
    Status
);
```

**Explanation:**

- `CustomerId` is the key column because it is used in the WHERE condition.
- `INCLUDE` stores the additional columns needed by the SELECT query.
- The index contains all the columns required by the query.
- SQL Server can retrieve the requested data directly from the nonclustered index for this query.

This is called a covering index because the index contains all the columns required by the query.

### 4.3 Query – After Creating the Covering Index

```sql
SELECT
    CustomerId,
    OrderDate,
    ProductName,
    Amount,
    City,
    Status
FROM dbo.SalesRecords
WHERE CustomerId = 424;
```

**Explanation:**

The same query is executed again after creating the covering index.

The purpose is to compare the execution plan and logical reads before and after the index creation.

The actual execution plan (`Evidence/After_CoveringIndex_Plan.png`) shows a single Index Seek on `IX_SalesRecords_CustomerId_Covering` that returns all six columns. The Key Lookup and the Nested Loops join are eliminated.

### 4.4 Verifying Index Key and Included Columns

The implementation inspects SQL Server system catalog views:

- `sys.indexes`
- `sys.index_columns`
- `sys.columns`

These views are used to verify:

- Whether the covering index exists.
- Which column is the index key.
- Which columns are included.
- Whether the index definition matches the intended query.

### 4.5 Measuring Index Storage

The implementation uses `sys.dm_db_partition_stats` to inspect the page allocation and storage consumption of the indexes.

The important measurements are:

- Reserved pages: total pages reserved for the index.
- Used pages: pages currently used by the index.
- Storage in MB: page counts converted into megabytes.

This helps evaluate the additional storage required by the covering index.

### 4.6 Checking Index Usage Statistics

The implementation uses `sys.dm_db_index_usage_stats` to inspect:

- User seeks.
- User scans.
- User lookups.
- User updates.

These counters help determine how frequently SQL Server uses an index and how often it is maintained.

The statistics are cumulative and depend on workload and SQL Server uptime. They should not be treated as permanent historical usage records.

## 5. Test Results and Observations

### 5.1 Query Performance

These values come from `Evidence/Before_LogicalReads.png` and `Evidence/After_LogicalReads.png`.

| Metric             |  Before |      After |
| ------------------ | ------: | ---------: |
| Matching rows      |     100 |        100 |
| Logical reads      |     579 |          4 |
| Physical reads     |       3 |          2 |
| Read-ahead reads   |     104 |          1 |
| CPU time           |    0 ms |       0 ms |
| Elapsed time       |  307 ms |      64 ms |
| Key Lookup in plan | Present | Eliminated |

Logical reads decreased by 575, approximately 99.3%. This matches the plan change: SQL Server no longer looks up each of the 100 rows in the clustered index.

Each figure comes from a single execution. Physical reads and elapsed time vary with cache state and system workload, so they should not be treated as proof of improvement on their own.

### 5.2 Index Storage Comparison

Previously recorded storage measurements (result-grid evidence: PENDING):

| Index                                 | Reserved Pages | Used Pages | Reserved Storage | Used Storage |
| ------------------------------------- | -------------: | ---------: | ---------------: | -----------: |
| `IX_SalesRecords_CustomerId`          |            273 |        189 |          2.13 MB |      1.48 MB |
| `IX_SalesRecords_CustomerId_Covering` |            969 |        891 |          7.57 MB |      6.96 MB |

The covering index uses more storage because it stores additional included columns.

The additional storage is approximately:

- Reserved: 5.44 MB.
- Used: 5.48 MB.

The covering index reserves approximately 3.55 times the storage of the original index (969 / 273 pages).

### 5.3 Index Usage and Redundancy Analysis

Previously recorded usage statistics (result-grid evidence: PENDING):

| Index                                 | User Seeks | User Scans | User Lookups | User Updates |
| ------------------------------------- | ---------: | ---------: | -----------: | -----------: |
| `IX_SalesRecords_CustomerId`          |          4 |          0 |            0 |            0 |
| `IX_SalesRecords_CustomerId_Covering` |          1 |          0 |            0 |            0 |

The two indexes overlap: both have CustomerId as their only key column, so the covering index can also serve queries that the original index serves.

Potential advantages of the narrower original index:

- It uses 189 pages instead of 891, so scans and range reads that need only CustomerId (and RecordId) read fewer pages and use less buffer cache.
- It needs no maintenance when only `Amount` or another non-key column changes.

The usage statistics alone do not prove that the original index is necessary. The counters do not identify which queries caused the 4 seeks, and these may include baseline runs made before the covering index existed. They do not prove that the index is redundant either.

**Decision:** Retain the original `IX_SalesRecords_CustomerId` index. A longer observation period with representative workload data is needed to determine its value.

### 5.4 Write-Maintenance Comparison

Five update-and-rollback runs of this query were executed in each configuration. Each run affected 100 rows.

```sql
UPDATE dbo.SalesRecords
SET Amount = Amount + 0.01
WHERE CustomerId = 424;
```

**Leaf update counter deltas** from `sys.dm_db_index_operational_stats` (result-grid evidence: PENDING). Source output not saved; values were recorded during execution.

| Index                                 | Without Covering Index | With Covering Index |
| ------------------------------------- | ---------------------: | ------------------: |
| `CX_SalesRecords_RecordId`            |                    500 |                 500 |
| `IX_SalesRecords_CustomerId`          |                      0 |                   0 |
| `IX_SalesRecords_OrderDate`           |                    500 |                 500 |
| `IX_SalesRecords_CustomerId_Covering` |            Not present |                 500 |

**Observations:**

- The clustered index recorded 500 leaf updates in both configurations.
- The OrderDate index recorded 500 leaf updates in both configurations.
- The original CustomerId index recorded zero leaf updates in both configurations.
- The covering index recorded 500 leaf updates when present.
- The additional maintenance activity is expected because `Amount` is an included column in the covering index. Each update must change the covering-index row as well as the clustered-index row.
- These counters measure logical index activity. They do not measure physical disk writes.

**Logical reads per UPDATE run**, from the captured Messages output:

| Run | With covering index | Without covering index |
|---:|---:|---:|
| 1 | 1,180 | 1,202 |
| 2 | 1,240 | 917 |
| 3 | 1,210 | 917 |
| 4 | 1,210 | 917 |
| 5 | 1,211 | 917 |

Run 1 was affected by a cold cache in both tests. In runs 2 to 5, the covering index added about 301 logical reads per UPDATE (approximately 33%).

**OrderDate index definition discrepancy**

The repository and the live database define `IX_SalesRecords_OrderDate` differently:

| Source | Key column | Included columns |
|---|---|---|
| `Day8/ClusteredVsNonClusteredIndexes/Indexes.sql` | OrderDate | None |
| Live `ThinkSchoolDay8` database (catalog views, checked 2026-12-16) | OrderDate | CustomerId, ProductName, Amount, City, Status |

The live index includes Amount, which is consistent with its recorded 500 leaf updates. With the repository definition, updating Amount would not be expected to change this index.

**Status: UNRESOLVED.** `Indexes.sql` has not been changed. A database rebuilt from the repository scripts is therefore expected to show a different OrderDate result.

### 5.5 Data Verification After Write Tests

Result-grid evidence: PENDING. Source output not saved; values were recorded during execution.

| Verification   | Without Covering Index | With Covering Index |
| -------------- | ---------------------: | ------------------: |
| Matching rows  |                    100 |                 100 |
| Minimum Amount |                  12.08 |               12.08 |
| Maximum Amount |                 992.08 |              992.08 |

The matching row count and amount range remained the same in both tests, which is consistent with the update transactions being rolled back. The captured Messages output also reports each run as rolled back.

## 6. Evidence Files

The following evidence is maintained in the `Evidence` folder:

- `Before_CoveringIndex_Plan.png` – execution plan before creating the covering index, showing the Key Lookup.
- `After_CoveringIndex_Plan.png` – execution plan after creating the covering index, with the Key Lookup eliminated.
- `Before_LogicalReads.png` – 579 logical reads before index creation.
- `After_LogicalReads.png` – 4 logical reads after index creation.
- `WriteMaintenance_WithCoveringIndex.txt` – SSMS Messages output with the covering index.
- `WriteMaintenance_WithoutCoveringIndex.txt` – SSMS Messages output without the covering index.

**PENDING evidence:** the result grids for index columns, storage, usage statistics, write-test counter deltas, and data verification have not been saved. The live `IX_SalesRecords_OrderDate` definition is also PENDING: it was observed through a read-only catalog query, but the query output was not saved.

## 7. Final Conclusion

The before plan contains a Key Lookup. The after plan eliminates it by retrieving all required columns directly from the covering index, and logical reads decreased from 579 to 4.

However, the covering index also introduces additional storage overhead, and write-maintenance overhead when its key or included columns are updated.

The original CustomerId index was retained. The available usage statistics do not establish whether it is necessary or redundant.

The final decision to use a covering index should consider:

- Query read performance.
- Index storage consumption.
- Write frequency.
- Included-column update frequency.
- Overall workload requirements.

This task demonstrates the trade-off between read optimization and the additional storage and maintenance cost of covering indexes.

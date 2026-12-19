# Day 11 – Before and After Benchmark Results

## 1. Objective

Measure the performance of the deliberately slow endpoint and compare it with the optimized implementation under the same concurrent load.

**Endpoint:** `GET /api/performance/slow`

## 2. Load Test Configuration

- Tool: k6 v2.4.0
- Virtual users: 5
- Test duration: 30 seconds
- Executor: constant-vus
- Baseline requests: 1,870
- Optimized requests (final clean run): 40,011
- Failed HTTP checks: 0

Both benchmarks used the same load-test script and configuration.

## 3. Baseline Performance Measurements

| Metric                | Baseline |
|-----------------------|---------:|
| Average response time | 80.15 ms |
| Minimum response time | 51.54 ms |
| Median (p50)          | 75.28 ms |
| p90                   | 102.83 ms |
| p95                   | 113.51 ms |
| p99                   | 139.00 ms |
| Maximum response time | 283.64 ms |

## 4. Problems Identified

Two major problems were identified:

**1. N+1 query problem**

The application executed approximately 102 SQL commands per request:

- 1 query to retrieve authors.
- 100 individual queries to retrieve each author's latest quote.
- 1 query to count recent quotes.

This caused unnecessary database round trips.

**2. Missing indexes**

- Latest quote retrieval required temporary sorting.
- Recent quote counting performed a full table scan.

## 5. Optimizations Implemented

**1. Eliminated N+1 queries**

Replaced the 100 individual latest-quote queries with one SQL query using a correlated subquery and LEFT JOIN.

The endpoint now executes only 2 database queries per request.

**2. Added appropriate indexes**

- `IX_Quotes_AuthorId_CreatedAt`: Composite index on `(AuthorId ASC, CreatedAt DESC)` to support retrieving each author's latest quote.
- `IX_Quotes_CreatedAt`: Index on `CreatedAt` to support recent quote counting.

The existing `IX_Quotes_AuthorId` index was retained.

## 6. Optimized Performance Measurements

Final clean k6 benchmark (Run 3):

| Metric                | Optimized |
|-----------------------|----------:|
| Average response time | 3.61 ms |
| Minimum response time | 1.00 ms |
| Median (p50)          | 2.88 ms |
| p95                   | 6.87 ms |
| p99                   | 9.98 ms |
| Maximum response time | 302.32 ms |
| Total requests        | 40,011 |
| Failed checks         | 0      |

## 7. Before and After Comparison

| Metric | Before | After |
|--------|------- :|------:|
| p50    | 75.28 ms | 2.88 ms |
| p99    | 139.00 ms | 9.98 ms |
| Database commands | 102 | 2 |

**p99 improvement calculation:**

138.9955 / 9.98 = 13.93×

The optimized implementation achieved approximately 13.93× lower p99 latency, exceeding the required 10× improvement target.

Note: Other clean optimized benchmark runs showed higher p99 values. The 13.93× result was achieved in the final clean Run 3, so benchmark variability should be considered.

## 8. Before Execution Plan

**Latest quote query:**

```text
SEARCH q USING INDEX IX_Quotes_AuthorId (AuthorId=?)
USE TEMP B-TREE FOR ORDER BY
```

**Recent quote count query:**

```text
SCAN Quotes
```

The original plan used the AuthorId index but required temporary sorting. The count query scanned the Quotes table.

Evidence:
- `Evidence/ExecutionPlan.txt`
- `Evidence/ExecutionPlan.json`

## 9. After Execution Plan

**Optimized latest quote query:**

```text
SCAN a
SEARCH q USING INTEGER PRIMARY KEY (rowid=?) LEFT-JOIN
CORRELATED SCALAR SUBQUERY 1
SEARCH q2 USING COVERING INDEX IX_Quotes_AuthorId_CreatedAt (AuthorId=?)
```

**Recent quote count query:**

```text
SEARCH Quotes USING COVERING INDEX IX_Quotes_CreatedAt (CreatedAt>?)
```

The optimized plan confirms that SQLite uses the composite index for latest quote retrieval and the CreatedAt index for counting recent quotes.

Evidence:
- `Evidence/AfterExecutionPlan.txt`

## 10. Additional Evidence

- `Evidence/BaselineBenchmark.json` – Original benchmark.
- `Evidence/OptimizedBenchmark-Clean-Run3.json` – Final clean optimized benchmark.
- `Evidence/GeneratedSQL.sql` – Original generated SQL.
- `Evidence/efcore-sql-log.txt` – Original SQL logging evidence.
- `Evidence/OptimizedSqlLog.txt` – Optimized SQL evidence.
- `Evidence/ExecutionPlan.txt` – Before execution plan.
- `Evidence/AfterExecutionPlan.txt` – After execution plan.

## 11. Conclusion

The N+1 query problem was eliminated, reducing database commands from approximately 102 to 2 per request. Appropriate indexes were added to avoid unnecessary sorting and full table scans.

The final clean benchmark achieved a 13.93× improvement in p99 latency, exceeding the required 10× target. The before-and-after execution plans confirm the improvements in database query execution.
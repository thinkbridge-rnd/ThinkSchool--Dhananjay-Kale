# Day 11 - Baseline Benchmark Results

## 1. Objective

Measure the response time of the deliberately slow endpoint under simulated concurrent load.

Endpoint: GET /api/performance/slow

## 2. Load Test Configuration

- Tool: k6 v2.4.0
- Virtual users: 5
- Test duration: 30 seconds
- Executor: constant-vus
- Total HTTP requests: 1,870
- Request rate: 62.28 requests/second
- Successful HTTP requests: 100%
- Failed HTTP requests: 0%

## 3. Baseline Performance Measurements

| Metric | Measured result |
|---|---:|
| Average response time | 80.15 ms |
| Minimum response time | 51.54 ms |
| Median (p50) | 75.28 ms |
| p90 | 102.83 ms |
| p95 | 113.51 ms |
| p99 | 138.99 ms |
| Maximum response time | 283.64 ms |

## 4. Interpretation

- p50 of 75.28 ms means approximately 50% of requests completed within this response time.
- p99 of 138.99 ms means approximately 99% of requests completed within this response time.
- The difference between p50 and p99 indicates that slower requests take noticeably longer than the typical request.
- All 1,870 requests completed successfully with no HTTP failures during this test.

## 5. Evidence

The raw k6 summary was saved to:

Evidence/BaselineBenchmark.json

The benchmark measures the original deliberately slow endpoint before any performance optimizations.

## 6. Conclusion

This benchmark establishes the baseline response-time performance of the Day11 endpoint. The p50 and p99 measurements will be used to describe its behavior alongside the SQL statements and SQLite execution plans.

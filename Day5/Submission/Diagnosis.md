# Day 5 - Slow Endpoint Diagnosis

## Initial diagnosis

The initial Jaeger traces showed that GET /recommendations/{userId} consistently took approximately 1.5 to 1.6 seconds.

The slow span was `load-recommendations`. It took approximately 1.5 seconds because the endpoint intentionally contained `Thread.Sleep(1500)`, introducing an artificial blocking delay.

## Fix applied

I removed the unnecessary Thread.Sleep(1500) call while keeping the custom Activity and its diagnostic tags.

## After-fix verification

After the change, I sent five requests and inspected the new Jaeger traces.

The observed durations were approximately 84 microseconds, 121 microseconds, 127 microseconds, 2.1 milliseconds, and 68.6 milliseconds.

The traces confirm that the artificial delay was removed and the endpoint now responds significantly faster.

## Conclusion

Distributed tracing helped identify the slow operation inside the request. Removing the unnecessary blocking delay resolved the bottleneck.


import http from 'k6/http';
import { check } from 'k6';

export const options = {
    scenarios: {
        baseline_load: {
            executor: 'constant-vus',
            vus: 5,
            duration: '30s',
        },
    },

    summaryTrendStats: [
        'avg',
        'min',
        'med',
        'max',
        'p(90)',
        'p(95)',
        'p(99)',
    ],

    thresholds: {
        http_req_failed: ['rate<0.05'],
    },
};

export default function () {
    const response = http.get(
        'http://localhost:5290/api/performance/slow'
    );

    check(response, {
        'status is 200': (r) => r.status === 200,
    });
}

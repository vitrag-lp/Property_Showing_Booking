import http from 'k6/http';
import { check } from 'k6';
import { BASE_URL, createSlot, randomId } from './lib.js';

const SLOTS = Number(__ENV.SLOTS || 100);
const PAGE_SIZE = 20;
const PAGES = Math.max(1, Math.ceil(SLOTS / PAGE_SIZE));

export const options = {
  scenarios: {
    reads: {
      executor: 'constant-vus',
      vus: Number(__ENV.VUS || 50),
      duration: __ENV.DURATION || '30s',
    },
  },
  thresholds: {
    'http_req_duration{endpoint:list}': ['p(95)<250', 'p(99)<500'],
    'http_req_failed{endpoint:list}': ['rate<0.01'],
    checks: ['rate>0.99'],
  },
};

export function setup() {
  const propertyId = randomId('read-heavy');
  for (let i = 0; i < SLOTS; i++) {
    createSlot(propertyId, 20, 60 + i);
  }

  return { propertyId, pages: PAGES };
}

export default function (data) {
  const page = (__ITER % data.pages) + 1;
  const res = http.get(
    `${BASE_URL}/api/v1/slots?propertyId=${encodeURIComponent(data.propertyId)}&page=${page}&pageSize=${PAGE_SIZE}`,
    { tags: { endpoint: 'list' } },
  );

  const body = res.status === 200 ? res.json() : {};

  check(res, {
    'list 200': (r) => r.status === 200,
    'page echoed': () => body.page === page,
    'items bounded': () => Array.isArray(body.items) && body.items.length <= PAGE_SIZE,
  });
}

export function teardown(data) {
  console.log(`read-heavy: property=${data.propertyId} slots=${SLOTS} pages=${data.pages}`);
}

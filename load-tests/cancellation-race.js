import http from 'k6/http';
import { check } from 'k6';
import { Counter } from 'k6/metrics';
import {
  BASE_URL,
  createSlot,
  book,
  bookedSeatsFor,
  jsonHeaders,
  randomId,
  uniqueEmail,
} from './lib.js';

const VUS = Number(__ENV.VUS || 10);
const ITERATIONS = Number(__ENV.ITERATIONS || 5);

const unexpected = new Counter('race_unexpected');

export const options = {
  scenarios: {
    race: {
      executor: 'per-vu-iterations',
      vus: VUS,
      iterations: ITERATIONS,
      maxDuration: '5m',
    },
  },
  thresholds: {
    race_unexpected: ['count==0'],
    checks: ['rate>0.99'],
    http_req_failed: ['rate<0.01'],
    http_req_duration: ['p(95)<1500'],
  },
};

export default function () {
  const propertyId = randomId(`race-${__VU}-${__ITER}`);
  const slot = createSlot(propertyId, 2, 120);
  const first = book(slot.id, uniqueEmail('race-a'), 2);

  check(first, { 'first booking 201': (r) => r.status === 201 });
  if (first.status !== 201) {
    unexpected.add(1);
    return;
  }

  const booking = first.json();
  const responses = http.batch([
    [
      'POST',
      `${BASE_URL}/api/v1/bookings/${booking.id}/transitions`,
      JSON.stringify({ to: 'Cancelled', reason: 'load test cancellation race', actor: 'renter' }),
      { headers: jsonHeaders(), tags: { endpoint: 'cancel' } },
    ],
    [
      'POST',
      `${BASE_URL}/api/v1/slots/${slot.id}/bookings`,
      JSON.stringify({ renterEmail: uniqueEmail('race-b'), partySize: 1 }),
      { headers: jsonHeaders(), tags: { endpoint: 'book' } },
    ],
  ]);

  const cancellation = responses[0];
  const rebook = responses[1];
  const cancelOk = cancellation.status === 200;
  const rebookOk = rebook.status === 201 || rebook.status === 409;

  check(cancellation, { 'cancel 200': (r) => r.status === 200 });
  check(rebook, { 'rebook 201 or 409': (r) => r.status === 201 || r.status === 409 });

  const seats = bookedSeatsFor(propertyId);
  const expected = rebook.status === 201 ? 1 : 0;
  const consistent = cancelOk && rebookOk && seats === expected;

  check(seats, {
    'seats consistent with race outcome': () => consistent,
  });

  if (!consistent) {
    unexpected.add(1);
    console.log(
      `race mismatch: cancel=${cancellation.status} rebook=${rebook.status} seats=${seats} expected=${expected}`,
    );
  }
}


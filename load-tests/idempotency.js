import { check } from 'k6';
import { Counter } from 'k6/metrics';
import { createSlot, book, bookedSeatsFor, randomId } from './lib.js';

const VUS = Number(__ENV.VUS || 100);

const created = new Counter('idempotency_created');
const replayed = new Counter('idempotency_replayed');
const original = new Counter('idempotency_original');
const unexpected = new Counter('idempotency_unexpected');

export const options = {
  scenarios: {
    sameKey: {
      executor: 'per-vu-iterations',
      vus: VUS,
      iterations: 1,
      maxDuration: '2m',
    },
  },
  thresholds: {
    idempotency_created: [`count>=${VUS}`, `count<=${VUS}`],
    idempotency_replayed: [`count>=${VUS - 1}`],
    idempotency_original: ['count>=1', 'count<=1'],
    idempotency_unexpected: ['count==0'],
    http_req_failed: ['rate<0.01'],
  },
};

export function setup() {
  const propertyId = randomId('idem');
  const slot = createSlot(propertyId, 10, 120);
  return {
    slotId: slot.id,
    propertyId,
    key: randomId('idem-key'),
    email: `idem-${Date.now()}@example.com`,
  };
}

export default function (data) {
  const res = book(data.slotId, data.email, 1, data.key);
  const header = res.headers['Idempotency-Replayed'] || res.headers['idempotency-replayed'];

  if (res.status === 201) {
    created.add(1);
  } else {
    unexpected.add(1);
  }

  if (header === 'true') {
    replayed.add(1);
  } else if (header === 'false') {
    original.add(1);
  } else {
    unexpected.add(1);
  }

  check(res, {
    'booking 201': (r) => r.status === 201,
    'replay header present': () => header === 'true' || header === 'false',
  });
}

export function teardown(data) {
  const seats = bookedSeatsFor(data.propertyId);
  check(seats, { 'exactly one seat booked': (value) => value === 1 });
  console.log(`idempotency: vus=${VUS} final_booked_seats=${seats}`);
}

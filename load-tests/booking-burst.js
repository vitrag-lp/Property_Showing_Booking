import { check } from 'k6';
import { Counter } from 'k6/metrics';
import { createSlot, book, listSlots, randomId, uniqueEmail } from './lib.js';

const SLOTS = Number(__ENV.SLOTS || 5);
const CAPACITY = Number(__ENV.CAPACITY || 20);
const VUS = Number(__ENV.VUS || 200);
const TOTAL_SEATS = SLOTS * CAPACITY;

const created = new Counter('booking_created');
const conflicts = new Counter('booking_conflict');
const unexpected = new Counter('booking_unexpected');

export const options = {
  scenarios: {
    burst: {
      executor: 'per-vu-iterations',
      vus: VUS,
      iterations: 1,
      maxDuration: '3m',
    },
  },
  thresholds: {
    booking_created: [`count>=${TOTAL_SEATS}`, `count<=${TOTAL_SEATS}`],
    booking_conflict: [`count>=${VUS - TOTAL_SEATS}`, `count<=${VUS - TOTAL_SEATS}`],
    booking_unexpected: ['count==0'],
    http_req_failed: ['rate<0.01'],
    http_req_duration: ['p(95)<5000'],
  },
};

export function setup() {
  const propertyId = randomId('burst');
  const slotIds = [];

  for (let i = 0; i < SLOTS; i++) {
    const slot = createSlot(propertyId, CAPACITY, 120 + i);
    slotIds.push(slot.id);
  }

  return { slotIds, propertyId };
}

export default function (data) {
  const slotId = data.slotIds[__VU % data.slotIds.length];
  const res = book(slotId, uniqueEmail('burst'), 1);

  if (res.status === 201) {
    created.add(1);
  } else if (res.status === 409) {
    conflicts.add(1);
  } else {
    unexpected.add(1);
  }

  check(res, {
    'booking created or conflict': (r) => r.status === 201 || r.status === 409,
  });
}

export function teardown(data) {
  const res = listSlots(data.propertyId, 1, 100);
  check(res, { 'list slots 200': (r) => r.status === 200 });

  if (res.status !== 200) {
    return;
  }

  const items = res.json().items || [];
  const seats = items.reduce((sum, item) => sum + (item.bookedSeats || 0), 0);
  const perSlotOk = items.every((item) => item.bookedSeats <= item.capacity);

  check(seats, {
    'total booked seats equal total capacity': (value) => value === TOTAL_SEATS,
  });
  check(perSlotOk, {
    'no slot exceeds its capacity': (value) => value === true,
  });

  console.log(
    `burst: slots=${SLOTS} capacity=${CAPACITY} total_seats=${TOTAL_SEATS} final_booked_seats=${seats}`,
  );
}

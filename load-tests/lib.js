import http from 'k6/http';
import { check } from 'k6';

http.setResponseCallback(http.expectedStatuses(200, 201, 409));

export const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080';

export function jsonHeaders(extra) {
  return Object.assign({ 'Content-Type': 'application/json' }, extra || {});
}

export function randomId(prefix) {
  return `${prefix}-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

export function uniqueEmail(prefix) {
  return `${prefix}-${__VU}-${__ITER}-${Date.now()}-${Math.random().toString(36).slice(2, 8)}@example.com`;
}

export function createSlot(propertyId, capacity, startsInMinutes) {
  const minutes = startsInMinutes || 120;
  const startsAt = new Date(Date.now() + minutes * 60 * 1000).toISOString();
  const res = http.post(
    `${BASE_URL}/api/v1/slots`,
    JSON.stringify({
      propertyId,
      startsAt,
      durationMinutes: 30,
      capacity,
    }),
    { headers: jsonHeaders(), tags: { endpoint: 'create-slot' } },
  );

  check(res, { 'create slot 201': (r) => r.status === 201 });

  if (res.status !== 201) {
    throw new Error(`create slot failed: ${res.status} ${res.body}`);
  }

  return res.json();
}

export function book(slotId, email, partySize, idempotencyKey) {
  const headers = jsonHeaders();
  if (idempotencyKey) {
    headers['Idempotency-Key'] = idempotencyKey;
  }

  return http.post(
    `${BASE_URL}/api/v1/slots/${slotId}/bookings`,
    JSON.stringify({ renterEmail: email, partySize: partySize || 1 }),
    { headers, tags: { endpoint: 'book' } },
  );
}

export function transition(bookingId, to, reason, actor) {
  return http.post(
    `${BASE_URL}/api/v1/bookings/${bookingId}/transitions`,
    JSON.stringify({ to, reason, actor: actor || 'renter' }),
    { headers: jsonHeaders(), tags: { endpoint: 'transition' } },
  );
}

export function listSlots(propertyId, page, pageSize) {
  const p = page || 1;
  const size = pageSize || 100;
  const url = `${BASE_URL}/api/v1/slots?propertyId=${encodeURIComponent(propertyId)}&page=${p}&pageSize=${size}`;
  return http.get(url, { tags: { endpoint: 'list' } });
}

export function bookedSeatsFor(propertyId) {
  const res = listSlots(propertyId);
  check(res, { 'list slots 200': (r) => r.status === 200 });

  if (res.status !== 200) {
    return -1;
  }

  const body = res.json();
  const items = body.items || [];
  return items.reduce((sum, item) => sum + (item.bookedSeats || 0), 0);
}

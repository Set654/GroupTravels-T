import assert from 'node:assert/strict';
import { api } from '../src/api/api.js';

const storage = new Map();
globalThis.sessionStorage = {
  getItem: key => storage.get(key) ?? null,
  setItem: (key, value) => storage.set(key, value),
  removeItem: key => storage.delete(key),
};
globalThis.window = new EventTarget();
globalThis.localStorage = new Proxy({}, { get() { throw new Error('Demo storage must not be used'); } });
const profile = { userId: 7, name: 'Пользователь', phone: '+79991234567' };
const info = { tripId: 42, tripName: 'Казань', startDate: '2026-12-20', endDate: '2026-12-25', coverUrl: null, status: 'Upcoming' };
const responses = {
  '/api/user/profile': profile,
  '/api/trips': [info],
  '/api/trips/42': info,
  '/api/trips/42/members': { members: [
    { memberId: 11, userId: 7, displayName: 'Пользователь', status: 'Accepted' },
    { memberId: 12, userId: 8, displayName: 'Друг', status: 'Accepted' },
    { memberId: 13, userId: 9, displayName: 'Приглашённый', status: 'Pending' },
  ] },
  '/api/trips/42/expenses': { expenses: [{ expenseId: 1, title: 'Ужин', category: 'food', totalAmount: 1000, paidByMemberId: 11, createdAtUtc: '2026-12-20T12:00:00Z', splits: [{ memberId: 12, shareAmount: 500 }] }] },
  '/api/trips/42/balances': { optimizedTransfers: [{ fromMemberId: 12, toMemberId: 11, fromMemberName: 'Друг', toMemberName: 'Пользователь', amount: 500 }] },
  '/api/trips/42/activities': { activities: [] },
  '/api/trips/42/logs': { logs: [] },
  '/api/user/balance': { owedToMe: 500, iOwe: 0 },
};
let unauthorized = false;
let invalidCode = false;
let rateLimited = false;
let emptyTrips = false;
let html = false;
let offline = false;
const calls = [];
const json = (body, status = 200, headers = {}) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } });
globalThis.fetch = async (path, options) => {
  calls.push([path, options]);
  if (offline) throw new Error('offline');
  if (path === '/api/auth/phone/send-code') {
    assert.equal(options.method, 'POST');
    assert.equal(options.headers.Authorization, undefined);
    assert.deepEqual(JSON.parse(options.body), { phone: profile.phone });
    return rateLimited ? json({ title: 'Повторите позже' }, 429, { 'Retry-After': '60' }) : json({ status: 'Sent' });
  }
  if (path === '/api/auth/phone/verify-code') {
    assert.equal(options.method, 'POST');
    assert.equal(options.headers.Authorization, undefined);
    assert.deepEqual(JSON.parse(options.body), { phone: profile.phone, code: '654321' });
    return invalidCode ? json({ title: 'Неверный код' }, 400) : json({ token: 'test-token', userId: 7, isNewUser: true });
  }
  assert.equal(options.headers.Authorization, 'Bearer test-token');
  if (unauthorized) return json({}, 401);
  if (html) return new Response('<html></html>', { headers: { 'Content-Type': 'text/html' } });
  if (path === '/api/trips' && options.method === 'POST') {
    assert.deepEqual(JSON.parse(options.body), { tripName: 'Казань', startDate: '2026-12-20', endDate: '2026-12-25', coverUrl: null });
    return json({ tripId: 42 }, 201);
  }
  if (path === '/api/trips/42/invite') {
    assert.equal(options.method, 'POST');
    assert.deepEqual(JSON.parse(options.body), { phone: profile.phone });
    return json({ memberId: 13, status: 'Pending' }, 201);
  }
  if (path === '/api/trips/42/members/virtual') {
    assert.equal(options.method, 'POST');
    assert.deepEqual(JSON.parse(options.body), { virtualName: 'Друг' });
    return json({ memberId: 12, virtualName: 'Друг', status: 'Accepted' }, 201);
  }
  if (path === '/api/trips' && emptyTrips) return json([]);
  assert.ok(path in responses, `Unexpected request ${path}`);
  return json(responses[path]);
};
assert.equal(api.getSession(), null);
await assert.rejects(api.getTrips(), /Войдите/);
rateLimited = true;
await assert.rejects(api.requestCode(profile.phone), error => error.status === 429 && error.retryAfter === 60);
rateLimited = false;
await api.requestCode(profile.phone);
invalidCode = true;
await assert.rejects(api.verifyCode(profile.phone, '654321'), /Неверный код/);
assert.equal(api.getSession(), null);
invalidCode = false;
assert.deepEqual(await api.verifyCode(profile.phone, '654321'), { user: profile, isNewUser: true });
assert.deepEqual(api.getSession(), profile);
assert.deepEqual(await api.getProfile(), profile);
const [trip] = await api.getTrips();
assert.equal(trip.id, '42');
assert.equal(trip.status, 'future');
assert.equal(trip.name, 'Казань');
assert.equal(trip.members.length, 2);
assert.equal(trip.invitations.length, 1);
assert.equal(trip.expenses[0].amount, 1000);
assert.equal(trip.debts[0].toUserId, 7);
assert.deepEqual(await api.getBalance(), { owedToMe: 500, iOwe: 0 });
assert.deepEqual(await api.getTrip('42'), trip);
assert.deepEqual(await api.createTrip({ name: 'Казань', start: '2026-12-20', end: '2026-12-25' }), trip);
assert.deepEqual(await api.invite('42', profile.phone), trip);
assert.deepEqual(await api.addMember('42', 'Друг'), trip);
const count = calls.length;
await assert.rejects(api.addExpense('42', {}), /не подключена/);
assert.equal(calls.length, count);
emptyTrips = true;
assert.deepEqual(await api.getTrips(), []);
emptyTrips = false;
html = true;
await assert.rejects(api.getTrips(), /не JSON/);
html = false;
offline = true;
await assert.rejects(api.getTrips(), /Не удалось связаться/);
offline = false;
let events = 0;
window.addEventListener('ttravel:unauthorized', () => events++);
unauthorized = true;
await assert.rejects(api.getTrips(), /Сессия истекла/);
assert.equal(api.getSession(), null);
assert.equal(events, 1);
unauthorized = false;
await api.verifyCode(profile.phone, '654321');
api.logout();
assert.equal(api.getSession(), null);
console.log('API: all tests passed (mock HTTP responses)');

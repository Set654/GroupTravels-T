import assert from 'node:assert/strict';
import { api, sightPayload, receiptSuggestions } from '../src/api/api.js';
import { flightQuery, flightLabels, flightPayload } from '../src/api/flights.js';
import { flightCityCountry, flightCityLabel, getFlightCity, searchFlightCities } from '../src/api/flightCities.js';

const storage = new Map();
globalThis.sessionStorage = {
  getItem: key => storage.get(key) ?? null,
  setItem: (key, value) => storage.set(key, value),
  removeItem: key => storage.delete(key),
};
globalThis.window = new EventTarget();
globalThis.localStorage = new Proxy({}, { get() { throw new Error('Demo storage must not be used'); } });
const profile = { userId: 7, name: 'Пользователь', phone: '+79991234567', email: null, tbankPaymentUrl: null, isDarkTheme: false };
const invitation = { memberId: 14, tripId: 42, tripName: 'Казань', organizerName: 'Друг', startDate: '2026-12-20', endDate: '2026-12-25' };
const invitationCalls = [];
const profileCalls = [];
let profileConflict = false;
let demoEnabled = false;
const info = { tripId: 42, tripName: 'Казань', startDate: '2026-12-20', endDate: '2026-12-25', coverUrl: null, status: 'Upcoming' };
const responses = {
  '/api/user/profile': profile,
  '/api/trips/invitations': { invitations: [invitation, { ...invitation, memberId: 15 }] },
  '/api/trips': [info],
  '/api/trips/42': info,
  '/api/trips/42/members': { members: [
    { memberId: 11, userId: 7, displayName: 'Пользователь', role: 'Owner', status: 'Accepted' },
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
const placeCity = { sourceId: 'city.42', name: 'Казань', displayName: 'Казань, Татарстан, Россия', countryCode: 'ru' };
const otherCity = { ...placeCity, sourceId: 'city.43', displayName: 'Казань, другой регион' };
const place = { source: 'geoapify', sourceId: 'place.1', name: 'Кремль', address: null, description: 'Музей', sourceUrl: null };
const importedPlace = { ...place, source: 'wikipedia', sourceUrl: 'https://ru.wikipedia.org/wiki/Казань' };
const attributions = [{ name: 'Geoapify', url: 'https://www.geoapify.com/' }, { name: 'OpenStreetMap', url: 'https://www.openstreetmap.org/copyright' }];
const importAttributions = [{ name: 'Wikipedia', url: 'https://ru.wikipedia.org/' }];
const activityCalls = [];
let placesUnavailable = false;
let placesEmpty = false;
let flightMode = 'success';
const flightDate = new Date(Date.now() + 7 * 86400000).toISOString().slice(0, 10);
const flight = {
  origin: 'MOW', destination: 'LED', departureDate: flightDate,
  departureAt: flightDate + 'T09:30:00Z', airline: 'SU', flightNumber: '123',
  price: 5200.5, currency: 'RUB', transfers: 0, durationMinutes: 90,
  bookingUrl: 'https://www.aviasales.ru/search/MOW2012LED1',
};
const flightWithoutTime = { ...flight, departureAt: null, airline: null, flightNumber: null, transfers: null, durationMinutes: null, bookingUrl: null };
const settlementCalls = [];
const expenseCalls = [];
const ocrCalls = [];
let ocrMode = 'success';
let ocrResponse = { suggestedAmount: 3450, suggestedTitle: 'Ресторан', suggestedCategory: 'Food', currency: 'RUB' };
let settleMode = 'success';
let expenseMode = 'success';
const confirmed = new Map();
const balancePath = '/api/trips/42/balances';
const originalTransfer = { ...responses[balancePath].optimizedTransfers[0] };

const json = (body, status = 200, headers = {}) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } });
globalThis.fetch = async (path, options) => {
  calls.push([path, options]);
  if (offline) throw new Error('offline');
  if (path === '/api/auth/demo') {
    assert.equal(options.headers.Authorization, undefined);
    if (options.method === 'GET') return json({ enabled: demoEnabled });
    assert.equal(options.method, 'POST');
    assert.deepEqual(JSON.parse(options.body), {});
    return demoEnabled ? json({ token: 'test-token', userId: 7 }) : json({}, 404);
  }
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
  if (path === '/api/user/profile' && options.method === 'PUT') {
    const body = JSON.parse(options.body);
    profileCalls.push(body);
    if (profileConflict) return json({ title: 'Этот email уже используется.', code: 'EMAIL_ALREADY_USED' }, 409);
    responses[path] = { ...responses[path], ...body };
    return json(responses[path]);
  }
  if (path === '/api/trips/42/invite/respond') {
    assert.equal(options.method, 'PUT');
    const body = JSON.parse(options.body);
    invitationCalls.push(body);
    const pending = responses['/api/trips/invitations'];
    if (!pending.invitations.some(item => item.memberId === body.memberId)) return json({ message: 'Активное приглашение не найдено.' }, 404);
    pending.invitations = pending.invitations.filter(item => item.memberId !== body.memberId);
    return json({ memberId: body.memberId, status: body.decision === 'Accept' ? 'Accepted' : 'Declined' });
  }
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
  if (path.startsWith('/api/trips/42/flights/search?')) {
    assert.equal(options.method, 'GET');
    const params = new URL(path, 'https://test.local').searchParams;
    assert.deepEqual(Object.fromEntries(params), { origin: 'MOW', destination: 'LED', departureDate: flightDate });
    if (flightMode === 'unavailable') return json({ code: 'FLIGHT_SERVICE_UNAVAILABLE', title: 'Сервис авиапоиска временно недоступен.' }, 503);
    return json({ tripId: 42, source: 'Aviasales', dataType: 'cached_offers', currency: 'RUB',
      flights: flightMode === 'empty' ? [] : [flight, flightWithoutTime] });
  }
  if (path.startsWith('/api/trips/42/places/')) {
    if (placesUnavailable) return json({ code: 'PLACE_SERVICE_UNAVAILABLE', title: 'Сервис мест временно недоступен.' }, 503);
    const url = new URL(path, 'https://test.local');
    const params = url.searchParams;
    if (url.pathname.endsWith('/categories')) return json({ categories: [{ code: 'sights', name: 'Достопримечательности' }] });
    if (url.pathname.endsWith('/cities')) {
      assert.equal(params.get('query'), 'Казань');
      assert.equal(params.has('countryCode'), false);
      return json({ source: 'geoapify', cities: [placeCity], attributions });
    }
    if (url.pathname.endsWith('/search')) {
      assert.equal(options.method, 'GET');
      assert.equal(params.get('city'), 'Казань');
      assert.equal(params.get('category'), 'sights');
      assert.equal(params.has('countryCode'), false);
      if (!params.has('cityId')) return json({ code: 'CITY_SELECTION_REQUIRED', candidates: [otherCity, placeCity] }, 409);
      assert.equal(params.get('cityId'), placeCity.sourceId);
      return json({ source: 'geoapify', city: placeCity, places: placesEmpty ? [] : [place], attributions });
    }
    if (url.pathname.endsWith('/import')) {
      assert.equal(options.method, 'POST');
      assert.deepEqual(JSON.parse(options.body), { sourceUrl: importedPlace.sourceUrl });
      return json({ place: importedPlace, attributions: importAttributions });
    }
  }
  if (path === '/api/trips/42/activities' && options.method === 'POST') {
    const body = JSON.parse(options.body);
    activityCalls.push(body);
    const activityId = activityCalls.length;
    responses[path].activities.push({ activityId, tripId: 42, ...body });
    return json({ activityId, tripId: 42, type: body.type }, 201);
  }
  if (path === '/api/expenses/recognize?tripId=42') {
    assert.equal(options.method, 'POST');
    assert.equal(options.headers['Content-Type'], undefined);
    assert.ok(options.body instanceof FormData);
    assert.deepEqual([...options.body.keys()], ['file']);
    const file = options.body.get('file');
    assert.ok(file instanceof File);
    ocrCalls.push(file);
    if (ocrMode === 'error') return json({ code: 'OCR_SERVICE_ERROR' }, 502);
    if (ocrMode === 'hang') return new Promise((resolve, reject) => {
      if (options.signal.aborted) reject(options.signal.reason);
      else options.signal.addEventListener('abort', () => reject(options.signal.reason), { once: true });
    });
    return json(ocrResponse);
  }
  if (path === '/api/trips/42/expenses' && options.method === 'POST') {
    expenseCalls.push(JSON.parse(options.body));
    if (expenseMode === 'invalid') return json({ title: 'Некорректные доли' }, 400);
    return json({ expenseId: 2 }, 201);
  }
  if (path === '/api/trips/42/balances/settle') {
    assert.equal(options.method, 'POST');
    const body = JSON.parse(options.body);
    const key = options.headers['Idempotency-Key'];
    assert.match(key, /^[a-f0-9]{32}$/);
    settlementCalls.push({ key, body });
    if (confirmed.has(key)) {
      assert.deepEqual(body, confirmed.get(key));
      return json({ status: 'Confirmed' });
    }
    if (settleMode === 'conflict') return json({ title: 'Долг изменился', code: 'SETTLEMENT_CONFLICT' }, 409);
    if (settleMode === 'forbidden') return json({ title: 'Нет прав' }, 403);
    if (settleMode === 'offline') throw new Error('offline before commit');
    assert.ok(responses[balancePath].optimizedTransfers.some(item => item.fromMemberId === body.fromMemberId && item.toMemberId === body.toMemberId && item.amount === body.amount));
    confirmed.set(key, body);
    responses[balancePath].optimizedTransfers = [];
    if (settleMode === 'lost') throw new Error('response lost after commit');
    return json({ status: 'Confirmed' });
  }
  if (path === '/api/trips' && emptyTrips) return json([]);
  assert.ok(path in responses, `Unexpected request ${path}`);
  return json(responses[path]);
};
assert.equal(api.getSession(), null);
await assert.rejects(api.getTrips(), /Войдите/);
assert.equal(await api.isDemoEnabled(), false);
await assert.rejects(api.signInDemo(), error => error.status === 404);
assert.equal(api.getSession(), null);
demoEnabled = true;
assert.equal(await api.isDemoEnabled(), true);
assert.deepEqual(await api.signInDemo(), profile);
api.logout();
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
const paymentUrl = 'https://www.tbank.ru/rm/test';
const name = 'Елена';
const editedProfile = await api.updateProfile({ name, email: 'student@example.com', tbankPaymentUrl: paymentUrl, phone: 'ignored' });
assert.deepEqual(profileCalls.at(-1), { name, email: 'student@example.com', tbankPaymentUrl: paymentUrl });
assert.deepEqual(api.getSession(), editedProfile);
assert.equal(editedProfile.name, name);
const darkProfile = await api.updateProfile({ isDarkTheme: true });
assert.deepEqual(profileCalls.at(-1), { isDarkTheme: true });
assert.equal(darkProfile.email, editedProfile.email);
assert.equal(darkProfile.name, name);
assert.equal(darkProfile.tbankPaymentUrl, paymentUrl);
assert.equal((await api.getProfile()).isDarkTheme, true);
profileConflict = true;
await assert.rejects(api.updateProfile({ email: 'taken@example.com' }), error => error.status === 409 && error.code === 'EMAIL_ALREADY_USED');
assert.deepEqual(api.getSession(), darkProfile);
profileConflict = false;
assert.deepEqual(await api.updateProfile({ email: null, tbankPaymentUrl: null, isDarkTheme: false }), { ...profile, name });
assert.deepEqual(profileCalls.at(-1), { email: null, tbankPaymentUrl: null, isDarkTheme: false });
await api.updateProfile({ name: profile.name });
assert.equal((await api.getInvitations()).length, 2);
assert.deepEqual(await api.respondInvitation(42, 14, 'Accept'), { memberId: 14, status: 'Accepted' });
assert.deepEqual(await api.respondInvitation(42, 15, 'Decline'), { memberId: 15, status: 'Declined' });
assert.deepEqual(invitationCalls, [{ memberId: 14, decision: 'Accept' }, { memberId: 15, decision: 'Decline' }]);
assert.deepEqual(await api.getInvitations(), []);
await assert.rejects(api.respondInvitation(42, 14, 'Accept'), error => error.status === 404);
const beforeInvalid = calls.length;
await assert.rejects(api.respondInvitation(42, 14, 'Other'), /Некорректный/);
assert.equal(calls.length, beforeInvalid);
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
assert.deepEqual(trip.acceptedMembers.map(member => member.memberId), [11, 12]);
assert.equal(trip.debts[0].fromMemberId, 12);
assert.equal(trip.debts[0].toMemberId, 11);
assert.equal(trip.debts[0].canConfirm, false);
const expense = { title: 'Обед', category: 'food', amount: 10.01, payer: 11, shares: [{ memberId: 11, amount: 5.01 }, { memberId: 12, amount: 5 }], split: 'equal' };
assert.deepEqual(await api.addExpense('42', expense), { expenseId: 2 });
assert.deepEqual(expenseCalls[0], { paidByMemberId: 11, title: 'Обед', category: 'food', totalAmount: 10.01, splitMode: 'Equal', memberIds: [11, 12] });
await api.addExpense('42', { ...expense, split: 'manual' });
assert.deepEqual(expenseCalls[1], { paidByMemberId: 11, title: 'Обед', category: 'food', totalAmount: 10.01, splitMode: 'Custom', splits: [{ memberId: 11, shareAmount: 5.01 }, { memberId: 12, shareAmount: 5 }] });
expenseMode = 'invalid';
await assert.rejects(api.addExpense('42', expense), error => error.status === 400);
expenseMode = 'success';
await assert.rejects(api.addExpense('42', { ...expense, receipt: 'data:image/png;base64,test' }), /чека/);
assert.equal(expenseCalls.length, 3);

const receiptFile = new File([new Uint8Array([0xff, 0xd8, 0xff, 0xd9])], 'receipt.jpg', { type: 'image/jpeg' });
const suggestions = await api.recognizeReceipt('42', receiptFile);
assert.deepEqual(suggestions, { title: 'Ресторан', amount: '3450.00', category: 'food' });
assert.equal(ocrCalls[0].name, 'receipt.jpg');
assert.equal(ocrCalls[0].type, 'image/jpeg');
assert.deepEqual(new Uint8Array(await ocrCalls[0].arrayBuffer()), new Uint8Array(await receiptFile.arrayBuffer()));
assert.equal(expenseCalls.length, 3);
const recognized = { suggestedAmount: 12.34, suggestedTitle: 'Чек', suggestedCategory: 'Other' };
for (const currency of ['EUR', 'USD', null, undefined]) {
  ocrResponse = { ...recognized, currency };
  const suggestion = await api.recognizeReceipt(42, receiptFile);
  assert.deepEqual(suggestion, { title: 'Чек', category: 'other', amountSuggestion: { amount: '12.34', currency: currency ?? null } });
  assert.equal('amount' in suggestion, false);
}
assert.equal(expenseCalls.length, 3);
ocrResponse = { suggestedAmount: null, suggestedTitle: null, suggestedCategory: 'Transport' };
assert.deepEqual(await api.recognizeReceipt(42, new File(['png'], 'receipt.png', { type: 'image/png' })), { category: 'transport' });
assert.deepEqual(receiptSuggestions({ suggestedAmount: null, suggestedTitle: null, suggestedCategory: null }), {});
for (const category of ['Food', 'Transport', 'House', 'Leisure', 'Other']) {
  assert.deepEqual(receiptSuggestions({ suggestedCategory: category }), { category: category.toLowerCase() });
}
assert.deepEqual(receiptSuggestions({ suggestedAmount: -1, suggestedTitle: '  ', suggestedCategory: 'unknown' }), {});
assert.equal(receiptSuggestions({ suggestedTitle: 'a'.repeat(80) }).title.length, 70);
const beforeInvalidOcr = ocrCalls.length;
await assert.rejects(api.recognizeReceipt('42', new File(['pdf'], 'receipt.pdf', { type: 'application/pdf' })), /JPEG или PNG/);
await assert.rejects(api.recognizeReceipt('42', new File([], 'empty.png', { type: 'image/png' })), /10 МиБ/);
await assert.rejects(api.recognizeReceipt('42', new File([new Uint8Array(10 * 1024 * 1024 + 1)], 'large.png', { type: 'image/png' })), /10 МиБ/);
assert.equal(ocrCalls.length, beforeInvalidOcr);
ocrMode = 'error';
await assert.rejects(api.recognizeReceipt('42', receiptFile), error => error.status === 502 && error.code === 'OCR_SERVICE_ERROR' && /вручную/.test(error.message));
ocrMode = 'hang';
const controller = new AbortController();
const cancelled = api.recognizeReceipt('42', receiptFile, { signal: controller.signal });
controller.abort();
await assert.rejects(cancelled, /отменено/);
const originalSetTimeout = globalThis.setTimeout;
try {
  globalThis.setTimeout = (callback, delay, ...args) => {
    assert.equal(delay, 75000);
    return originalSetTimeout(callback, 0, ...args);
  };
  await assert.rejects(api.recognizeReceipt('42', receiptFile), /75 секунд/);
} finally {
  globalThis.setTimeout = originalSetTimeout;
}
assert.equal(expenseCalls.length, 3);
ocrMode = 'success';
await api.addExpense('42', { ...expense, title: 'Исправленное название', category: 'leisure', amount: 10.01 });
assert.equal(expenseCalls.at(-1).title, 'Исправленное название');
assert.equal(expenseCalls.at(-1).category, 'leisure');
assert.equal(expenseCalls.at(-1).totalAmount, 10.01);
assert.equal('file' in expenseCalls.at(-1), false);
assert.equal('receipt' in expenseCalls.at(-1), false);

// A virtual debtor may be confirmed by the owner. Same names must not merge members.
responses['/api/trips/42/members'].members[1].userId = null;
responses['/api/trips/42/members'].members[1].displayName = profile.name;
const updated = await api.getTrip('42');
assert.equal(updated.acceptedMembers.length, 2);
assert.equal(updated.debts[0].canConfirm, true);
const debt = updated.debts[0];
responses[balancePath].optimizedTransfers = [{ ...originalTransfer, amount: 500.01 }];
const stale = await api.confirmDebt('42', debt);
assert.match(stale.message, /Баланс изменился/);
assert.equal(stale.trip.debts[0].amount, 500.01);
assert.equal(settlementCalls.length, 0);
const current = stale.trip.debts[0];
settleMode = 'lost';
await assert.rejects(api.confirmDebt('42', current), /Не удалось связаться/);
const first = settlementCalls[0];
assert.deepEqual(first.body, { fromMemberId: 12, toMemberId: 11, amount: 500.01 });
assert.deepEqual(api.getPendingSettlement('42'), first);
assert.equal((await api.getTrip('42')).debts.length, 0);
await assert.rejects(api.confirmDebt('42', { ...current, amount: 500 }), /незавершённое/);
assert.equal(settlementCalls.length, 1);
// Simulate a reload: new module instance reads the pending request from sessionStorage.
const { api: reloaded } = await import('../src/api/api.js?reload');
assert.deepEqual(reloaded.getPendingSettlement('42'), first);
const replay = await reloaded.confirmDebt('42', first.body);
assert.equal(replay.trip.debts.length, 0);
assert.deepEqual(settlementCalls[1], first);
assert.equal(reloaded.getPendingSettlement('42'), null);
assert.equal(confirmed.size, 1);
responses[balancePath].optimizedTransfers = [{ ...originalTransfer, amount: 500.01 }];
settleMode = 'conflict';
const conflict = await api.confirmDebt('42', current);
assert.match(conflict.message, /Долг изменился/);
assert.notEqual(settlementCalls[2].key, first.key);
assert.equal(api.getPendingSettlement('42'), null);
settleMode = 'forbidden';
await assert.rejects(api.confirmDebt('42', current), error => error.status === 403);
assert.equal(api.getPendingSettlement('42'), null);
settleMode = 'offline';
await assert.rejects(api.confirmDebt('42', current), /Не удалось связаться/);
const retry = api.getPendingSettlement('42');
settleMode = 'success';
const [completed, duplicate] = await Promise.allSettled([api.confirmDebt('42', current), api.confirmDebt('42', current)]);
assert.equal(completed.status, 'fulfilled');
assert.equal(duplicate.status, 'rejected');
assert.match(duplicate.reason.message, /уже выполняется/);
assert.deepEqual(settlementCalls.at(-1), retry);
assert.equal(completed.value.trip.debts.length, 0);
assert.equal(api.getPendingSettlement('42'), null);
assert.equal(confirmed.size, 2);
assert.deepEqual(await api.getPlaceCategories(42), [{ code: 'sights', name: 'Достопримечательности' }]);
assert.deepEqual((await api.findPlaceCities(42, 'Казань')).cities, [placeCity]);
const query = { city: 'Казань', category: 'sights' };
let candidates;
await assert.rejects(api.searchPlaces(42, query), e => {
  candidates = e.candidates;
  return e.status === 409 && e.code === 'CITY_SELECTION_REQUIRED';
});
assert.deepEqual(candidates, [otherCity, placeCity]);
const found = await api.searchPlaces(42, { ...query, cityId: candidates[1].sourceId });
assert.deepEqual(found.places, [place]);
assert.deepEqual(found.attributions, attributions);
const imported = await api.previewPlace(42, importedPlace.sourceUrl);
assert.deepEqual(imported, { place: importedPlace, attributions: importAttributions });
assert.equal(activityCalls.length, 0);
assert.deepEqual(await api.getActivities(42), []);
const preview = { place: found.places[0], attributions: found.attributions };
const fields = { title: 'Кремль', location: '', description: 'Музей', scheduledAt: '' };
assert.throws(() => sightPayload(preview, fields), /Проверьте/);
assert.throws(() => sightPayload(preview, { ...fields, location: 'Адрес', title: 'x'.repeat(101) }), /Проверьте/);
assert.throws(() => sightPayload({ place }, { ...fields, location: 'Адрес' }), /источники/);
const body = sightPayload(preview, { ...fields, location: 'Казань, Кремль' });
assert.equal(body.attributions, found.attributions);
assert.deepEqual(body, { type: 'Sight', title: 'Кремль', location: 'Казань, Кремль', description: 'Музей', sourceUrl: null, scheduledAt: null, attributions });
assert.deepEqual(await api.createActivity(42, body), { activityId: 1, tripId: 42, type: 'Sight' });
assert.deepEqual(activityCalls[0], body);
const importBody = sightPayload(imported, { ...fields, location: 'Казань', scheduledAt: '2026-12-20T12:30' });
assert.equal(importBody.scheduledAt, new Date('2026-12-20T12:30').toISOString());
assert.equal(importBody.sourceUrl, importedPlace.sourceUrl);
assert.deepEqual(importBody.attributions, importAttributions);
await api.createActivity(42, importBody);
const reopened = await api.getTrip(42);
assert.deepEqual(reopened.details, await api.getActivities(42));
assert.deepEqual(reopened.details[0].attributions, attributions);
assert.equal(reopened.details[0].sourceUrl, null);
assert.equal(reopened.details[0].date, 'Без даты');
assert.equal(reopened.details[0].time, '');
assert.deepEqual(reopened.details[1].attributions, importAttributions);
assert.equal(reopened.details[1].sourceUrl, importedPlace.sourceUrl);
assert.equal(reopened.details[1].date, '20.12.2026');
assert.equal(reopened.details[1].time, '12:30');
placesUnavailable = true;
await assert.rejects(api.searchPlaces(42, query), e => e.status === 503 && e.code === 'PLACE_SERVICE_UNAVAILABLE');
placesUnavailable = false;
assert.equal(activityCalls.length, 2);
placesEmpty = true;
assert.deepEqual((await api.searchPlaces(42, { ...query, cityId: placeCity.sourceId })).places, []);
placesEmpty = false;

const flightSearch = { origin: 'mow', destination: 'led', departureDate: flightDate };
assert.deepEqual(flightQuery(flightSearch), { origin: 'MOW', destination: 'LED', departureDate: flightDate });
const beforeInvalidFlights = calls.length;
await assert.rejects(api.searchFlights(42, { ...flightSearch, origin: 'Москва' }), /IATA/);
await assert.rejects(api.searchFlights(42, { ...flightSearch, destination: 'MOW' }), /различаться/);
await assert.rejects(api.searchFlights(42, { ...flightSearch, departureDate: '2000-01-01' }), /дату/);
assert.throws(() => flightQuery({ ...flightSearch, departureDate: '2030-02-31' }, '2026-01-01'), /дату/);
assert.equal(calls.length, beforeInvalidFlights);
// The city picker sends the chosen city code, never the typed name.
const moscow = searchFlightCities('  МоСк  ')[0];
const petersburg = searchFlightCities('петербург').find(city => city.code === 'LED');
assert.equal(flightCityLabel(moscow), 'Москва · MOW');
assert.equal(getFlightCity('MOW'), moscow);
assert.equal(searchFlightCities('mosc')[0].code, 'MOW');
assert.equal(searchFlightCities('MOW')[0].code, 'MOW');
assert.equal(searchFlightCities('березово')[0].code, 'EZV');
assert.deepEqual(searchFlightCities('березово'), searchFlightCities('берёзово'));
assert.deepEqual(searchFlightCities(''), []);
assert.deepEqual(searchFlightCities('неттакогогорода12345'), []);
assert.equal(getFlightCity('ZZZ'), null);
assert.ok(searchFlightCities('а').length <= 8);
const londons = searchFlightCities('Лондон').filter(city => city.name === 'Лондон');
assert.deepEqual(londons.map(city => [city.code, flightCityCountry(city)]), [
  ['LON', 'Великобритания'], ['YXU', 'Канада'],
]);
assert.equal(flightCityCountry(moscow), '');
const josés = searchFlightCities('сан хосе').filter(city => city.name === 'Сан-Хосе');
assert.ok(josés.some(city => city.code === 'SJC' && flightCityCountry(city)));
assert.ok(josés.some(city => city.code === 'SJO' && flightCityCountry(city)));
const flightResults = await api.searchFlights(42, {
  origin: moscow.code, destination: petersburg.code, departureDate: flightDate,
});
assert.deepEqual(flightResults.flights, [flight, flightWithoutTime]);
assert.equal(activityCalls.length, 2); // Searching does not save anything.
assert.equal(flightLabels(flightWithoutTime).time, 'Время не указано');
assert.equal(flightLabels(flightWithoutTime).airline, 'Не указана');
assert.equal(flightLabels(flightWithoutTime).transfers, 'Не указаны');
const flightBody = flightPayload(flight);
assert.equal(flightBody.type, 'Flight');
assert.equal(flightBody.title, 'Рейс MOW → LED');
assert.equal(flightBody.location, 'MOW → LED');
assert.equal(flightBody.scheduledAt, flightDate + 'T09:30:00.000Z');
assert.equal(flightBody.sourceUrl, flight.bookingUrl);
assert.match(flightBody.description, /09:30 UTC/);
assert.match(flightBody.description, /SU · 123/);
assert.match(flightBody.description, /RUB/);
assert.match(flightBody.description, /Без пересадок/);
assert.equal(flightPayload(flightWithoutTime).scheduledAt, null);
assert.equal(flightPayload(flightWithoutTime).sourceUrl, null);
assert.ok(flightPayload({ ...flight, airline: 'X'.repeat(1000) }).description.length <= 500);
assert.match(flightPayload({ ...flight, departureAt: '2026-01-01T22:00:00Z' }).description, /01\.01\.2026 22:00 UTC/);
assert.ok(flightPayload(flightWithoutTime).description.includes(flightLabels(flightWithoutTime).date));
assert.deepEqual(await api.createActivity(42, flightBody), { activityId: 3, tripId: 42, type: 'Flight' });
assert.deepEqual(activityCalls[2], flightBody);
assert.equal(expenseCalls.length, 4); // A saved flight is not an expense.
const afterReload = await reloaded.getTrip(42);
const savedFlight = afterReload.details.find(item => item.type === 'Flight');
assert.equal(savedFlight.title, flightBody.title);
assert.equal(savedFlight.category, 'transport');
assert.equal(savedFlight.sourceUrl, flight.bookingUrl);
assert.equal(savedFlight.time, new Date(flightBody.scheduledAt).toLocaleTimeString('ru-RU', { hour: '2-digit', minute: '2-digit' }));
assert.ok(savedFlight.description.includes(flightBody.description));
assert.deepEqual(afterReload.details, await reloaded.getActivities(42));
flightMode = 'empty';
assert.deepEqual((await api.searchFlights(42, flightSearch)).flights, []);
flightMode = 'unavailable';
await assert.rejects(api.searchFlights(42, flightSearch), e => e.status === 503 && e.code === 'FLIGHT_SERVICE_UNAVAILABLE');
assert.equal(activityCalls.length, 3);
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

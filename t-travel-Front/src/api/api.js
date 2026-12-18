import { flightQuery } from './flights.js';

const SESSION_KEY = 'ttravel-api-session-v1';

function readSession() {
  try {
    const session = JSON.parse(sessionStorage.getItem(SESSION_KEY) || 'null');
    return session?.token && session?.user?.userId ? session : null;
  } catch {
    return null;
  }
}

function saveSession(token, user) {
  sessionStorage.setItem(SESSION_KEY, JSON.stringify({ token, user }));
}

async function signIn(result) {
  if (!result.token) throw new Error('Сервер не вернул токен');
  const user = await request('/user/profile', { token: result.token });
  if (user.userId !== result.userId || typeof user.name !== 'string') throw new Error('Некорректный профиль пользователя');
  saveSession(result.token, user);
  return user;
}

async function request(path, { method = 'GET', body, anonymous = false, token = readSession()?.token, idempotencyKey, signal } = {}) {
  const headers = { Accept: 'application/json' };
  if (!anonymous) {
    if (!token) throw new Error('Войдите в аккаунт');
    headers.Authorization = `Bearer ${token}`;
  }
  const multipart = body instanceof FormData;
  if (body !== undefined && !multipart) headers['Content-Type'] = 'application/json';
  if (idempotencyKey) headers['Idempotency-Key'] = idempotencyKey;
  let response;
  try {
    response = await fetch(`/api${path}`, {
      method, headers, signal, body: multipart || body === undefined ? body : JSON.stringify(body),
      cache: 'no-store', redirect: 'error',
    });
  } catch {
    throw new Error('Не удалось связаться с сервером. Проверьте подключение к API.');
  }
  let data = null;
  if (response.headers.get('content-type')?.includes('json')) {
    try { data = await response.json(); } catch { data = null; }
  }
  signal?.throwIfAborted();
  if (!response.ok) {
    if (response.status === 401 && !anonymous && token === readSession()?.token) {
      api.logout();
      window.dispatchEvent(new Event('ttravel:unauthorized'));
    }
    const error = new Error(response.status === 401 ? 'Сессия истекла. Войдите снова.' :
      data?.message || data?.title || `Ошибка сервера (${response.status})`);
    error.status = response.status;
    error.code = data?.code;
    error.candidates = Array.isArray(data?.candidates) ? data.candidates : [];
    error.retryAfter = Number(response.headers.get('Retry-After')) || 0;
    throw error;
  }
  if (response.status !== 204 && data === null) {
    throw new Error('API вернул не JSON. Проверьте прокси /api.');
  }
  return data;
}

const statuses = { Active: 'active', Upcoming: 'future', Completed: 'past' };
const categories = { food: 'food', transport: 'transport', house: 'house', leisure: 'leisure', other: 'other' };
const categoryOf = value => categories[String(value).toLowerCase()] || 'other';
const dateLabel = value => value ? new Date(value).toLocaleString('ru-RU', {
  day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit',
}) : '';

export function receiptSuggestions(result) {
  const suggestions = {};
  if (typeof result?.suggestedTitle === 'string' && result.suggestedTitle.trim()) {
    suggestions.title = result.suggestedTitle.trim().slice(0, 70);
  }
  const amount = result?.suggestedAmount;
  if (typeof amount === 'number' && Number.isFinite(amount) && amount >= 0.01 && Number.isSafeInteger(Math.round(amount * 100))) {
    const currency = /^[A-Z]{3}$/.test(result.currency ?? '') ? result.currency : null;
    if (currency === 'RUB') suggestions.amount = amount.toFixed(2);
    else suggestions.amountSuggestion = { amount: amount.toFixed(2), currency };
  }
  const category = String(result?.suggestedCategory).toLowerCase();
  if (Object.hasOwn(categories, category)) suggestions.category = categories[category];
  return suggestions;
}

function tripPath(id) {
  if (!/^\d+$/.test(String(id))) throw new Error('Некорректный номер поездки');
  return `/trips/${id}`;
}

function activityDetails(activity) {
  const scheduled = activity.scheduledAt ? new Date(activity.scheduledAt) : null;
  const hasSchedule = scheduled && Number.isFinite(scheduled.getTime());
  return {
    id: String(activity.activityId), title: activity.title, type: activity.type,
    category: activity.type === 'Flight' ? 'transport' : activity.type === 'Sight' ? 'leisure' : categoryOf(activity.type),
    date: hasSchedule ? scheduled.toLocaleDateString('ru-RU') : 'Без даты',
    time: hasSchedule ? scheduled.toLocaleTimeString('ru-RU', { hour: '2-digit', minute: '2-digit' }) : '',
    description: [activity.description, activity.location].filter(Boolean).join(' · '),
    sourceUrl: activity.sourceUrl ?? null,
    attributions: activity.attributions ?? [],
  };
}

function placeQuery(values) {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(values)) {
    if (value !== undefined && value !== null && value !== '') params.set(key, String(value));
  }
  return params.toString();
}

export function sightPayload(preview, fields) {
  const title = fields.title.trim();
  const location = fields.location.trim();
  const description = fields.description.trim();
  const date = fields.scheduledAt ? new Date(fields.scheduledAt) : null;
  if (!title || title.length > 100 || !location || location.length > 255 || description.length > 500 || (date && !Number.isFinite(date.getTime()))) {
    throw new Error('Проверьте название, адрес, описание и дату.');
  }
  if (!Array.isArray(preview.attributions)) throw new Error('Сервис мест не вернул источники.');
  return { type: 'Sight', title, location, description: description || null,
    sourceUrl: preview.place.sourceUrl ?? null, scheduledAt: date ? date.toISOString() : null,
    attributions: preview.attributions };
}

async function loadTrip(info, token) {
  const path = tripPath(info.tripId);
  const [memberData, expenseData, balanceData, activityData, logData] = await Promise.all([
    request(`${path}/members`, { token }), request(`${path}/expenses`, { token }),
    request(`${path}/balances`, { token }), request(`${path}/activities`, { token }),
    request(`${path}/logs`, { token }),
  ]);
  if (!statuses[info.status]) throw new Error('Неизвестный статус поездки');
  const members = memberData.members;
  const memberName = id => members.find(member => member.memberId === id)?.displayName || 'Участник';
  const userId = id => members.find(member => member.memberId === id)?.userId;
  return {
    id: String(info.tripId), name: info.tripName, start: info.startDate, end: info.endDate,
    status: statuses[info.status], cover: 'sea', category: 'sea',
    photo: typeof info.coverUrl === 'string' && info.coverUrl.startsWith('https://') ? info.coverUrl : '',
    members: members.filter(member => member.status === 'Accepted').map(member => member.displayName),
    acceptedMembers: members.filter(member => member.status === 'Accepted'),
    invitations: members.filter(member => member.status === 'Pending').map(member => ({
      id: String(member.memberId), phone: member.displayName, status: 'Ожидает подтверждения',
    })),
    expenses: expenseData.expenses.map(expense => ({
      id: String(expense.expenseId), title: expense.title, category: categoryOf(expense.category),
      amount: expense.totalAmount, payer: memberName(expense.paidByMemberId), date: dateLabel(expense.createdAtUtc),
      shares: expense.splits.map(share => ({ name: memberName(share.memberId), amount: share.shareAmount })),
    })),
    debts: balanceData.optimizedTransfers.map(debt => ({
      id: `${debt.fromMemberId}-${debt.toMemberId}`, from: debt.fromMemberName, to: debt.toMemberName,
      fromMemberId: debt.fromMemberId, toMemberId: debt.toMemberId,
      fromUserId: userId(debt.fromMemberId), toUserId: userId(debt.toMemberId),
      canConfirm: userId(debt.fromMemberId) === readSession()?.user.userId ||
        (userId(debt.fromMemberId) == null && members.some(member => member.userId === readSession()?.user.userId && member.role === 'Owner' && member.status === 'Accepted')),
      amount: debt.amount, paid: false, title: 'Итоговый долг',
    })),
    details: activityData.activities.map(activityDetails),
    history: logData.logs.map(log => ({
      id: String(log.logId), title: log.actionMessage, date: dateLabel(log.timestamp),
      change: log.amount == null ? '' : `${log.amount} ₽`, type: log.actionType,
    })),
  };
}

async function unavailable() {
  throw new Error('Эта операция пока не подключена к API. Данные не изменены.');
}

function settlementStorageKey(id) {
  const user = readSession()?.user;
  if (!user) throw new Error('Войдите в аккаунт');
  return `ttravel-settlement-v1:${user.userId}:${tripPath(id)}`;
}

function pendingSettlement(id) {
  const raw = sessionStorage.getItem(settlementStorageKey(id));
  return raw ? JSON.parse(raw) : null;
}

function newIdempotencyKey() {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), byte => byte.toString(16).padStart(2, '0')).join('');
}

const settling = new Set();

export const api = {
  getSession() { return readSession()?.user || null; },
  async requestCode(phone) {
    return request('/auth/phone/send-code', { method: 'POST', body: { phone }, anonymous: true });
  },
  async verifyCode(phone, code) {
    const result = await request('/auth/phone/verify-code', { method: 'POST', body: { phone, code }, anonymous: true });
    const user = await signIn(result);
    return { user, isNewUser: result.isNewUser };
  },
  async isDemoEnabled(signal) {
    const result = await request('/auth/demo', { anonymous: true, signal });
    return result.enabled === true;
  },
  async signInDemo() {
    const result = await request('/auth/demo', { method: 'POST', body: {}, anonymous: true });
    return signIn(result);
  },
  async getProfile() {
    const token = readSession()?.token;
    const user = await request('/user/profile', { token });
    if (!user.userId || typeof user.name !== 'string') throw new Error('Некорректный профиль пользователя');
    if (readSession()?.token === token) saveSession(token, user);
    return user;
  },
  async updateProfile(changes) {
    const token = readSession()?.token;
    const body = {};
    for (const field of ['name', 'email', 'tbankPaymentUrl', 'isDarkTheme']) {
      if (changes[field] !== undefined) body[field] = changes[field];
    }
    const user = await request('/user/profile', { method: 'PUT', body, token });
    if (!user?.userId || typeof user.name !== 'string') throw new Error('Некорректный профиль пользователя');
    if (readSession()?.token === token) saveSession(token, user);
    return user;
  },
  async getInvitations() {
    const result = await request('/trips/invitations');
    return result.invitations;
  },
  async respondInvitation(tripId, memberId, decision) {
    if (!Number.isSafeInteger(memberId) || memberId <= 0 || !['Accept', 'Decline'].includes(decision)) {
      throw new Error('Некорректный ответ на приглашение');
    }
    return request(`${tripPath(tripId)}/invite/respond`, { method: 'PUT', body: { memberId, decision } });
  },
  logout() { sessionStorage.removeItem(SESSION_KEY); },
  async getTrips() {
    const token = readSession()?.token;
    const trips = await request('/trips', { token });
    return Promise.all(trips.map(trip => loadTrip(trip, token)));
  },
  async getTrip(id) {
    const token = readSession()?.token;
    return loadTrip(await request(tripPath(id), { token }), token);
  },
  async getBalance() { return request('/user/balance'); },
  async createTrip(data) {
    if (data.photo) throw new Error('Загрузка своей обложки пока не подключена к API. Выберите стандартную обложку.');
    const result = await request('/trips', { method: 'POST', body: {
      tripName: data.name, startDate: data.start, endDate: data.end, coverUrl: null,
    } });
    return api.getTrip(result.tripId);
  },
  async invite(id, phone) {
    await request(`${tripPath(id)}/invite`, { method: 'POST', body: { phone } });
    return api.getTrip(id);
  },
  async addMember(id, name) {
    await request(`${tripPath(id)}/members/virtual`, { method: 'POST', body: { virtualName: name } });
    return api.getTrip(id);
  },
  removeInvitation: unavailable,
  async addExpense(id, data) {
    if (data.receipt) throw new Error('Загрузка чека пока не подключена. Уберите фото чека.');
    const body = {
      paidByMemberId: data.payer, title: data.title, category: data.category, totalAmount: data.amount,
      ...(data.split === 'equal'
        ? { splitMode: 'Equal', memberIds: data.shares.map(share => share.memberId) }
        : { splitMode: 'Custom', splits: data.shares.map(share => ({ memberId: share.memberId, shareAmount: share.amount })) }),
    };
    return request(`${tripPath(id)}/expenses`, { method: 'POST', body });
  },
  getPendingSettlement: pendingSettlement,
  async confirmDebt(id, debt) {
    const storageKey = settlementStorageKey(id);
    if (settling.has(storageKey)) throw new Error('Запрос уже выполняется');
    settling.add(storageKey);
    try {
      const token = readSession()?.token;
      const path = tripPath(id);
      let pending = pendingSettlement(id);
      if (pending) {
        if (pending.body.fromMemberId !== debt.fromMemberId || pending.body.toMemberId !== debt.toMemberId || pending.body.amount !== debt.amount) {
          throw new Error('Сначала повторите незавершённое погашение.');
        }
      } else {
        const balance = await request(`${path}/balances`, { token });
        const current = balance.optimizedTransfers.find(item => item.fromMemberId === debt.fromMemberId && item.toMemberId === debt.toMemberId);
        if (!current || current.amount !== debt.amount) {
          return { trip: await api.getTrip(id), message: 'Баланс изменился. Проверьте новую сумму перед подтверждением.' };
        }
        if (!Number.isSafeInteger(Math.round(current.amount * 100)) || current.amount <= 0) throw new Error('Некорректная сумма погашения');
        pending = { key: newIdempotencyKey(), body: { fromMemberId: current.fromMemberId, toMemberId: current.toMemberId, amount: current.amount } };
        sessionStorage.setItem(storageKey, JSON.stringify(pending));
      }
      try {
        await request(`${path}/balances/settle`, { method: 'POST', body: pending.body, idempotencyKey: pending.key, token });
      } catch (error) {
        if ([400, 403, 404, 409].includes(error.status)) {
          sessionStorage.removeItem(storageKey);
          if (error.status === 409) return { trip: await api.getTrip(id), message: error.message };
        }
        throw error;
      }
      const trip = await api.getTrip(id);
      sessionStorage.removeItem(storageKey);
      return { trip, message: '' };
    } finally {
      settling.delete(storageKey);
    }
  },
  async searchFlights(id, query) {
    const result = await request(`${tripPath(id)}/flights/search?${placeQuery(flightQuery(query))}`);
    if (!Array.isArray(result?.flights)) throw new Error('Сервис авиапоиска вернул некорректные данные.');
    return result;
  },
  async getActivities(id) {
    const result = await request(`${tripPath(id)}/activities`);
    return result.activities.map(activityDetails);
  },
  async getPlaceCategories(id) {
    const result = await request(`${tripPath(id)}/places/categories`);
    return result.categories;
  },
  async findPlaceCities(id, query, countryCode) {
    return request(`${tripPath(id)}/places/cities?${placeQuery({ query, countryCode })}`);
  },
  async searchPlaces(id, { city, countryCode, cityId, category, limit, sort }) {
    return request(`${tripPath(id)}/places/search?${placeQuery({ city, countryCode, cityId, category, limit, sort })}`);
  },
  async previewPlace(id, sourceUrl) {
    return request(`${tripPath(id)}/places/import`, { method: 'POST', body: { sourceUrl } });
  },
  async createActivity(id, body) {
    return request(`${tripPath(id)}/activities`, { method: 'POST', body });
  },
  async recognizeReceipt(id, file, { signal } = {}) {
    tripPath(id);
    if (!(file instanceof Blob) || !['image/jpeg', 'image/png'].includes(file.type)) {
      throw new Error('Выберите изображение JPEG или PNG.');
    }
    if (!file.size || file.size > 10 * 1024 * 1024) {
      throw new Error('Размер изображения должен быть от 1 байта до 10 МиБ.');
    }
    const body = new FormData();
    body.append('file', file, file.name || 'receipt');
    const controller = new AbortController();
    const abort = () => controller.abort();
    if (signal?.aborted) abort();
    else signal?.addEventListener('abort', abort, { once: true });
    let timedOut = false;
    const timeout = setTimeout(() => { timedOut = true; abort(); }, 75000);
    try {
      controller.signal.throwIfAborted();
      const result = await request(`/expenses/recognize?${placeQuery({ tripId: id })}`, {
        method: 'POST', body, signal: controller.signal,
      });
      return receiptSuggestions(result);
    } catch (error) {
      if (timedOut) throw new Error('Распознавание заняло больше 75 секунд. Заполните расход вручную или повторите попытку.');
      if (signal?.aborted) throw new Error('Распознавание отменено.');
      if (error.status === 502 && error.code === 'OCR_SERVICE_ERROR') {
        error.message = 'Сервис распознавания временно недоступен. Заполните расход вручную или повторите попытку.';
      }
      throw error;
    } finally {
      clearTimeout(timeout);
      signal?.removeEventListener('abort', abort);
    }
  },
};

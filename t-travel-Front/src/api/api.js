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

async function request(path, { method = 'GET', body, anonymous = false, token = readSession()?.token } = {}) {
  const headers = { Accept: 'application/json' };
  if (!anonymous) {
    if (!token) throw new Error('Войдите в аккаунт');
    headers.Authorization = `Bearer ${token}`;
  }
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  let response;
  try {
    response = await fetch(`/api${path}`, {
      method, headers, body: body === undefined ? undefined : JSON.stringify(body),
      cache: 'no-store', redirect: 'error',
    });
  } catch {
    throw new Error('Не удалось связаться с сервером. Проверьте подключение к API.');
  }
  let data = null;
  if (response.headers.get('content-type')?.includes('json')) {
    try { data = await response.json(); } catch { data = null; }
  }
  if (!response.ok) {
    if (response.status === 401 && !anonymous && token === readSession()?.token) {
      api.logout();
      window.dispatchEvent(new Event('ttravel:unauthorized'));
    }
    const error = new Error(response.status === 401 ? 'Сессия истекла. Войдите снова.' :
      data?.message || data?.title || `Ошибка сервера (${response.status})`);
    error.status = response.status;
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

function tripPath(id) {
  if (!/^\d+$/.test(String(id))) throw new Error('Некорректный номер поездки');
  return `/trips/${id}`;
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
      fromUserId: userId(debt.fromMemberId), toUserId: userId(debt.toMemberId),
      amount: debt.amount, paid: false, title: 'Итоговый долг',
    })),
    details: activityData.activities.map(activity => ({
      id: String(activity.activityId), title: activity.title, category: categoryOf(activity.type),
      date: activity.scheduledAt ? new Date(activity.scheduledAt).toLocaleDateString('ru-RU') : 'Без даты',
      time: activity.scheduledAt ? new Date(activity.scheduledAt).toLocaleTimeString('ru-RU', { hour: '2-digit', minute: '2-digit' }) : '',
      description: [activity.description, activity.location].filter(Boolean).join(' · '),
    })),
    history: logData.logs.map(log => ({
      id: String(log.logId), title: log.actionMessage, date: dateLabel(log.timestamp),
      change: log.amount == null ? '' : `${log.amount} ₽`, type: log.actionType,
    })),
  };
}

async function unavailable() {
  throw new Error('Эта операция пока не подключена к API. Данные не изменены.');
}

export const api = {
  getSession() { return readSession()?.user || null; },
  async requestCode(phone) {
    return request('/auth/phone/send-code', { method: 'POST', body: { phone }, anonymous: true });
  },
  async verifyCode(phone, code) {
    const result = await request('/auth/phone/verify-code', { method: 'POST', body: { phone, code }, anonymous: true });
    if (!result.token) throw new Error('Сервер не вернул токен');
    const user = await request('/user/profile', { token: result.token });
    if (user.userId !== result.userId || typeof user.name !== 'string') throw new Error('Некорректный профиль пользователя');
    saveSession(result.token, user);
    return { user, isNewUser: result.isNewUser };
  },
  async getProfile() {
    const token = readSession()?.token;
    const user = await request('/user/profile', { token });
    if (!user.userId || typeof user.name !== 'string') throw new Error('Некорректный профиль пользователя');
    if (readSession()?.token === token) saveSession(token, user);
    return user;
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
  addExpense: unavailable,
  confirmDebt: unavailable,
  importDetails: unavailable,
  recognizeReceipt: unavailable,
};

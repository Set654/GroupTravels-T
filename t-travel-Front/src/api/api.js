import { makeDemoTrips } from './demoData.js';

const STORAGE_KEY = 'ttravel-demo-v1';
const SESSION_KEY = 'ttravel-session-v1';
let pendingPhone = '';

function readTrips() {
  const saved = localStorage.getItem(STORAGE_KEY);
  if (saved) return JSON.parse(saved);
  const trips = makeDemoTrips();
  saveTrips(trips);
  return trips;
}

function saveTrips(trips) {
  localStorage.setItem(STORAGE_KEY, JSON.stringify(trips));
}

function updateTrip(id, change) {
  const trips = readTrips();
  const trip = trips.find(item => item.id === id);
  if (!trip) throw new Error('Поездка не найдена');
  change(trip);
  saveTrips(trips);
  return trip;
}

function dateLabel() {
  return new Date().toLocaleString('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit' });
}

export const api = {
  getSession() {
    return JSON.parse(sessionStorage.getItem(SESSION_KEY) || 'null');
  },
  async requestCode(phone) {
    if (phone.replace(/\D/g, '').length !== 11) throw new Error('Введите номер из 11 цифр');
    pendingPhone = phone;
    return { success: true };
  },
  async verifyCode(phone, code) {
    if (phone !== pendingPhone || code !== '1234') throw new Error('Неверный код подтверждения');
    const user = { name: 'Алексей', phone };
    sessionStorage.setItem(SESSION_KEY, JSON.stringify(user));
    return user;
  },
  async updateProfile(name) {
    const previous = api.getSession();
    const user = { ...previous, name: name.trim() || 'Алексей' };
    if (previous?.name && previous.name !== user.name) {
      const rename = value => value === previous.name ? user.name : value;
      const trips = readTrips();
      for (const trip of trips) {
        trip.members = trip.members.map(rename);
        trip.expenses = trip.expenses.map(expense => ({ ...expense, payer: rename(expense.payer), shares: expense.shares.map(share => ({ ...share, name: rename(share.name) })) }));
        trip.debts = trip.debts.map(debt => ({ ...debt, from: rename(debt.from), to: rename(debt.to) }));
      }
      saveTrips(trips);
    }
    sessionStorage.setItem(SESSION_KEY, JSON.stringify(user));
    return user;
  },
  logout() { sessionStorage.removeItem(SESSION_KEY); },
  async getTrips() { return readTrips(); },
  async getTrip(id) { return readTrips().find(trip => trip.id === id) || null; },
  async createTrip(data) {
    const trips = readTrips();
    const today = new Date().toISOString().slice(0, 10);
    const trip = { ...data, id: crypto.randomUUID(), status: data.start > today ? 'future' : data.end < today ? 'past' : 'active', members: [api.getSession()?.name || 'Алексей'], invitations: [], expenses: [], debts: [], details: [], history: [] };
    trips.unshift(trip);
    saveTrips(trips);
    return trip;
  },
  async invite(id, phone) {
    if (phone.replace(/\D/g, '').length !== 11) throw new Error('Введите номер из 11 цифр');
    return updateTrip(id, trip => {
      if (trip.invitations.some(item => item.phone === phone)) throw new Error('Приглашение уже отправлено');
      trip.invitations.push({ id: crypto.randomUUID(), phone, status: 'Ожидает подтверждения' });
    });
  },
  async removeInvitation(id, invitationId) {
    return updateTrip(id, trip => { trip.invitations = trip.invitations.filter(item => item.id !== invitationId); });
  },
  async addMember(id, name) {
    return updateTrip(id, trip => {
      if (!name.trim() || trip.members.includes(name.trim())) throw new Error('Введите уникальное имя');
      trip.members.push(name.trim());
      trip.history.unshift({ id: crypto.randomUUID(), type: 'invite', title: `Добавлен участник ${name.trim()}`, date: dateLabel(), change: '' });
    });
  },
  async addExpense(id, data) {
    return updateTrip(id, trip => {
      trip.expenses.unshift({ ...data, id: crypto.randomUUID(), date: dateLabel() });
      for (const share of data.shares) {
        if (share.name !== data.payer && share.amount > 0) {
          trip.debts.push({ id: crypto.randomUUID(), from: share.name, to: data.payer, amount: share.amount, title: data.title, split: data.split || 'equal', paid: false });
        }
      }
      trip.history.unshift({ id: crypto.randomUUID(), type: 'add', title: `${api.getSession()?.name || 'Алексей'} добавил расход «${data.title}»`, date: dateLabel(), change: `${data.amount} ₽` });
    });
  },
  async confirmDebt(id, debtId) {
    return updateTrip(id, trip => {
      const debt = trip.debts.find(item => item.id === debtId);
      if (!debt || debt.paid) return;
      debt.paid = true;
      trip.history.unshift({ id: crypto.randomUUID(), type: 'confirm', title: `Подтверждён возврат: ${debt.from} → ${debt.to}`, date: dateLabel(), change: `${debt.amount} ₽` });
    });
  },
  async importDetails(id) {
    return updateTrip(id, trip => {
      trip.details.push({ id: crypto.randomUUID(), date: new Date().toLocaleDateString('ru-RU', {day:'numeric', month:'long'}), time: '10:50', title: 'Импортированное событие', description: 'Демонстрационные данные вместо парсера', document: 'Билет', category: 'transport' });
    });
  },
  async recognizeReceipt() { return { title: 'Продукты', amount: 600, category: 'food' }; },
};

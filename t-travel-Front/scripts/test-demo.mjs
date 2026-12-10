import assert from 'node:assert/strict';
import { api } from '../src/api/api.js';
function memoryStorage() {
  const values = new Map();
  return {
    getItem: key => values.get(key) ?? null,
    setItem: (key, value) => values.set(key, String(value)),
    removeItem: key => values.delete(key)
  };
}
globalThis.localStorage = memoryStorage();
globalThis.sessionStorage = memoryStorage();
assert.equal(api.getSession(), null);
await assert.rejects(api.requestCode('123'));
await api.requestCode('8 800 555-35-35');
await assert.rejects(api.verifyCode('8 800 555-35-35', '1111'));
await api.verifyCode('8 800 555-35-35', '1234');
assert.equal(api.getSession().name, 'Алексей');
let trips = await api.getTrips();
assert.equal(trips.length, 6);
assert.equal(trips[0].expenses.reduce((sum, item) => sum + item.amount, 0), 24000);
await api.updateProfile('Тест');
assert.equal((await api.getTrip('1')).members[0], 'Тест');
let trip = await api.createTrip({name:'Новая поездка', start:'2027-01-01', end:'2027-01-07', cover:'sea', category:'sea', photo:''});
assert.equal((await api.getTrips()).length, 7);
trip = await api.invite(trip.id, '8 800 555-35-36');
assert.equal(trip.invitations.length, 1);
await assert.rejects(api.invite(trip.id, '8 800 555-35-36'));
trip = await api.removeInvitation(trip.id, trip.invitations[0].id);
assert.equal(trip.invitations.length, 0);
trip = await api.addMember(trip.id, 'Елена');
assert.deepEqual(trip.members, ['Тест','Елена']);
trip = await api.addExpense(trip.id, {title:'Ужин',amount:600,category:'food',payer:'Тест',shares:[{name:'Тест',amount:300},{name:'Елена',amount:300}]});
assert.equal(trip.expenses.length, 1);
assert.equal(trip.debts[0].amount, 300);
assert.equal(trip.debts[0].paid, false);
trip = await api.confirmDebt(trip.id, trip.debts[0].id);
assert.equal(trip.debts[0].paid, true);
assert.equal((await api.getTrip(trip.id)).history.length, 3);
trip = await api.importDetails(trip.id);
assert.equal(trip.details.length, 1);
assert.equal((await api.recognizeReceipt()).amount, 600);
api.logout();
assert.equal(api.getSession(), null);
console.log('Demo API: all tests passed');

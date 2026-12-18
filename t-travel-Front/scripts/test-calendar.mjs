import assert from 'node:assert/strict';
import { dateKey, monthDays } from '../src/components/calendar.js';

const december = monthDays(2026, 11);
assert.equal(december.length, 42);
assert.equal(december[0].key, '2026-11-30');
assert.equal(december[0].outside, true);
assert.equal(december[1].key, '2026-12-01');
assert.equal(december[5].weekend, true);
assert.equal(december.filter(day => !day.outside).length, 31);
assert.equal(monthDays(2028, 1).filter(day => !day.outside).length, 29);
assert.equal(monthDays(2027, 1).filter(day => !day.outside).length, 28);
assert.equal(dateKey(new Date(2027, 0, 1)), '2027-01-01');
assert.equal(monthDays(2027, 0)[0].key, '2026-12-28');
console.log('Calendar: all tests passed');

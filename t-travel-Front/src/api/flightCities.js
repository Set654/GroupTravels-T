import rows from '../data/flight-cities.json' with { type: 'json' };

const cities = rows.map(([name, code, countryCode, englishName]) => ({ name, code, countryCode, englishName }));

const normalize = value => value.trim().toLowerCase().replace(/ё/g, 'е')
  .replace(/[-‐‑–—\s]+/g, ' ');

const indexedCities = cities.map(city => ({
  city,
  name: normalize(city.name),
  english: normalize(city.englishName),
  code: city.code.toLowerCase(),
}));
const citiesByCode = new Map(cities.map(city => [city.code, city]));
const nameCounts = new Map();
for (const item of indexedCities) {
  for (const name of new Set([item.name, item.english])) {
    nameCounts.set(name, (nameCounts.get(name) || 0) + 1);
  }
}
const countries = new Intl.DisplayNames(['ru'], { type: 'region' });

export function getFlightCity(code) {
  return citiesByCode.get(code) ?? null;
}

export function flightCityLabel(city) {
  return `${city.name} · ${city.code}`;
}

export function flightCityCountry(city) {
  if (nameCounts.get(normalize(city.name)) > 1 || nameCounts.get(normalize(city.englishName)) > 1) {
    return countries.of(city.countryCode);
  }
  return '';
}

export function searchFlightCities(query, limit = 8) {
  const value = normalize(query);
  if (!value) return [];

  function rank(item) {
    if (item.code === value || item.name === value || item.english === value) return 0;
    if (item.name.startsWith(value) || item.english.startsWith(value)) return 1;
    if (item.code.startsWith(value)) return 2;
    if (item.name.includes(value) || item.english.includes(value)) return 3;
    return -1;
  }

  return indexedCities.map(item => ({ city: item.city, rank: rank(item) }))
    .filter(item => item.rank >= 0)
    .sort((a, b) => a.rank - b.rank || a.city.name.localeCompare(b.city.name, 'ru') || a.city.code.localeCompare(b.city.code))
    .slice(0, limit)
    .map(item => item.city);
}

export const todayUtc = () => new Date().toISOString().slice(0, 10);

export function flightQuery({ origin, destination, departureDate }, today = todayUtc()) {
  const from = origin.trim().toUpperCase();
  const to = destination.trim().toUpperCase();
  if (!/^[A-Z]{3}$/.test(from) || !/^[A-Z]{3}$/.test(to)) {
    throw new Error('Укажите IATA-коды из трёх латинских букв, например MOW и LED.');
  }
  if (from === to) throw new Error('Пункты отправления и назначения должны различаться.');
  const date = new Date(departureDate);
  if (!/^\d{4}-\d{2}-\d{2}$/.test(departureDate) || !Number.isFinite(date.getTime()) ||
      date.toISOString().slice(0, 10) !== departureDate || departureDate < today) {
    throw new Error('Укажите дату вылета не ранее сегодняшнего дня (UTC).');
  }
  return { origin: from, destination: to, departureDate };
}

export function flightLabels(flight) {
  const departure = flight.departureAt ? new Date(flight.departureAt) : null;
  const date = flight.departureDate.split('-').reverse().join('.');
  const departureUtc = departure?.toISOString();
  const utcDate = departureUtc?.slice(0, 10).split('-').reverse().join('.');
  return {
    route: `${flight.origin} → ${flight.destination}`,
    date,
    time: departureUtc ? `${utcDate === date ? '' : utcDate + ' '}${departureUtc.slice(11, 16)} UTC` : 'Время не указано',
    airline: [flight.airline, flight.flightNumber].filter(Boolean).join(' · ') || 'Не указана',
    price: `${flight.price.toLocaleString('ru-RU', { maximumFractionDigits: 2 })} ${flight.currency}`,
    transfers: flight.transfers == null ? 'Не указаны' : flight.transfers === 0 ? 'Без пересадок' : String(flight.transfers),
  };
}

export function flightPayload(flight) {
  const labels = flightLabels(flight);
  const scheduledAt = flight.departureAt ? new Date(flight.departureAt).toISOString() : null;
  // The public Activity DTO has no separate flight price or airline fields.
  const description = [
    `Дата вылета: ${labels.date}`,
    `Время: ${labels.time}`,
    `Авиакомпания / рейс: ${labels.airline.slice(0, 200)}`,
    `Цена при поиске: ${labels.price}`,
    `Пересадки: ${labels.transfers}`,
  ].join(' · ');
  return {
    type: 'Flight',
    title: `Рейс ${labels.route}`,
    location: labels.route,
    description,
    sourceUrl: flight.bookingUrl ?? null,
    scheduledAt,
    attributions: [],
  };
}

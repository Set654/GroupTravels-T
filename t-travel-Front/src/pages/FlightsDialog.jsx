import { useRef, useState } from 'react';
import { api } from '../api/api.js';
import { flightLabels, flightPayload, todayUtc } from '../api/flights.js';
import { Button, Modal } from '../components/ui.jsx';
import { SingleDate } from '../components/DateRange.jsx';
import FlightCityInput from '../components/FlightCityInput.jsx';
import { PlaceSources } from './PlacesDialog.jsx';
import './PlacesDialog.css';

export default function FlightsDialog({ tripId, startDate, onClose, onSaved }) {
  const [query, setQuery] = useState({
    origin: '', destination: '', departureDate: startDate >= todayUtc() ? startDate : '',
  });
  const [results, setResults] = useState(null);
  const [busy, setBusy] = useState('');
  const [error, setError] = useState('');
  const [saveState, setSaveState] = useState('');
  const inFlight = useRef(false);

  function updateField(key, value) {
    setQuery(current => ({ ...current, [key]: value }));
    setResults(null);
    setError('');
  }

  async function run(action, operation) {
    if (inFlight.current) return;
    inFlight.current = true;
    setBusy(operation);
    setError('');
    try { await action(); }
    catch (e) { setError(e.message); }
    finally { inFlight.current = false; setBusy(''); }
  }

  const sameCity = query.origin && query.origin === query.destination;
  const canSearch = query.origin && query.destination && !sameCity && query.departureDate >= todayUtc();
  function search(event) {
    event.preventDefault();
    if (!canSearch) return;
    return run(async () => {
      setResults(null);
      const response = await api.searchFlights(tripId, query);
      setResults(response);
    }, 'search');
  }

  function save(flight) {
    if (saveState) return;
    return run(async () => {
      const body = flightPayload(flight);
      try { await api.createActivity(tripId, body); }
      catch (e) {
        if (!e.status || e.status >= 500) setSaveState('uncertain');
        throw e;
      }
      setSaveState('saved');
      await onSaved('Рейс добавлен в план поездки.');
    }, 'save');
  }

  const close = () => { if (!inFlight.current) onClose(); };
  return <Modal className="places-modal" onClose={close}>
    <h1>Поиск авиабилетов</h1>
    {saveState ? <div className="places-fields">
      <p role="status">{saveState === 'saved' ? 'Рейс сохранён.' : 'Не удалось подтвердить результат сохранения. Проверьте план перед повторным добавлением, чтобы не создать дубликат.'}</p>
      <Button disabled={!!busy} onClick={() => run(() => onSaved(saveState === 'saved' ? 'Рейс добавлен в план поездки.' : ''), 'refresh')}>Обновить план поездки</Button>
    </div> : <>
      <form className="places-fields flight-search-form" onSubmit={search}>
        <div className="flight-route-fields">
          <FlightCityInput label="Откуда (IATA)" placeholder="Например, Москва" value={query.origin} disabled={!!busy} onChange={code => updateField('origin', code)}/>
          <FlightCityInput label="Куда (IATA)" placeholder="Например, Казань" value={query.destination} disabled={!!busy} onChange={code => updateField('destination', code)}/>
        </div>
        <SingleDate value={query.departureDate} minDate={todayUtc()} disabled={!!busy} onChange={date => updateField('departureDate', date)}/>
        {sameCity && <p className="form-error" role="alert">Города отправления и назначения должны различаться.</p>}
        <Button className={results?.flights.length ? "flight-search-again" : "flight-search-submit"} type="submit" disabled={!!busy || !canSearch}>{busy === 'search' ? 'Поиск…' : 'Найти билеты'}</Button>
      </form>
      {results && <div className="places-fields flight-search-results">
        {results.flights.length > 0 && <p className="small muted">Предложения из Aviasales. Цена и наличие могут измениться. Время вылета указано в UTC.</p>}
        {results.flights.map((flight, index) => {
          const labels = flightLabels(flight);
          return <article className="place-result" key={index}>
            <div className="flight-result-heading"><h3>{labels.route}</h3><strong>{labels.price}</strong></div>
            <p className="small">Вылет: {labels.date} · {labels.time}</p>
            <p className="small">Авиакомпания / рейс: {labels.airline}</p>
            <p className="small">Пересадки: {labels.transfers}</p>
            <PlaceSources sourceUrl={flight.bookingUrl} linkLabel="Предложение на Aviasales"/>
            <Button disabled={!!busy} onClick={() => save(flight)}>Сохранить в поездку</Button>
          </article>;
        })}
        {!results.flights.length && <p className="empty" role="status">Билеты не найдены. Попробуйте другую дату или маршрут.</p>}
      </div>}
    </>}
    {busy && <p className="small muted" role="status">{busy === 'save' ? 'Сохранение рейса…' : busy === 'refresh' ? 'Загрузка плана…' : 'Загрузка результатов…'}</p>}
    {error && <p className="form-error" role="alert">{error}</p>}
    <div className="modal-actions desktop-only"><Button variant="secondary" disabled={!!busy} onClick={close}>Закрыть</Button></div>
  </Modal>;
}

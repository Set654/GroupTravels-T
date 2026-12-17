import { useRef, useState } from 'react';
import { api } from '../api/api.js';
import { flightLabels, flightPayload, todayUtc } from '../api/flights.js';
import { Button, Field, Modal } from '../components/ui.jsx';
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

  function search(event) {
    event.preventDefault();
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
      <form className="places-fields" onSubmit={search}>
        <div className="flight-route-fields">
          <Field label="Откуда (IATA)"><input className="native-input" required minLength={3} maxLength={3} pattern="[A-Za-z]{3}" placeholder="MOW" value={query.origin} disabled={!!busy} onChange={e => updateField('origin', e.target.value.toUpperCase())}/></Field>
          <Field label="Куда (IATA)"><input className="native-input" required minLength={3} maxLength={3} pattern="[A-Za-z]{3}" placeholder="LED" value={query.destination} disabled={!!busy} onChange={e => updateField('destination', e.target.value.toUpperCase())}/></Field>
        </div>
        <Field label="Дата вылета"><input className="native-input" type="date" min={todayUtc()} required value={query.departureDate} disabled={!!busy} onChange={e => updateField('departureDate', e.target.value)}/></Field>
        <Button type="submit" disabled={!!busy}>{busy === 'search' ? 'Поиск…' : 'Найти билеты'}</Button>
      </form>
      {results && <div className="places-fields">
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
    <div className="modal-actions"><Button variant="secondary" disabled={!!busy} onClick={close}>Закрыть</Button></div>
  </Modal>;
}

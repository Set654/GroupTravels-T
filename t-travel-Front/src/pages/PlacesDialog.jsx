import { useEffect, useRef, useState } from 'react';
import { api, sightPayload } from '../api/api.js';
import { Button, Field, Modal, SelectInput } from '../components/ui.jsx';
import './PlacesDialog.css';

function safeLink(value) {
  try {
    const url = new URL(value);
    return url.protocol === 'https:' && !url.username && !url.password && !url.port ? url.href : null;
  } catch { return null; }
}

export function PlaceSources({ attributions = [], sourceUrl, linkLabel = 'Ссылка на место' }) {
  const link = safeLink(sourceUrl);
  if (!link && !attributions.length) return null;
  return <div className="place-sources small">
    {link && <a href={link} target="_blank" rel="noopener noreferrer">{linkLabel}</a>}
    {!!attributions.length && <div>Источники: {attributions.map((item, index) => {
      const href = safeLink(item.url);
      return <span key={index}>{index > 0 && ', '}{href ? <a href={href} target="_blank" rel="noopener noreferrer">{item.name}</a> : item.name}</span>;
    })}</div>}
  </div>;
}

export default function PlacesDialog({ tripId, mode, onClose, onSaved }) {
  const [city, setCity] = useState('');
  const [category, setCategory] = useState('sights');
  const [categories, setCategories] = useState([]);
  const [categoryLoading, setCategoryLoading] = useState(mode === 'search');
  const [categoryRetry, setCategoryRetry] = useState(0);
  const [categoryError, setCategoryError] = useState('');
  const [sourceUrl, setSourceUrl] = useState('');
  const [candidates, setCandidates] = useState(null);
  const [results, setResults] = useState(null);
  const [preview, setPreview] = useState(null);
  const [fields, setFields] = useState({ title: '', location: '', description: '', scheduledAt: '' });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [saveState, setSaveState] = useState('');
  const inFlight = useRef(false);

  useEffect(() => {
    if (mode !== 'search') return;
    let active = true;
    setCategoryLoading(true);
    setCategoryError('');
    api.getPlaceCategories(tripId).then(items => {
      if (!items.length) throw new Error('Категории не найдены.');
      if (active) {
        setCategories(items);
        setCategory(current => items.some(item => item.code === current) ? current : items[0].code);
      }
    }).catch(e => { if (active) setCategoryError(e.message); })
      .finally(() => { if (active) setCategoryLoading(false); });
    return () => { active = false; };
  }, [tripId, mode, categoryRetry]);

  async function run(action) {
    if (inFlight.current) return;
    inFlight.current = true;
    setBusy(true);
    setError('');
    try { await action(); }
    catch (e) { setError(e.message); }
    finally { inFlight.current = false; setBusy(false); }
  }

  function search(query) {
    return run(async () => {
      setResults(null);
      setCandidates(null);
      try { setResults(await api.searchPlaces(tripId, query)); }
      catch (e) {
        if (e.status === 409 && e.code === 'CITY_SELECTION_REQUIRED' && e.candidates.length) {
          setCandidates({ cities: e.candidates, query });
        } else throw e;
      }
    });
  }

  function findCities() {
    return run(async () => {
      setResults(null);
      setCandidates(null);
      const query = { city: city.trim(), category };
      const response = await api.findPlaceCities(tripId, query.city);
      setCandidates({ cities: response.cities, attributions: response.attributions, query });
    });
  }

  function choosePlace(place, attributions) {
    setPreview({ place, attributions });
    setFields({ title: place.name ?? '', location: place.address ?? '', description: place.description ?? '', scheduledAt: '' });
    setError('');
  }

  function importPlace(event) {
    event.preventDefault();
    return run(async () => {
      const response = await api.previewPlace(tripId, sourceUrl.trim());
      choosePlace(response.place, response.attributions);
    });
  }

  function updateField(key, value) { setFields(current => ({ ...current, [key]: value })); }

  function save(event) {
    event.preventDefault();
    if (saveState) return;
    return run(async () => {
      const body = sightPayload(preview, fields);
      try { await api.createActivity(tripId, body); }
      catch (e) {
        if (!e.status || e.status >= 500) setSaveState('uncertain');
        throw e;
      }
      setSaveState('saved');
      await onSaved('Место добавлено в план поездки.');
    });
  }

  const close = () => { if (!inFlight.current) onClose(); };
  const clearSearch = () => { setResults(null); setCandidates(null); setError(''); };

  return <Modal className="places-modal" onClose={close}>
    <h1>{preview ? 'Добавить место' : mode === 'search' ? 'Поиск мест' : 'Импорт по ссылке'}</h1>
    {saveState ? <div className="places-fields">
      <p>{saveState === 'saved' ? 'Место сохранено. Обновите план, если он ещё не загрузился.' : 'Не удалось подтвердить результат сохранения. Проверьте план перед повторным добавлением, чтобы не создать дубликат.'}</p>
      <Button disabled={busy} onClick={() => run(() => onSaved(saveState === 'saved' ? 'Место добавлено в план поездки.' : ''))}>Обновить план поездки</Button>
    </div> : preview ? <form className="places-fields" onSubmit={save}>
      <Field label="Название"><input className="native-input" required maxLength={100} value={fields.title} onChange={e => updateField('title', e.target.value)} disabled={busy}/></Field>
      <Field label="Адрес / место"><input className="native-input" required maxLength={255} value={fields.location} placeholder="Укажите адрес или место" onChange={e => updateField('location', e.target.value)} disabled={busy}/></Field>
      {!preview.place.address && <p className="small muted">Адрес не найден. Заполните его вручную.</p>}
      <Field label="Описание"><textarea className="native-input places-description" maxLength={500} value={fields.description} onChange={e => updateField('description', e.target.value)} disabled={busy}/></Field>
      <Field label="Дата и время (необязательно)"><input className="native-input" type="datetime-local" value={fields.scheduledAt} onChange={e => updateField('scheduledAt', e.target.value)} disabled={busy}/></Field>
      <p className="small muted">Время указывается в часовом поясе устройства.</p>
      <PlaceSources attributions={preview.attributions} sourceUrl={preview.place.sourceUrl}/>
      <div className="modal-actions"><Button variant="secondary" disabled={busy} onClick={() => {setPreview(null); setError('');}}>Назад</Button><Button type="submit" disabled={busy || !fields.title.trim() || !fields.location.trim()}>{busy ? 'Сохранение…' : 'Добавить в поездку'}</Button></div>
    </form> : mode === 'search' ? <>
      <form className="places-fields" onSubmit={e => {e.preventDefault(); search({ city: city.trim(), category });}}>
        <Field label="Город"><input className="native-input" required maxLength={200} value={city} placeholder="Например, Анапа 2017" disabled={busy} onChange={e => {setCity(e.target.value); clearSearch();}}/></Field>
        <Field label="Категория"><SelectInput aria-label="Категория" value={category} disabled={busy || categoryLoading || !categories.length} onChange={e => {setCategory(e.target.value); clearSearch();}}>{!categories.length && <option value="sights">{categoryLoading ? 'Загрузка…' : 'Нет категорий'}</option>}{categories.map(item => <option key={item.code} value={item.code}>{item.name}</option>)}</SelectInput></Field>
        {categoryError && <div><p className="form-error" role="alert">Не удалось загрузить категории: {categoryError}</p><Button variant="secondary" disabled={categoryLoading} onClick={() => setCategoryRetry(value => value + 1)}>Повторить</Button></div>}
        <div className="places-actions"><Button variant="secondary" disabled={busy || categoryLoading || !categories.length || !city.trim()} onClick={findCities}>Уточнить город</Button><Button type="submit" disabled={busy || categoryLoading || !categories.length || !city.trim()}>{busy ? 'Загрузка…' : 'Найти места'}</Button></div>
      </form>
      {candidates && <div className="places-fields place-candidates"><h3>Выберите город</h3>{candidates.cities.map(item => <Button className="place-city-option" key={item.sourceId} variant="secondary" disabled={busy} onClick={() => search({ ...candidates.query, cityId: item.sourceId })}>{item.displayName || item.name}</Button>)}{!candidates.cities.length && <p className="empty">Города не найдены.</p>}<PlaceSources attributions={candidates.attributions}/></div>}
      {results && <div className="places-fields place-search-results"><h3>{results.city.displayName || results.city.name}</h3><PlaceSources attributions={results.attributions}/>{results.places.map((place, index) => <article className="place-result" key={index}><h3>{place.name || 'Место без названия'}</h3><p className="small">{place.address || 'Адрес не указан'}</p>{place.description && <p className="small">{place.description}</p>}<PlaceSources sourceUrl={place.sourceUrl}/><Button disabled={busy} onClick={() => choosePlace(place, results.attributions)}>Выбрать</Button></article>)}{!results.places.length && <p className="empty">Места не найдены.</p>}</div>}
    </> : <form className="places-fields" onSubmit={importPlace}>
      <Field label="Ссылка на статью Википедии"><input className="native-input" type="url" required maxLength={2048} value={sourceUrl} placeholder="https://ru.wikipedia.org/…" disabled={busy} onChange={e => setSourceUrl(e.target.value)}/></Field>
      <Button type="submit" disabled={busy || !sourceUrl.trim()}>{busy ? 'Загрузка…' : 'Предпросмотр'}</Button>
    </form>}
    {busy && <p className="small muted" role="status">Загрузка…</p>}
    {error && <p className="form-error" role="alert">{error}</p>}
    <div className="modal-actions desktop-only"><Button variant="secondary" disabled={busy} onClick={close}>Закрыть</Button></div>
  </Modal>;
}

import { useState } from 'react';
import { api } from '../api/api.js';
import { covers } from '../api/demoData.js';
import { Button, Cover, Field, Icon, Modal, TextInput } from '../components/ui.jsx';
import './Forms.css';
import DateRange from '../components/DateRange.jsx';

const types = [{id:'nature',name:'Природа'},{id:'city',name:'Город'},{id:'sea',name:'Море'},{id:'mountain',name:'Горы'}];

export function readPhoto(file) {
  return new Promise((resolve, reject) => {
    if (!file) return resolve('');
    if (!file.type.startsWith('image/')) return reject(new Error('Выберите изображение'));
    if (file.size > 2 * 1024 * 1024) return reject(new Error('Для демонстрации выберите фото размером до 2 МБ'));
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result);
    reader.onerror = () => reject(new Error('Не удалось прочитать фото'));
    reader.readAsDataURL(file);
  });
}

export default function CreateTripPage({ onClose, onCreated }) {
  const [name, setName] = useState('');
  const [start, setStart] = useState('');
  const [end, setEnd] = useState('');
  const [category, setCategory] = useState('sea');
  const [coverIndex, setCoverIndex] = useState(0);
  const [photo, setPhoto] = useState('');
  const [error, setError] = useState('');
  const matching = covers.filter(cover => cover.category === category);
  const cover = matching[coverIndex % matching.length];

  function selectCategory(id) { setCategory(id); setCoverIndex(0); setPhoto(''); }
  function changeCover(step) { setPhoto(''); setCoverIndex((coverIndex + step + matching.length) % matching.length); }
  async function upload(event) {
    try { setPhoto(await readPhoto(event.target.files[0])); setError(''); }
    catch (e) { setError(e.message); }
  }
  async function submit(event) {
    event.preventDefault();
    setError('');
    try {
      if (!name.trim()) throw new Error('Введите название поездки');
      if (!start || !end || end < start) throw new Error('Проверьте даты поездки');
      const trip = await api.createTrip({name:name.trim(),start,end,category,cover:cover.id,photo});
      onCreated(trip);
    } catch (e) { setError(e.message); }
  }

  return <Modal onClose={onClose} className="create-trip-modal" step={1}><form onSubmit={submit}>
    <div className="form-heading"><h1>Создайте поездку</h1><p>Запланируйте путешествие и пригласите друзей.</p></div>
    <Field label="Название"><TextInput value={name} onChange={setName} placeholder="Например, Анапа 2017" required maxLength={70}/></Field>
    <DateRange start={start} end={end} onChange={(from, to) => { setStart(from); setEnd(to); }}/>
    <div className="cover-field"><strong>Обложка поездки</strong><p className="small desktop-only">Предпросмотр. API пока сохраняет только HTTPS-ссылку на обложку.</p><p className="small mobile-only">Категории</p><div className="form-columns cover-columns"><div className="cover-choices"><div className="category-grid">{types.map(type => <button key={type.id} type="button" className={`category-choice ${type.id} ${category === type.id ? 'chosen' : ''}`} onClick={() => selectCategory(type.id)} aria-label={type.name} aria-pressed={category === type.id} title={type.name}><Icon name={type.id}/></button>)}</div><label className="file-button button secondary">Загрузить своё фото<input type="file" accept="image/*" onChange={upload}/></label></div><Cover id={cover.id} category={category} photo={photo} className="cover-preview"><button className="cover-arrow left" type="button" aria-label="Предыдущая обложка" onClick={() => changeCover(-1)}><Icon name="arrow"/></button><button className="cover-arrow right" type="button" aria-label="Следующая обложка" onClick={() => changeCover(1)}><Icon name="arrow"/></button></Cover></div></div>
    {error && <p className="form-error">{error}</p>}
    <div className="modal-actions create-actions"><Button className="desktop-only" variant="secondary" onClick={onClose}>Отмена</Button><Button type="submit">Создать поездку</Button></div>
  </form></Modal>;
}

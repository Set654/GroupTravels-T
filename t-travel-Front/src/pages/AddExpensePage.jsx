import { useState } from 'react';
import { api } from '../api/api.js';
import { categories } from '../api/demoData.js';
import { Avatar, Button, Field, Icon, Modal, Tabs, TextInput, money } from '../components/ui.jsx';
import { readPhoto } from './CreateTripPage.jsx';
import './Forms.css';

const splitTabs = [{id:'equal',label:'Поровну'},{id:'manual',label:'Своя сумма'}];

export default function AddExpensePage({ trip, user, onClose, onSaved }) {
  const [title, setTitle] = useState('');
  const [category, setCategory] = useState('food');
  const [amount, setAmount] = useState('');
  const [payer, setPayer] = useState(trip.members.includes(user.name) ? user.name : trip.members[0]);
  const [split, setSplit] = useState('equal');
  const [selected, setSelected] = useState([...trip.members]);
  const [manual, setManual] = useState({});
  const [receipt, setReceipt] = useState('');
  const [receiptName, setReceiptName] = useState('');
  const [error, setError] = useState('');
  const cents = Math.max(0, Math.round((Number(amount) || 0) * 100));
  const count = selected.length;
  const shares = selected.map((name,index) => ({name, amount:split === 'equal' ? (Math.floor(cents / count) + (index < cents % count ? 1 : 0)) / 100 : Math.max(0, Math.round((Number(manual[name]) || 0) * 100)) / 100}));
  const distributed = shares.reduce((sum, item) => sum + Math.round(item.amount*100), 0);

  function toggle(name) {
    setSelected(selected.includes(name) ? selected.filter(value => value !== name) : [...selected,name]);
  }
  async function upload(event) {
    try { const file=event.target.files[0]; setReceipt(await readPhoto(file)); setReceiptName(file?.name || ''); setError(''); }
    catch(e) { setError(e.message); }
  }
  async function recognize(event) {
    try {
      const file = event.target.files[0];
      if (!file) return;
      setReceipt(await readPhoto(file)); setReceiptName(file.name);
      const result = await api.recognizeReceipt();
      setTitle(result.title); setAmount(String(result.amount)); setCategory(result.category); setError('');
    } catch(e) { setError(e.message); }
  }
  async function submit(event) {
    event.preventDefault();
    setError('');
    try {
      if (!title.trim() || !Number.isFinite(Number(amount)) || cents <= 0) throw new Error('Введите название и положительную сумму расхода');
      if (!selected.length) throw new Error('Выберите хотя бы одного участника');
      if (split === 'manual' && selected.some(name => Number(manual[name]) < 0)) throw new Error('Доли не могут быть отрицательными');
      if (distributed !== cents) throw new Error('Распределённая сумма должна совпадать с суммой расхода');
      const updated = await api.addExpense(trip.id, {title:title.trim(),category,amount:cents/100,payer,shares,receipt,receiptName,split});
      onSaved(updated);
    } catch(e) { setError(e.message); }
  }

  return <Modal className="expense-modal" onClose={onClose}><form onSubmit={submit}>
    <div className="expense-modal-heading"><h1>Добавить расход</h1><label className="button primary file-button">Распознать чек<input type="file" accept="image/*" onChange={recognize}/></label></div><p className="expense-trip-name">{trip.name}</p>
    <div className="expense-form-fields"><div className="expense-form-columns"><Field label="Название"><TextInput value={title} onChange={setTitle} placeholder="Например, ужин" required maxLength={70}/></Field><Field label="Категория"><select className="native-input" value={category} onChange={e=>setCategory(e.target.value)}>{categories.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></Field></div>
    <Field label="Сумма расхода"><div className="expense-form-columns"><input className="native-input" type="number" value={amount} onChange={e => setAmount(e.target.value)} placeholder="600" min="0.01" step="0.01" required/><input className="native-input" value="₽ RUB" disabled/></div></Field>
    <Field label="Кто платил"><select className="native-input" value={payer} onChange={e=>setPayer(e.target.value)}>{trip.members.map(name => <option key={name} value={name}>{name === user.name ? 'Вы' : name}</option>)}</select></Field>
    </div>
    <div className="split-heading"><div><strong>За кого</strong><p className="small">Как распределить сумму?</p></div><Tabs className="split-tabs" items={splitTabs} value={split} onChange={setSplit}/></div>
    <div className="split-list">{trip.members.map(name => <div className="split-row" key={name}><label className="split-person"><input type="checkbox" checked={selected.includes(name)} onChange={()=>toggle(name)}/><Avatar name={name} size={32} photo/>{name}</label>{!selected.includes(name) ? <span className="small muted">Не участвует</span> : split === 'equal' ? <span>{money(shares.find(item=>item.name === name)?.amount)}</span> : <div className="manual-amount"><input type="number" min="0" step="0.01" aria-label={`Доля ${name}`} value={manual[name] ?? ''} placeholder="0" onChange={e=>setManual({...manual,[name]:e.target.value})}/><span>₽</span></div>}</div>)}</div>
    <div className="split-summary"><span>{split === 'equal' ? 'Распределено поровну' : 'Распределено'}</span><strong className={distributed !== cents ? 'negative' : ''}>{money(distributed / 100)} / {money(cents / 100)}</strong></div>
    <label className="receipt-upload"><Icon name="receipt"/> {receiptName || 'Прикрепить фото чека'}<input type="file" accept="image/*" onChange={upload}/></label>
    {error && <p className="form-error">{error}</p>}
    <div className="modal-actions expense-actions"><Button variant="secondary" onClick={onClose}>Отмена</Button><Button type="submit">Добавить расход</Button></div>
  </form></Modal>;
}

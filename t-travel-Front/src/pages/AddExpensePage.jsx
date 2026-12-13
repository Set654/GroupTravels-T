import { useRef, useState } from 'react';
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
  const members = trip.acceptedMembers;
  const [payer, setPayer] = useState(members.find(member => member.userId === user.userId)?.memberId ?? members[0]?.memberId);
  const [split, setSplit] = useState('equal');
  const [selected, setSelected] = useState(members.map(member => member.memberId));
  const [manual, setManual] = useState({});
  const [receipt, setReceipt] = useState('');
  const [receiptName, setReceiptName] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState(false);
  const [uncertain, setUncertain] = useState(false);
  const inFlight = useRef(false);
  const toCents = value => /^\d+(?:\.\d{1,2})?$/.test(String(value)) && Number.isSafeInteger(Math.round(Number(value) * 100)) ? Math.round(Number(value) * 100) : NaN;
  const cents = toCents(amount) || 0;
  const count = selected.length;
  const shares = [...selected].sort((a,b) => a-b).map((memberId,index) => ({memberId, amount:split === 'equal' ? (Math.floor(cents / count) + (index < cents % count ? 1 : 0)) / 100 : (toCents(manual[memberId] || '0') || 0) / 100}));
  const distributed = shares.reduce((sum, item) => sum + Math.round(item.amount*100), 0);

  function toggle(memberId) {
    setSelected(selected.includes(memberId) ? selected.filter(value => value !== memberId) : [...selected,memberId]);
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
    if (inFlight.current) return;
    inFlight.current = true;
    setBusy(true);
    setError('');
    try {
      if (!saved && !uncertain) {
        if (!title.trim() || !Number.isSafeInteger(toCents(amount)) || cents <= 0) throw new Error('Введите название и положительную сумму расхода с точностью до копейки');
        if (!members.some(member => member.memberId === payer)) throw new Error('Выберите плательщика');
        if (!selected.length) throw new Error('Выберите хотя бы одного участника');
        if (split === 'manual' && selected.some(id => !Number.isSafeInteger(toCents(manual[id] || '0')))) throw new Error('Проверьте суммы долей');
        if (distributed !== cents) throw new Error('Распределённая сумма должна совпадать с суммой расхода');
        if (receipt) throw new Error('Загрузка чека пока не подключена. Уберите фото чека.');
        try {
          await api.addExpense(trip.id, {title:title.trim(),category,amount:cents/100,payer,shares,split});
        } catch (e) {
          if (!e.status || e.status >= 500) {
            setUncertain(true);
            throw new Error('Не удалось подтвердить запись расхода. Обновите поездку и проверьте список, прежде чем добавлять его снова.');
          }
          throw e;
        }
        setSaved(true);
      }
      try { onSaved(await api.getTrip(trip.id)); }
      catch { setError('Не удалось обновить поездку. Повторите загрузку, не создавая новый расход.'); }
    } catch(e) { setError(e.message); }
    finally { inFlight.current = false; setBusy(false); }
  }

  return <Modal className="expense-modal" onClose={busy || saved || uncertain ? undefined : onClose}><form onSubmit={submit}>
    <div className="expense-modal-heading"><h1>Добавить расход</h1><label className="button primary file-button">Распознать чек<input type="file" accept="image/*" onChange={recognize}/></label></div><p className="expense-trip-name">{trip.name}</p>
    <div className="expense-form-fields"><div className="expense-form-columns"><Field label="Название"><TextInput value={title} onChange={setTitle} placeholder="Например, ужин" required maxLength={70}/></Field><Field label="Категория"><select className="native-input" value={category} onChange={e=>setCategory(e.target.value)}>{categories.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></Field></div>
    <Field label="Сумма расхода"><div className="expense-form-columns"><input className="native-input" type="number" value={amount} onChange={e => setAmount(e.target.value)} placeholder="600" min="0.01" step="0.01" required/><input className="native-input" value="₽ RUB" disabled/></div></Field>
    <Field label="Кто платил"><select className="native-input" value={payer ?? ""} onChange={e=>setPayer(Number(e.target.value))}>{members.map(member => <option key={member.memberId} value={member.memberId}>{member.userId === user.userId ? 'Вы' : member.displayName}</option>)}</select></Field>
    </div>
    <div className="split-heading"><div><strong>За кого</strong><p className="small">Как распределить сумму?</p></div><Tabs className="split-tabs" items={splitTabs} value={split} onChange={setSplit}/></div>
    <div className="split-list">{members.map(({memberId, displayName: name}) => <div className="split-row" key={memberId}><label className="split-person"><input type="checkbox" checked={selected.includes(memberId)} onChange={()=>toggle(memberId)}/><Avatar name={name} size={32} photo/>{name}</label>{!selected.includes(memberId) ? <span className="small muted">Не участвует</span> : split === 'equal' ? <span>{money(shares.find(item=>item.memberId === memberId)?.amount)}</span> : <div className="manual-amount"><input type="number" min="0" step="0.01" aria-label={`Доля ${name}`} value={manual[memberId] ?? ''} placeholder="0" onChange={e=>setManual({...manual,[memberId]:e.target.value})}/><span>₽</span></div>}</div>)}</div>
    <div className="split-summary"><span>{split === 'equal' ? 'Распределено поровну' : 'Распределено'}</span><strong className={distributed !== cents ? 'negative' : ''}>{money(distributed / 100)} / {money(cents / 100)}</strong></div>
    <label className="receipt-upload"><Icon name="receipt"/> {receiptName || 'Прикрепить фото чека'}<input type="file" accept="image/*" onChange={upload}/></label>
    {receipt && <Button variant="text" onClick={() => {setReceipt(''); setReceiptName('');}}>Убрать фото чека</Button>}
    {error && <p className="form-error">{error}</p>}
    <div className="modal-actions expense-actions"><Button variant="secondary" disabled={busy || saved || uncertain} onClick={onClose}>Отмена</Button><Button type="submit" formNoValidate={saved || uncertain} disabled={busy}>{busy ? 'Загрузка…' : saved || uncertain ? 'Обновить поездку' : 'Добавить расход'}</Button></div>
  </form></Modal>;
}

import { useEffect, useRef, useState } from 'react';
import { api } from '../api/api.js';
import { categories } from '../api/demoData.js';
import { Avatar, Button, Field, Icon, Modal, SelectInput, Tabs, TextInput, money } from '../components/ui.jsx';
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
  const [receiptName, setReceiptName] = useState('');
  const receiptInput = useRef(null);
  const [recognizing, setRecognizing] = useState(false);
  const [ocrMessage, setOcrMessage] = useState('');
  const [amountSuggestion, setAmountSuggestion] = useState(null);
  const [ocrError, setOcrError] = useState('');
  const recognition = useRef(null);
  useEffect(() => () => {
    recognition.current?.abort();
    recognition.current = null;
  }, []);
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
  function cancelRecognition() {
    recognition.current?.abort();
    recognition.current = null;
    setRecognizing(false);
    setOcrError('');
    setOcrMessage('Распознавание отменено. Заполните расход вручную.');
  }
  async function recognize(event) {
    const file = event.target.files[0];
    event.target.value = '';
    if (!file || recognition.current || inFlight.current || saved || uncertain) return;
    const controller = new AbortController();
    recognition.current = controller;
    setRecognizing(true);
    setReceiptName(file.name);
    setOcrMessage('');
    setOcrError('');
    try {
      const result = await api.recognizeReceipt(trip.id, file, { signal: controller.signal });
      if (recognition.current !== controller) return;
      if (result.title !== undefined) setTitle(result.title);
      setAmount(result.amount ?? '');
      setAmountSuggestion(result.amountSuggestion ?? null);
      if (result.category !== undefined) setCategory(result.category);
      setOcrMessage(Object.keys(result).length ? 'Проверьте распознанные данные и заполните недостающие поля.' : 'Данные не распознаны. Заполните расход вручную.');
    } catch (e) {
      if (recognition.current === controller) setOcrError(e.message);
    } finally {
      if (recognition.current === controller) {
        recognition.current = null;
        setRecognizing(false);
      }
    }
  }
  async function submit(event) {
    event.preventDefault();
    if (inFlight.current || recognition.current) return;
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

  const receiptDisabled = recognizing || busy || saved || uncertain;
  const chooseReceipt = () => receiptInput.current?.click();

  return <Modal className="expense-modal" onClose={busy || saved || uncertain ? undefined : onClose}><form onSubmit={submit}>
    <div className="expense-modal-heading"><h1>Добавить расход</h1><Button disabled={receiptDisabled} onClick={chooseReceipt}>{recognizing ? 'Распознаём…' : 'Распознать чек'}</Button></div>
    <fieldset className="expense-form-fields ocr-fields" disabled={recognizing || busy || saved || uncertain}><div className="expense-form-columns"><Field label="Название"><TextInput value={title} onChange={setTitle} placeholder="Например, ужин" required maxLength={70}/></Field><Field label="Категория"><SelectInput aria-label="Категория" title={categories.find(item => item.id === category)?.name} icon={category} value={category} onChange={e=>setCategory(e.target.value)}>{categories.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</SelectInput></Field></div>
    <Field label="Сумма расхода"><div className="expense-form-columns"><input className="native-input" type="number" value={amount} onChange={e => setAmount(e.target.value)} placeholder="600" min="0.01" step="0.01" required/><input className="native-input" value="₽ RUB" disabled/></div></Field>
    {amountSuggestion && <div className="ocr-currency-note" role="status">
      <p>Распознано: {amountSuggestion.amount} {amountSuggestion.currency || '(валюта неизвестна)'}</p>
      {amountSuggestion.currency ? <p className="small">Введите сумму в рублях вручную. Конвертация не выполняется автоматически.</p> : <>
        <p className="small">Подтвердите, что сумма указана в рублях, или введите сумму в рублях вручную.</p>
        <Button variant="secondary" onClick={() => {setAmount(amountSuggestion.amount); setAmountSuggestion(null);}}>Подтвердить сумму в рублях</Button>
      </>}
    </div>}
    <Field label="Кто платил"><SelectInput aria-label="Кто платил" value={payer ?? ""} onChange={e=>setPayer(Number(e.target.value))}>{members.map(member => <option key={member.memberId} value={member.memberId}>{member.userId === user.userId ? 'Вы' : member.displayName}</option>)}</SelectInput></Field>
    </fieldset>
    <div className="split-heading"><div><strong>За кого</strong><p className="small">Как распределить сумму?</p></div><Tabs className="split-tabs" items={splitTabs} value={split} onChange={setSplit}/></div>
    <div className="split-list">{members.map(({memberId, displayName: name}) => <div className="split-row" key={memberId}><label className="split-person"><input type="checkbox" checked={selected.includes(memberId)} onChange={()=>toggle(memberId)}/><Avatar name={name} size={32} photo/>{name}</label>{!selected.includes(memberId) ? <span className="split-inactive">Не участвует</span> : split === 'equal' ? <span>{money(shares.find(item=>item.memberId === memberId)?.amount)}</span> : <div className="manual-amount"><input type="number" min="0" step="0.01" aria-label={`Доля ${name}`} value={manual[memberId] ?? ''} placeholder="0" onChange={e=>setManual({...manual,[memberId]:e.target.value})}/><span>₽</span></div>}</div>)}</div>
    <div className="split-summary"><span>{split === 'equal' ? 'Распределено поровну' : 'Распределено'}</span><strong className={distributed !== cents ? 'negative' : ''}>{money(distributed / 100)} / {money(cents / 100)}</strong></div>
    <input ref={receiptInput} type="file" hidden accept="image/jpeg,image/png,.jpg,.jpeg,.png" disabled={receiptDisabled} onChange={recognize}/>
    <button className="receipt-upload" type="button" disabled={receiptDisabled} onClick={chooseReceipt}><Icon name="receipt"/>Прикрепить фото чека</button>
    <p className="small muted receipt-formats">JPEG или PNG, до 10 МиБ.</p>
    {receiptName && <p className="small muted receipt-filename">Выбрано: {receiptName}</p>}
    <p className="small muted">Фото используется только для распознавания и не прикрепляется к расходу.</p>
    {recognizing && <div className="ocr-progress"><p className="small" role="status">Распознавание чека (до 75 секунд)…</p><Button variant="text" onClick={cancelRecognition}>Отменить распознавание</Button></div>}
    {ocrMessage && <p className="small" role="status">{ocrMessage}</p>}
    {ocrError && <p className="form-error" role="alert">{ocrError} Можно заполнить форму вручную.</p>}
    {error && <p className="form-error">{error}</p>}
    <div className="modal-actions expense-actions"><Button variant="secondary" disabled={busy || saved || uncertain} onClick={onClose}>Отмена</Button><Button type="submit" formNoValidate={saved || uncertain} disabled={busy || recognizing}>{busy ? 'Загрузка…' : saved || uncertain ? 'Обновить поездку' : 'Добавить расход'}</Button></div>
  </form></Modal>;
}

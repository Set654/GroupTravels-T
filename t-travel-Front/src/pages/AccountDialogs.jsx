import { useEffect, useRef, useState } from 'react';
import { api } from '../api/api.js';
import { Button, Field, Modal, TextInput, dateRange } from '../components/ui.jsx';

export function ProfileDialog({ user, onSave, onClose }) {
  const [name, setName] = useState(user.name);
  const [email, setEmail] = useState(user.email ?? '');
  const [paymentUrl, setPaymentUrl] = useState(user.tbankPaymentUrl ?? '');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const saving = useRef(false);
  async function submit(event) {
    event.preventDefault();
    if (saving.current) return;
    saving.current = true;
    setBusy(true);
    setError('');
    try {
      const changes = {};
      if (name.trim() !== user.name) changes.name = name.trim();
      if ((email.trim() || null) !== (user.email ?? null)) changes.email = email.trim() || null;
      if ((paymentUrl.trim() || null) !== (user.tbankPaymentUrl ?? null)) changes.tbankPaymentUrl = paymentUrl.trim() || null;
      if (Object.keys(changes).length) await onSave(changes);
      onClose();
    } catch (e) { setError(e.message); }
    finally { saving.current = false; setBusy(false); }
  }
  return <Modal onClose={busy ? undefined : onClose}><form onSubmit={submit}>
    <h1>Редактирование профиля</h1>
    <div className="account-fields">
      <Field label="Имя"><TextInput value={name} onChange={setName} maxLength={100} required disabled={busy}/></Field>
      {!user.phone?.startsWith('demo-') && <Field label="Телефон"><input className="native-input" value={user.phone} disabled/></Field>}
      <Field label="Электронная почта"><TextInput type="email" value={email} onChange={setEmail} placeholder="example@mail.ru" disabled={busy}/></Field>
      <Field label="Ссылка Т-Банка"><TextInput type="url" value={paymentUrl} onChange={setPaymentUrl} placeholder="https://www.tbank.ru/rm/…" maxLength={2048} disabled={busy}/></Field>
      <p className="small muted">Чтобы удалить почту или ссылку, очистите соответствующее поле.</p>
    </div>
    {error && <p className="form-error" role="alert">{error}</p>}
    <div className="modal-actions"><Button variant="secondary" disabled={busy} onClick={onClose}>Отмена</Button><Button type="submit" disabled={busy}>{busy ? 'Сохранение…' : 'Сохранить'}</Button></div>
  </form></Modal>;
}

export function InvitationsDialog({ onChanged, onClose }) {
  const [items, setItems] = useState([]);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [retry, setRetry] = useState(0);
  const responding = useRef(false);
  useEffect(() => {
    let active = true;
    setLoading(true);
    setError('');
    api.getInvitations().then(result => {if (active) setItems(result);}).catch(e => {if (active) setError(e.message);}).finally(() => {if (active) setLoading(false);});
    return () => {active = false;};
  }, [retry]);
  async function respond(item, decision) {
    if (responding.current) return;
    responding.current = true;
    setBusy(true);
    setError('');
    try {
      await api.respondInvitation(item.tripId, item.memberId, decision);
      setItems(list => list.filter(value => value.memberId !== item.memberId));
      onChanged();
    } catch (e) { setError(e.message); }
    finally { responding.current = false; setBusy(false); }
  }
  return <Modal onClose={busy ? undefined : onClose}>
    <h1>Входящие приглашения</h1>
    <div className="account-invitations">
      {loading ? <p className="empty">Загрузка…</p> : items.map(item => <article className="account-invitation" key={item.memberId}>
        <h3>{item.tripName}</h3><p className="small">Организатор: {item.organizerName}</p><p className="small muted">{dateRange({start:item.startDate,end:item.endDate})}</p>
        <div className="account-invitation-actions"><Button variant="secondary" disabled={busy || Boolean(error)} onClick={() => respond(item, 'Decline')}>Отклонить</Button><Button disabled={busy || Boolean(error)} onClick={() => respond(item, 'Accept')}>Принять</Button></div>
      </article>)}
      {!loading && !error && !items.length && <p className="empty">Входящих приглашений нет.</p>}
    </div>
    {error && <p className="form-error" role="alert">{error}. Обновите список перед повтором.</p>}
    <div className="modal-actions"><Button variant="secondary" disabled={loading || busy} onClick={() => {setRetry(value => value + 1); onChanged();}}>Обновить</Button><Button disabled={busy} onClick={onClose}>Закрыть</Button></div>
  </Modal>;
}

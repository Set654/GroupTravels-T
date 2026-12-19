import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { api } from '../api/api.js';
import { Button, Icon, Field, Modal, TextInput, countLabel } from '../components/ui.jsx';
import './Forms.css';

export default function InvitePage({ trip, onClose, onUpdate }) {
  const [params] = useSearchParams();
  const firstInvite = params.get('new') === '1';
  const [phone, setPhone] = useState('');
  const [virtual, setVirtual] = useState(false);
  const [name, setName] = useState('');
  const [error, setError] = useState('');
  async function invite(event) {
    event.preventDefault();
    try { setError(''); onUpdate(await api.invite(trip.id, phone)); setPhone(''); }
    catch(e) { setError(e.message); }
  }
  async function addVirtual(event) {
    event.preventDefault();
    try { setError(''); onUpdate(await api.addMember(trip.id, name)); setVirtual(false); setName(''); }
    catch(e) { setError(e.message); }
  }
  async function remove(id) {
    try { onUpdate(await api.removeInvitation(trip.id, id)); }
    catch(e) { setError(e.message); }
  }
  return <Modal className="invite-modal" step={firstInvite ? 2 : undefined} onClose={onClose}>
    <div className="form-heading"><h1>{firstInvite ? 'Пригласите участников' : 'Добавьте участников'}</h1>{firstInvite && <p>Сделайте это сейчас или добавьте их позже из карточки поездки.</p>}</div>
    <form className="invite-phone" onSubmit={invite}><Field label="Телефон"><TextInput type="tel" value={phone} onChange={setPhone} placeholder="Например, 8 800 555-35-35" required /></Field><Button variant="secondary" type="submit">{firstInvite ? 'Пригласить' : 'Добавить'}</Button></form>
    <div className="virtual-action"><Button variant="text" onClick={() => setVirtual(!virtual)}>Добавить виртуального участника</Button></div>
    {virtual && <form className="invite-phone" onSubmit={addVirtual}><Field label="Имя участника"><TextInput value={name} onChange={setName} placeholder="Имя" required/></Field><Button type="submit">Добавить</Button></form>}
    <div className="invite-list">{trip.invitations.map(invitation => <div className="invite-row" key={invitation.id}><span className="invite-avatar">Е</span><div><span>{invitation.phone}</span><p className="small muted">{invitation.status}</p></div><button type="button" className="clear" aria-label="Удалить приглашение" onClick={() => remove(invitation.id)}><Icon name="clear" /></button></div>)}{!trip.invitations.length && <p className="empty">Приглашений пока нет</p>}</div>
    <p className="small invitation-count">{countLabel(trip.invitations.length,['приглашение','приглашения','приглашений'])}</p>
    {error && <p className="form-error">{error}</p>}
    <div className="modal-actions invite-actions"><Button variant="secondary" onClick={onClose}>{firstInvite ? 'Пропустить шаг' : 'Отмена'}</Button><Button onClick={onClose}>Готово</Button></div>
  </Modal>;
}

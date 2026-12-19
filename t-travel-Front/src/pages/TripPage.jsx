import { useEffect, useRef, useState } from 'react';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { api } from '../api/api.js';
import { categories } from '../api/demoData.js';
import { Avatar, Badge, Button, Icon, Modal, Tabs, countLabel, dateRange, money, total } from '../components/ui.jsx';
import PlacesDialog, { PlaceSources } from './PlacesDialog.jsx';
import FlightsDialog from './FlightsDialog.jsx';
import './TripPage.css';

const tabs = [{id:'expenses',label:'Расходы'},{id:'debts',label:'Долги'},{id:'details',label:'Детали'},{id:'history',label:'История'}];

function TripInfo({ trip, onInvite }) {
  const sum = total(trip);
  return <section className="trip-info"><div className="trip-name"><h1>{trip.name}</h1><Badge status={trip.status} /></div><div className="trip-meta"><span><Icon name="calendar" />{dateRange(trip)}</span><span className="desktop-only"><Icon name="users" />{countLabel(trip.members.length,['участник','участника','участников'])}</span></div><div className="trip-overview"><div className="participants"><div className="participants-line"><div className="avatar-list">{trip.members.map((name,index) => <Avatar key={index} name={name} photo />)}</div><span className="mobile-only participant-count">{countLabel(trip.members.length,['участник','участника','участников'])}</span><span className="small desktop-only">{trip.members.join(', ')}</span></div><Button variant="secondary" className="small-button participant-add" onClick={onInvite} aria-label="Добавить участников"><span className="desktop-only">Добавить участников</span><span className="mobile-only"><span className="icon participant-add-icon" aria-hidden="true"/></span></Button></div><div className="trip-stats"><div><p>Всего потрачено</p><strong>{money(sum)}</strong></div><div><p>В среднем на человека</p><strong>{money(sum / Math.max(1,trip.members.length))}</strong></div></div></div></section>;
}

function Expenses({ trip, onAdd }) {
  const [receipt, setReceipt] = useState(null);
  return <section><div className="trip-section-heading"><div><h2>Лента расходов</h2><p className="small">{countLabel(trip.expenses.length,['операция','операции','операций'])}</p></div><Button onClick={onAdd}>Добавить расход</Button></div><div className="expense-list">{trip.expenses.map((expense, index) => {
    const category = categories.find(item => item.id === expense.category) || categories[0];
    return <div className="expense-group" key={expense.id}><div className="mobile-only expense-date">{(index === 0 || dateParts(trip.expenses[index - 1].date).day !== dateParts(expense.date).day) && dateParts(expense.date).day}</div><article className="expense-row"><div className="expense-icon" style={{backgroundColor:category.color}}><Icon name={expense.category} /></div><div className="expense-card"><div className="expense-main"><h3 title={expense.title}>{expense.title}</h3><div className="expense-person"><Avatar name={expense.payer} size={24} photo /><span className="expense-payer" title={expense.payer}>{expense.payer}</span><span className="desktop-only">{expense.date}</span><span className="mobile-only expense-time">{dateParts(expense.date).time}</span></div></div><div className="expense-cost"><strong>{money(expense.amount)}</strong>{(expense.receipt || expense.demoReceipt) && <button className="receipt-button" type="button" onClick={() => setReceipt(expense)}><Icon name="receipt" />Чек</button>}</div></div></article></div>;
  })}{!trip.expenses.length && <p className="empty">Расходов пока нет. Добавьте первый расход.</p>}</div>{receipt && <Modal onClose={() => setReceipt(null)}><h1>Чек</h1><p>{receipt.title} · {money(receipt.amount)}</p>{receipt.receipt ? <img className="receipt-preview" src={receipt.receipt} alt="Фото чека" /> : <p className="empty">Демонстрационный чек. Фото пока не загружено.</p>}<div className="modal-actions"><Button variant="secondary" onClick={() => setReceipt(null)}>Закрыть</Button></div></Modal>}</section>;
}

function Debts({ trip, onUpdate }) {
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  const inFlight = useRef(false);
  const retry = api.getPendingSettlement(trip.id);
  const pending = trip.debts.filter(debt => !debt.paid);
  async function confirm(debt) {
    if (inFlight.current) return;
    inFlight.current = true;
    setBusy(true);
    setError('');
    try {
      const result = await api.confirmDebt(trip.id, debt);
      onUpdate(result.trip);
      setError(result.message);
    } catch(e) { setError(e.message); }
    finally { inFlight.current = false; setBusy(false); }
  }
  return <section><div className="trip-section-heading"><div><h2>Кто кому должен</h2><p className="small">{countLabel(pending.length,['активный возврат','активных возврата','активных возвратов'])}</p></div><div className="debt-total"><h2>{money(pending.reduce((sum,debt)=>sum+debt.amount,0))}</h2><p className="small">Осталось вернуть</p></div></div><div className="debts-list">{trip.debts.map(debt => <article className="debt-row" key={debt.id}><div className="debt-person"><Avatar name={debt.from} size={40} photo/><h3>{debt.from}</h3><Icon name="arrow"/><Avatar name={debt.to} size={40} photo/><h3>{debt.to}</h3></div><span className="debt-description">{debt.title}</span><strong>{money(debt.amount)}</strong><Button className="small-button" disabled={debt.paid || !debt.canConfirm || busy || !!retry} onClick={() => confirm(debt)}>{debt.paid ? 'Возврат подтвержден' : !debt.canConfirm ? 'Подтверждает должник' : 'Подтвердить возврат'}</Button></article>)}{!trip.debts.length && <p className="empty">Долгов пока нет.</p>}</div>{retry && <div><p className="small">Есть незавершённое погашение на {money(retry.body.amount)}. Повтор будет отправлен с тем же ключом.</p><Button disabled={busy} onClick={() => confirm(retry.body)}>Повторить погашение</Button></div>}{error && <p className="form-error">{error}</p>}</section>;
}

function Details({ trip, onUpdate, dialog, openDialog, closeDialog }) {
  const [selected, setSelected] = useState(null);
  const [details, setDetails] = useState(trip.details);
  const [message, setMessage] = useState('');
  const [notice, setNotice] = useState('');
  const [loading, setLoading] = useState(true);
  const [retry, setRetry] = useState(0);
  const mounted = useRef(false);
  const loadVersion = useRef(0);

  useEffect(() => {
    mounted.current = true;
    const version = ++loadVersion.current;
    setLoading(true);
    setMessage('');
    const current = () => mounted.current && version === loadVersion.current;
    api.getActivities(trip.id).then(items => { if (current()) setDetails(items); })
      .catch(e => { if (current()) setMessage(e.message); })
      .finally(() => { if (current()) setLoading(false); });
    return () => { mounted.current = false; };
  }, [trip.id, retry]);

  async function refreshPlan(successMessage) {
    const updated = await api.getTrip(trip.id);
    if (!mounted.current) return;
    loadVersion.current++;
    setDetails(updated.details);
    setLoading(false);
    setMessage('');
    setNotice(successMessage);
    closeDialog();
    onUpdate(updated);
  }

  function close() {
    closeDialog();
    setRetry(value => value + 1);
  }

  return <section>
    <div className="trip-section-heading">
      <div><h2>План поездки</h2><p className="small">{countLabel(details.length,['деталь','детали','деталей'])}</p></div>
      <Button disabled={loading} onClick={() => openDialog('import')}>Автоимпорт</Button>
    </div>
    {notice && <p className="plan-notice" role="status">{notice}</p>}
    {loading && <p className="small muted" role="status">Загрузка плана…</p>}
    {message && <div><p className="form-error" role="alert">{message}</p><Button variant="secondary" onClick={() => setRetry(value => value + 1)}>Обновить план</Button></div>}
    <div className="timeline">{details.map((item,index) => <div key={item.id}>
      {(index === 0 || details[index-1].date !== item.date) && <h4 className="timeline-date">{item.date}</h4>}
      <article className={`timeline-row${details[index-1]?.date === item.date ? ' connects-before' : ''}${details[index+1]?.date === item.date ? ' connects-after' : ''}`}>
        <span className={`timeline-time${item.time ? '' : ' unscheduled'}`} title={item.time ? undefined : 'Время не указано'} aria-label={item.time ? undefined : 'Время не указано'}>{item.time || '—'}</span>
        <div className="timeline-icon expense-icon" style={{backgroundColor:(categories.find(c=>c.id === (item.category || 'transport')) || categories[0]).color}}><Icon name={item.category || 'transport'}/></div>
        <div className="timeline-card">
          <div><h3>{item.title}</h3><p className="timeline-description">{item.description}</p><PlaceSources attributions={item.attributions} sourceUrl={item.sourceUrl} linkLabel={item.type === 'Flight' ? 'Предложение на Aviasales' : 'Ссылка на место'}/></div>
          {item.document && <button type="button" className="receipt-button" onClick={() => setSelected(item)}><Icon name="receipt" />{item.document}</button>}
        </div>
      </article>
    </div>)}{!details.length && !loading && !message && <p className="empty">Пока нет событий.</p>}</div>
    {selected && <Modal onClose={() => setSelected(null)}><h1>{selected.document}</h1><p>{selected.title}</p><p className="empty">Файл будет доступен после подключения бэкенда.</p><div className="modal-actions"><Button variant="secondary" onClick={() => setSelected(null)}>Закрыть</Button></div></Modal>}
    {dialog === 'flights' && <FlightsDialog tripId={trip.id} startDate={trip.start} onClose={close} onSaved={refreshPlan}/>}
    {(dialog === 'search' || dialog === 'import') && <PlacesDialog key={dialog} tripId={trip.id} mode={dialog} onClose={close} onSaved={refreshPlan}/>}
  </section>;
}

// UI Kit history symbols; map the public API's action names without changing logs.
function historyIcon(type) {
  switch (type) {
    case 'edit': case 'ExpenseUpdated': case 'TripUpdated': case 'ActivityUpdated':
      return 'history-edit';
    case 'confirm': case 'DebtSettled': case 'SettlementAdded': case 'InvitationAccepted':
      return 'history-confirm';
    case 'invite': case 'MemberInvited': case 'InvitationDeclined':
      return 'history-invite';
    default: return 'history-add';
  }
}

function dateParts(label = '') {
  const match = label.match(/^(.*?)(?:,?\s+в\s+|,?\s+)(\d{1,2}:\d{2})$/);
  return match ? {day: match[1], time: match[2]} : {day: label, time: ''};
}

function History({ trip }) {
  return <section><div className="trip-section-heading"><div><h2>История изменений</h2><p className="small">Действия участников поездки</p></div></div><div className="history-list">{trip.history.map((item, index) => {
    const day = dateParts(item.date).day;
    const before = index > 0 && dateParts(trip.history[index - 1].date).day === day;
    const after = index + 1 < trip.history.length && dateParts(trip.history[index + 1].date).day === day;
    return <article key={item.id} className={`history-row${before ? ' connects-before' : ''}${after ? ' connects-after' : ''}`}>
      {!before && <h4 className="mobile-only history-day">{day || 'Без даты'}</h4>}
      <div className="history-icon" aria-hidden="true"><Icon name={historyIcon(item.type)} /></div><div className="history-card"><h3>{item.title}</h3><span className="history-date desktop-only">{item.date}</span><span className="history-date mobile-only">{dateParts(item.date).time}</span><strong>{item.change}</strong></div>
    </article>;
  })}{!trip.history.length && <p className="empty">История изменений пока пуста.</p>}</div></section>;
}

export default function TripPage({ trip, onUpdate }) {
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const requested = params.get('tab');
  const tab = tabs.some(item => item.id === requested) ? requested : 'expenses';
  const route = `/trips/${trip.id}`;
  const requestedDialog = params.get('dialog');
  const dialog = tab === 'details' && ['flights', 'search', 'import'].includes(requestedDialog) ? requestedDialog : '';
  const openDialog = mode => setParams({ tab: 'details', dialog: mode });
  const closeDialog = () => setParams({ tab: 'details' }, { replace: true });
  return <div className="trip-scroll"><main className="container trip-page"><TripInfo trip={trip} onInvite={() => navigate(`${route}/invite`)} /><div className="trip-navigation">
      <Tabs className="trip-tabs" items={tabs} value={tab} onChange={value => setParams({tab:value})}/>
      <div className="places-actions"><Button variant="secondary" onClick={() => openDialog('flights')}>Найти билеты</Button><Button variant="secondary" onClick={() => openDialog('search')}>Найти места</Button></div>
    </div><div className="trip-content">{tab === 'expenses' && <Expenses trip={trip} onAdd={() => navigate(`${route}/expenses/new`)} />}{tab === 'debts' && <Debts trip={trip} onUpdate={onUpdate} />}{tab === 'details' && <><Details key={trip.id} trip={trip} onUpdate={onUpdate} dialog={dialog} openDialog={openDialog} closeDialog={closeDialog} /><Button className="assistant-button desktop-only" aria-label="ИИ-ассистент (заглушка)">ИИ-асистент</Button></>}{tab === 'history' && <History trip={trip} />}</div></main></div>;
}

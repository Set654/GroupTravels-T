import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Badge, Button, Cover, Icon, Modal, Tabs, countLabel, dateRange, money, total } from '../components/ui.jsx';
import './DashboardPage.css';

const filters = [
  { id: 'all', label: 'Все', heading: 'Все поездки' },
  { id: 'active', label: 'Активные', heading: 'Активные поездки' },
  { id: 'future', label: 'Предстоящие', heading: 'Предстоящие поездки' },
  { id: 'past', label: 'Прошедшие', heading: 'Прошедшие поездки' },
];

function TripCard({ trip, onClick }) {
  return <button type="button" className="trip-card" onClick={onClick}>
    <Cover id={trip.cover} photo={trip.photo} category={trip.category}>
      <div className="card-cover-top"><Icon name={trip.category} className="cover-icon" /><span className="desktop-only"><Badge status={trip.status} /></span></div>
    </Cover>
    <div className="trip-card-body"><h3>{trip.name}</h3><div className="card-meta"><Icon name="calendar" />{dateRange(trip)}</div><div className="card-meta"><Icon name="users" />{countLabel(trip.members.length, ['участник','участника','участников'])}</div><div className="card-expenses"><div><p>Расходы:</p><strong>{money(total(trip))}</strong></div><Icon name="arrow" /></div></div>
  </button>;
}

function Balance({ trips, user, overall }) {
  const [open, setOpen] = useState(false);
  const debts = trips.flatMap(trip => trip.debts.filter(debt => !debt.paid).map(debt => ({ ...debt, tripName: trip.name, tripId: trip.id })));
  const incoming = debts.filter(debt => debt.toUserId === user.userId);
  const outgoing = debts.filter(debt => debt.fromUserId === user.userId);
  const owedToMe = overall.owedToMe;
  const iOwe = overall.iOwe;
  const balance = owedToMe - iOwe;
  return <>
    <aside className="balance"><div><h2>Баланс</h2><p className="small">Общий баланс по всем поездкам</p></div><div className="balance-values"><div className="balance-dues"><div><p>Я должен всего:</p><strong className="negative">{money(iOwe)}</strong></div><div><p>Мне должны всего:</p><strong className="positive">{money(owedToMe)}</strong></div></div><div><p>Чистый баланс:</p><strong className={balance >= 0 ? 'positive' : 'negative'}>{money(balance)}</strong></div></div><Button variant="text" className="balance-more" onClick={() => setOpen(true)}>Подробнее</Button></aside>
    {open && <Modal onClose={() => setOpen(false)}><h1>Баланс</h1><p className="muted">Общий баланс по всем поездкам</p><div className="balance-detail-list">{[...incoming, ...outgoing].map(debt => <div key={`${debt.tripId}-${debt.id}`}><span>{debt.from} → {debt.to}<small>{debt.tripName}</small></span><strong>{money(debt.amount)}</strong></div>)}{!incoming.length && !outgoing.length && <p>Нет активных возвратов.</p>}</div><div className="modal-actions"><Button variant="secondary" onClick={() => setOpen(false)}>Закрыть</Button></div></Modal>}
  </>;
}

export default function DashboardPage({ trips, user, balance }) {
  const [filter, setFilter] = useState('all');
  const navigate = useNavigate();
  const visible = trips.filter(trip => filter === 'all' || trip.status === filter);
  const current = filters.find(item => item.id === filter);
  return <main className="container dashboard-page">
    <div className="dashboard-title"><h1>Поездки</h1><Button onClick={() => navigate('/trips/new')}>Создать новую поездку</Button></div>
    <Tabs items={filters} value={filter} onChange={setFilter} className="dashboard-tabs" />
    <div className="dashboard-grid"><section className="dashboard-trips"><div className="dashboard-section-heading"><h2>{current.heading}</h2><span>{countLabel(visible.length,['поездка','поездки','поездок'])}</span></div><div className="cards-grid">{visible.map(trip => <TripCard key={trip.id} trip={trip} onClick={() => navigate(`/trips/${trip.id}`)} />)}</div>{!visible.length && <p className="empty">В этой категории пока нет поездок.</p>}</section><Balance trips={trips} user={user} overall={balance} /></div>
  </main>;
}

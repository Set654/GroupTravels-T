import { useEffect, useRef, useState } from 'react';
import { Navigate, Route, Routes, useNavigate, useParams } from 'react-router-dom';
import { api } from './api/api.js';
import { Button, Footer, Header } from './components/ui.jsx';
import AuthPage from './pages/AuthPage.jsx';
import DashboardPage from './pages/DashboardPage.jsx';
import TripPage from './pages/TripPage.jsx';
import CreateTripPage from './pages/CreateTripPage.jsx';
import InvitePage from './pages/InvitePage.jsx';
import AddExpensePage from './pages/AddExpensePage.jsx';

function Layout({ user, onLogout, children }) {
  return <div className="app-layout"><Header user={user} onLogout={onLogout}/>{children}<Footer/></div>;
}

function TripRoute({ trips, user, onUpdate, mode }) {
  const { tripId } = useParams();
  const navigate = useNavigate();
  const trip = trips.find(item => item.id === tripId);
  if (!trip) return <main className="container not-found"><h1>Поездка не найдена</h1><Button onClick={() => navigate('/dashboard')}>Мои поездки</Button></main>;
  const close = () => navigate(`/trips/${tripId}`);
  return <><TripPage trip={trip} onUpdate={onUpdate}/>{mode === 'invite' && <InvitePage trip={trip} onClose={close} onUpdate={onUpdate}/>}{mode === 'expense' && <AddExpensePage trip={trip} user={user} onClose={close} onSaved={updated => {onUpdate(updated); close();}}/>}</>;
}

export default function App() {
  const [user, setUser] = useState(() => api.getSession());
  const [trips, setTrips] = useState([]);
  const [balance, setBalance] = useState(null);
  const [retry, setRetry] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const navigate = useNavigate();
  useEffect(() => {
    const unauthorized = () => { setUser(null); setTrips([]); setBalance(null); navigate('/login', { replace: true }); };
    window.addEventListener('ttravel:unauthorized', unauthorized);
    return () => window.removeEventListener('ttravel:unauthorized', unauthorized);
  }, [navigate]);
  useEffect(() => {
    if (!user) {setTrips([]); setBalance(null); setLoading(false); return;}
    let active = true;
    setError('');
    setLoading(true);
    Promise.all([api.getProfile(), api.getTrips(), api.getBalance()]).then(([profile, items, overall]) => { if (active) { setUser(profile); setTrips(items); setBalance(overall); } }).catch(e => { if (active) setError(e.message); }).finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [user?.userId, retry]);

  const balanceRequest = useRef(0);
  function updateTrip(trip) {
    setTrips(list => list.some(item => item.id === trip.id) ? list.map(item => item.id === trip.id ? trip : item) : [trip,...list]);
    const requestId = ++balanceRequest.current;
    const userId = user?.userId;
    api.getBalance().then(value => {
      if (requestId === balanceRequest.current && api.getSession()?.userId === userId) setBalance(value);
    }).catch(e => {
      if (requestId === balanceRequest.current && api.getSession()?.userId === userId) setError(e.message);
    });
  }
  function login(profile) {
    balanceRequest.current++;
    setTrips([]); setBalance(null); setError(''); setLoading(true);
    setUser(profile); setRetry(value => value + 1);
  }
  function logout() {balanceRequest.current++; api.logout(); setTrips([]); setBalance(null); setUser(null); navigate('/login',{replace:true});}
  function protect(content) {
    if (!user) return <Navigate to="/login" replace/>;
    return <Layout user={user} onLogout={logout}>{error ? <main className="container loading">{error}<Button onClick={() => setRetry(value => value + 1)}>Повторить</Button></main> : loading || !balance ? <main className="container loading">Загрузка…</main> : content}</Layout>;
  }
  return <Routes>
    <Route path="/" element={<Navigate to={user ? '/dashboard' : '/login'} replace/>}/>
    <Route path="/login" element={<AuthPage onLogin={login}/>}/>
    <Route path="/dashboard" element={protect(<DashboardPage trips={trips} user={user} balance={balance}/>)}/>
    <Route path="/trips/new" element={protect(<><DashboardPage trips={trips} user={user} balance={balance}/><CreateTripPage onClose={()=>navigate('/dashboard')} onCreated={trip=>{updateTrip(trip); navigate(`/trips/${trip.id}/invite?new=1`);}}/></>)}/>
    <Route path="/trips/:tripId" element={protect(<TripRoute trips={trips} user={user} onUpdate={updateTrip}/>)}/>
    <Route path="/trips/:tripId/invite" element={protect(<TripRoute trips={trips} user={user} onUpdate={updateTrip} mode="invite"/>)}/>
    <Route path="/trips/:tripId/expenses/new" element={protect(<TripRoute trips={trips} user={user} onUpdate={updateTrip} mode="expense"/>)}/>
    <Route path="*" element={<Navigate to="/" replace/>}/>
  </Routes>;
}

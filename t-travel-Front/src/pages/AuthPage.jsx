import { useState, useEffect, useRef } from 'react';
import { useNavigate } from 'react-router-dom';
import { api } from '../api/api.js';
import { Button, Field, Tabs, TextInput } from '../components/ui.jsx';
import './AuthPage.css';

const authTabs = [{ id: 'login', label: 'Вход' }, { id: 'register', label: 'Регистрация' }];

export default function AuthPage({ onLogin }) {
  const navigate = useNavigate();
  const [mode, setMode] = useState('register');
  const [stage, setStage] = useState('phone');
  const [name, setName] = useState('');
  const [newUser, setNewUser] = useState(null);
  const [phone, setPhone] = useState('');
  const [code, setCode] = useState(Array(6).fill(''));
  const busy = useRef(false);
  const [pending, setPending] = useState(false);
  const codeInputs = useRef([]);
  const [seconds, setSeconds] = useState(0);
  const [error, setError] = useState('');
  const [demoEnabled, setDemoEnabled] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    api.isDemoEnabled(controller.signal).then(setDemoEnabled).catch(() => {});
    return () => controller.abort();
  }, []);

  useEffect(() => {
    if (seconds <= 0) return;
    const timer = setTimeout(() => setSeconds(seconds - 1), 1000);
    return () => clearTimeout(timer);
  }, [seconds]);

  async function sendCode(event) {
    event?.preventDefault();
    if (busy.current || seconds > 0) return;
    busy.current = true;
    setPending(true);
    setError('');
    try {
      const requestedPhone = phone;
      await api.requestCode(requestedPhone);
      setPhone(requestedPhone);
      setStage('code');
      setCode(Array(6).fill(''));
      setSeconds(40);
    } catch (e) {
      setError(e.message);
      if (e.retryAfter) setSeconds(e.retryAfter);
    } finally { busy.current = false; setPending(false); }
  }

  async function confirmCode(value) {
    if (busy.current || value.length !== 6) return;
    busy.current = true;
    setPending(true);
    setError('');
    try {
      const { user, isNewUser } = await api.verifyCode(phone, value);
      if (isNewUser) { setNewUser(user); setStage('name'); }
      else { onLogin(user); navigate('/dashboard', { replace: true }); }
    } catch (e) {
      setError(e.message);
      setCode(Array(6).fill(''));
      if (e.retryAfter) setSeconds(e.retryAfter);
    } finally { busy.current = false; setPending(false); }
  }

  async function finishName(event, skip = false) {
    event?.preventDefault();
    if (busy.current || !newUser || (!skip && !name.trim())) return;
    busy.current = true;
    setPending(true);
    setError('');
    try {
      const profile = skip ? newUser : await api.updateProfile({ name: name.trim() });
      onLogin(profile);
      setStage('welcome');
    } catch (e) { setError(e.message); }
    finally { busy.current = false; setPending(false); }
  }

  async function signInDemo() {
    if (busy.current) return;
    busy.current = true;
    setPending(true);
    setError('');
    try {
      onLogin(await api.signInDemo());
      navigate('/dashboard', { replace: true });
    } catch (e) {
      setError(e.message);
    } finally { busy.current = false; setPending(false); }
  }

  function changeDigit(index, value) {
    const next = [...code];
    next[index] = value.replace(/\D/g, '').slice(-1);
    setCode(next);
    if (next[index] && index < 5) codeInputs.current[index + 1]?.focus();
    if (next.every(Boolean)) confirmCode(next.join(''));
  }

  function pasteCode(event) {
    const value = event.clipboardData.getData('text').replace(/\D/g, '').slice(0, 6);
    if (!value) return;
    event.preventDefault();
    setCode(Array.from({ length: 6 }, (_, i) => value[i] || ''));
    if (value.length === 6) confirmCode(value);
    else codeInputs.current[value.length]?.focus();
  }

  return <main className="auth-page">
    <div className="modal-backdrop auth-backdrop">
      <div className="auth-panel" role="dialog" aria-modal="true" aria-labelledby="auth-title">
        <section className={`modal auth-modal auth-${stage}`}>
      {stage === 'phone' && <form onSubmit={sendCode}>
        <div className="auth-heading"><h1 id="auth-title">Здравствуйте!</h1><p>{mode === 'register' ? 'Присоединяйтесь к нам и планируйте поездки с друзьями.' : 'Войдите и планируйте поездки с друзьями.'}</p></div>
        <Tabs items={authTabs} value={mode} onChange={value => { setMode(value); setError(''); }} />
        <div className="auth-phone-row"><Field label="Телефон"><TextInput type="tel" disabled={pending} value={phone} onChange={setPhone} placeholder="Например, 8 800 555-35-35" required /></Field><Button type="submit" disabled={pending || seconds > 0}>{seconds > 0 ? `Через ${seconds} с.` : 'Получить код'}</Button></div>
      </form>}
      {stage === 'code' && <form onSubmit={event => {event.preventDefault(); if(code.every(Boolean)) confirmCode(code.join(''));}}>
        <div className="auth-heading"><h1 id="auth-title">Введите код</h1><p>Отправили код подтверждения на номер {phone}</p></div>
        <div className="auth-code-field"><strong>Код</strong><div className="otp-inputs" onPaste={pasteCode}>{code.map((digit,index) => <input key={index} ref={element => {codeInputs.current[index] = element;}} className="native-input" aria-label={`Цифра ${index+1}`} disabled={pending} inputMode="numeric" autoComplete={index === 0 ? "one-time-code" : "off"} value={digit} onChange={event => changeDigit(index,event.target.value)} onKeyDown={event => {if(event.key === 'Backspace' && !digit && index > 0) codeInputs.current[index-1]?.focus();}} autoFocus={index === 0}/>)}</div><div className="resend">{seconds ? `Отправим снова через ${seconds} с.` : <Button variant="text" disabled={pending} onClick={sendCode}>Отправить код снова</Button>}</div></div>
        <div className="auth-change">Неправильный номер? <Button variant="secondary" disabled={pending} onClick={() => {setStage('phone'); setError('');}}>Изменить</Button></div>
      </form>}
      {stage === 'name' && <form onSubmit={finishName}><div className="auth-heading"><h1 id="auth-title">Как к вам обращаться?</h1><p>Это имя увидят друзья в совместных поездках.</p></div><Field label="Имя"><TextInput value={name} onChange={setName} placeholder="Ваше имя" maxLength={100} disabled={pending} required/></Field><div className="auth-actions"><Button variant="secondary" disabled={pending} onClick={event => finishName(event, true)}>Заполнить позже</Button><Button type="submit" disabled={pending || !name.trim()}>Продолжить</Button></div></form>}
      {stage === 'welcome' && <div><div className="auth-heading"><h1 id="auth-title">Всё готово к путешествиям!</h1><p>Создайте первую поездку, пригласите друзей и начните записывать общие расходы.</p></div><div className="auth-actions"><Button onClick={() => navigate('/dashboard', { replace: true })}>Мои поездки</Button></div></div>}
      {error && <p className="form-error" role="alert">{error}</p>}
        </section>
        {demoEnabled && stage === 'phone' && <div className="auth-demo">
          <Button variant="secondary" disabled={pending} onClick={signInDemo}>Войти как тестовый пользователь</Button>
        </div>}
      </div>
    </div>
  </main>;
}

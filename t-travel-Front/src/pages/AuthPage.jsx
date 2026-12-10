import { useState, useEffect, useRef } from 'react';
import { useNavigate } from 'react-router-dom';
import { api } from '../api/api.js';
import { Button, Field, Modal, Tabs, TextInput } from '../components/ui.jsx';
import './AuthPage.css';

const authTabs = [{ id: 'login', label: 'Вход' }, { id: 'register', label: 'Регистрация' }];

export default function AuthPage({ onLogin }) {
  const navigate = useNavigate();
  const [mode, setMode] = useState('register');
  const [stage, setStage] = useState('phone');
  const [phone, setPhone] = useState('');
  const [code, setCode] = useState(['', '', '', '']);
  const codeInputs = useRef([]);
  const [name, setName] = useState('');
  const [seconds, setSeconds] = useState(0);
  const [error, setError] = useState('');

  useEffect(() => {
    if (seconds <= 0) return;
    const timer = setTimeout(() => setSeconds(seconds - 1), 1000);
    return () => clearTimeout(timer);
  }, [seconds]);

  async function sendCode(event) {
    event?.preventDefault();
    setError('');
    try {
      await api.requestCode(phone);
      setStage('code');
      setCode(['', '', '', '']);
      setSeconds(40);
    } catch (e) { setError(e.message); }
  }

  async function confirmCode(value) {
    setError('');
    try {
      const user = await api.verifyCode(phone, value);
      onLogin(user);
      if (mode === 'register') setStage('name');
      else navigate('/dashboard', { replace: true });
    } catch (e) { setError(e.message); }
  }

  function changeDigit(index, value) {
    const next = [...code];
    next[index] = value.replace(/\D/g, '').slice(-1);
    setCode(next);
    if (next[index] && index < 3) codeInputs.current[index + 1]?.focus();
    if (next.every(Boolean)) confirmCode(next.join(''));
  }

  function pasteCode(event) {
    const value = event.clipboardData.getData('text').replace(/\D/g, '').slice(0, 4);
    if (!value) return;
    event.preventDefault();
    setCode(Array.from({ length: 4 }, (_, i) => value[i] || ''));
    if (value.length === 4) confirmCode(value);
    else codeInputs.current[value.length]?.focus();
  }

  async function completeProfile(event, skip = false) {
    event.preventDefault();
    const user = await api.updateProfile(skip ? '' : name);
    onLogin(user);
    setStage('welcome');
  }

  return <main className="auth-page">
    <Modal className={`auth-modal auth-${stage}`}>
      {stage === 'phone' && <form onSubmit={sendCode}>
        <div className="auth-heading"><h1>Здравствуйте!</h1><p>{mode === 'register' ? 'Присоединяйтесь к нам и планируйте поездки с друзьями.' : 'Войдите и планируйте поездки с друзьями.'}</p></div>
        <Tabs items={authTabs} value={mode} onChange={value => { setMode(value); setError(''); }} />
        <div className="auth-phone-row"><Field label="Телефон"><TextInput type="tel" value={phone} onChange={setPhone} placeholder="Например, 8 800 555-35-35" required /></Field><Button type="submit">Получить код</Button></div>
      </form>}
      {stage === 'code' && <form onSubmit={event => {event.preventDefault(); if(code.every(Boolean)) confirmCode(code.join(''));}}>
        <div className="auth-heading"><h1>Введите код</h1><p>Отправили код подтверждения на номер {phone}</p></div>
        <div className="auth-code-field"><strong>Код</strong><div className="otp-inputs" onPaste={pasteCode}>{code.map((digit,index) => <input key={index} ref={element => {codeInputs.current[index] = element;}} className="native-input" aria-label={`Цифра ${index+1}`} inputMode="numeric" autoComplete={index === 0 ? "one-time-code" : "off"} value={digit} onChange={event => changeDigit(index,event.target.value)} onKeyDown={event => {if(event.key === 'Backspace' && !digit && index > 0) codeInputs.current[index-1]?.focus();}} autoFocus={index === 0}/>)}</div><div className="resend">{seconds ? `Отправим снова через ${seconds} с.` : <Button variant="text" onClick={sendCode}>Отправить код снова</Button>}</div></div>
        <div className="auth-change">Неправильный номер? <Button variant="text" onClick={() => {setStage('phone'); setError('');}}>Изменить</Button></div>
      </form>}
      {stage === 'name' && <form onSubmit={completeProfile}>
        <div className="auth-heading"><h1>Как к вам обращаться?</h1><p>Это имя увидят друзья в совместных поездках.</p></div>
        <Field label="Ваше имя"><TextInput value={name} onChange={setName} placeholder="Например, Алексей" required /></Field>
        <div className="auth-actions"><Button variant="secondary" onClick={event => completeProfile(event, true)}>Заполнить позже</Button><Button type="submit">Продолжить</Button></div>
      </form>}
      {stage === 'welcome' && <div><div className="auth-heading"><h1>Всё готово к путешествиям!</h1><p>Создайте первую поездку, пригласите друзей и начните записывать общие расходы.</p></div><div className="auth-actions"><Button onClick={() => navigate('/dashboard', { replace: true })}>Мои поездки</Button></div></div>}
      {error && <p className="form-error" role="alert">{error}</p>}
    </Modal>
  </main>;
}

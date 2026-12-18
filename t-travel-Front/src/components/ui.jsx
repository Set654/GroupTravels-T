import { useState } from 'react';
import { Link } from 'react-router-dom';

export function Button({ children, variant = 'primary', className = '', ...props }) {
  return <button type="button" className={`button ${variant} ${className}`} {...props}>{children}</button>;
}

export function Tabs({ items, value, onChange, className = '' }) {
  return <div className={`tabs ${className}`} role="tablist">{items.map(item => <button key={item.id} type="button" role="tab" aria-selected={value === item.id} className={value === item.id ? 'selected' : ''} onClick={() => onChange(item.id)}>{item.label}</button>)}</div>;
}

export function Field({ label, children }) {
  return <label className="field"><strong>{label}</strong>{children}</label>;
}

export function TextInput({ value, onChange, placeholder, type = 'text', ...props }) {
  return <div className="text-input"><input type={type} value={value} onChange={event => onChange(event.target.value)} placeholder={placeholder} {...props} />{type === 'text' || type === 'tel' ? <button type="button" aria-label="Очистить поле" className="clear" onClick={() => onChange('')}><Icon name="clear" /></button> : null}</div>;
}

export function SelectInput({ icon, children, ...props }) {
  return <div className={`select-input${icon ? ' has-icon' : ''}`}>
    {icon && <Icon name={icon} className="select-icon"/>}
    <select className="native-input" {...props}>{children}</select>
    <Icon name="arrow" className="select-arrow"/>
  </div>;
}

export function Modal({ children, className = '', onClose }) {
  return <div className="modal-backdrop" onClick={event => { if (event.target === event.currentTarget && onClose) onClose(); }}><section className={`modal ${className}`} role="dialog" aria-modal="true">{children}</section></div>;
}

export function Avatar({ name = '', size = 32 }) {
  return <span className="avatar" style={{width:size,height:size,backgroundColor:'#fff3b0'}}>{name.charAt(0).toUpperCase() || 'А'}</span>;
}

export function Icon({ name, className = '' }) {
  return <img className={`icon ${className}`} src={`/assets/${name}.svg`} alt="" aria-hidden="true" />;
}

export function Cover({ id, photo, category, children, className = '' }) {
  const [failed, setFailed] = useState('');
  const path = photo || `/assets/cover-${id}.png`;
  return <div className={`cover cover-${category} ${className}`}>{failed !== path && <img className="cover-photo" src={path} alt="" onError={() => setFailed(path)} />}{children}</div>;
}

export function Header({ user, onLogout, onProfile, onInvitations, onTheme, busy, error }) {
  const [open, setOpen] = useState(false);
  return <header className="header"><div className="container header-inner"><Link className="brand" to="/dashboard">Т-путешествия</Link><div className="header-right"><button className="theme-switch" type="button" aria-label="Тёмная тема" aria-pressed={Boolean(user.isDarkTheme)} disabled={busy} onClick={onTheme}><span><Icon name={user.isDarkTheme ? "moon" : "sun"} /></span></button><div className="profile"><button className="profile-button" type="button" aria-expanded={open} onClick={() => setOpen(!open)}>{user.name}<Avatar name={user.name} size={48} photo /></button>{open && <div className="profile-menu"><Button variant="text" disabled={busy} onClick={() => {setOpen(false); onProfile();}}>Редактировать профиль</Button><Button variant="text" disabled={busy} onClick={() => {setOpen(false); onInvitations();}}>Входящие приглашения</Button><Button variant="secondary" onClick={onLogout}>Выйти</Button></div>}{error && <p className="header-error form-error" role="alert">{error}</p>}</div></div></div></header>;
}

export function Footer() {
  return <footer className="footer"><div className="container footer-inner"><Link className="brand" to="/dashboard">Т-путешествия</Link><div><strong>© 2026 Т-Путешествия</strong><p>Студенческий учебный проект</p></div></div></footer>;
}

export const money = value => `${Number(value || 0).toLocaleString('ru-RU', { maximumFractionDigits: 2 })} ₽`;
export const total = trip => trip.expenses.reduce((sum, expense) => sum + expense.amount, 0);
export const dateRange = trip => {
  const start = new Date(`${trip.start}T12:00:00`);
  const end = new Date(`${trip.end}T12:00:00`);
  if (start.getMonth() === end.getMonth() && start.getFullYear() === end.getFullYear()) return `${start.getDate()}–${end.toLocaleDateString('ru-RU', {day:'numeric',month:'long',year:'numeric'}).replace(' г.', '')}`;
  return `${start.toLocaleDateString('ru-RU')} – ${end.toLocaleDateString('ru-RU')}`;
};
export const statuses = { active: 'Активная', future: 'Предстоящая', past: 'Прошедшая' };
export const countLabel = (n, words) => `${n} ${n % 100 >= 11 && n % 100 <= 14 ? words[2] : n % 10 === 1 ? words[0] : n % 10 >= 2 && n % 10 <= 4 ? words[1] : words[2]}`;

export function Badge({ status }) { return <span className={`status-badge ${status}`}>{statuses[status]}</span>; }

import { Children, isValidElement, useEffect, useId, useRef, useState } from 'react';
import { Link, useLocation } from 'react-router-dom';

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

// The same Figma dropdown is used by all category and payer fields.
export function SelectInput({ icon, children, value, onChange, disabled, title, 'aria-label': label }) {
  const options = Children.toArray(children).filter(isValidElement);
  const selected = options.findIndex(option => String(option.props.value) === String(value));
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(-1);
  const root = useRef(null);
  const trigger = useRef(null);
  const listId = useId();
  useEffect(() => {
    if (!open) return;
    function outside(event) { if (!root.current?.contains(event.target)) setOpen(false); }
    document.addEventListener('pointerdown', outside);
    return () => document.removeEventListener('pointerdown', outside);
  }, [open]);
  useEffect(() => {
    if (open && active >= 0) document.getElementById(`${listId}-${active}`)?.scrollIntoView({block: 'nearest'});
  }, [open, active, listId]);
  function choose(index) {
    const option = options[index];
    if (!option || option.props.disabled || trigger.current?.matches(':disabled')) return;
    onChange({ target: { value: String(option.props.value) } });
    setOpen(false);
    trigger.current?.focus();
  }
  function toggle() {
    setActive(-1);
    setOpen(current => !current);
  }
  function handleKey(event) {
    if (event.key === 'Escape' && open) { event.preventDefault(); setOpen(false); return; }
    if (['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) {
      event.preventDefault();
      if (!options.length) return;
      if (!open) { setOpen(true); setActive(Math.max(0, selected)); return; }
      setActive(current => event.key === 'Home' ? 0 : event.key === 'End' ? options.length - 1 : ( (current < 0 ? Math.max(0, selected) : current) + (event.key === 'ArrowDown' ? 1 : -1) + options.length) % options.length);
    } else if (open && ['Enter', ' '].includes(event.key)) {
      event.preventDefault(); choose(active < 0 ? Math.max(0, selected) : active);
    }
  }
  return <div ref={root} className={`select-input${icon ? ' has-icon' : ''}${open ? ' is-open' : ''}`} onBlur={event => { if (!event.currentTarget.contains(event.relatedTarget)) setOpen(false); }}>
    <button ref={trigger} type="button" className="native-input select-trigger" role="combobox" aria-label={label} aria-haspopup="listbox" aria-expanded={open && !disabled} aria-controls={open ? listId : undefined} aria-activedescendant={open && active >= 0 ? `${listId}-${active}` : undefined} disabled={disabled} title={title} onClick={toggle} onKeyDown={handleKey}>
      {icon && <Icon name={icon}/>}<span>{options[selected]?.props.children ?? options[0]?.props.children}</span><Icon name="arrow" className="select-chevron"/>
    </button>
    {open && !disabled && <div id={listId} role="listbox" aria-label={label} className="select-options">
      {options.map((option, index) => <div key={option.key ?? index} id={`${listId}-${index}`} role="option" aria-selected={selected === index} aria-disabled={option.props.disabled || undefined} className={`select-option${active === index ? ' active' : ''}`} onPointerDown={event => event.preventDefault()} onClick={event => {event.preventDefault(); choose(index);}}>
        {icon && <Icon name={String(option.props.value)}/>}<span>{option.props.children}</span>
      </div>)}
    </div>}
  </div>;
}

export function Modal({ children, className = '', onClose, step }) {
  return <div className="modal-backdrop" onClick={event => { if (event.target === event.currentTarget && onClose) onClose(); }}><section className={`modal ${className}`} role="dialog" aria-modal="true">{(step || ['create-trip-modal', 'invite-modal', 'expense-modal', 'places-modal'].includes(className)) && <div className="mobile-only mobile-form-header"><span className="brand">Т-путешествия</span><div>{step && <span>Шаг {step} из 2</span>}{onClose && <button type="button" className="mobile-icon-button" aria-label="Закрыть" onClick={onClose}><Icon name="clear"/></button>}</div></div>}{step && <div className="mobile-only mobile-steps" aria-label={`Шаг ${step} из 2`}><span/><span className={step === 2 ? 'complete' : ''}/></div>}{children}</section></div>;
}

export function Avatar({ name = '', size = 32 }) {
  return <span className="avatar" style={{width:size,height:size}}>{name.charAt(0).toUpperCase() || 'А'}</span>;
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
  const { pathname } = useLocation();
  return <header className="header"><div className="container header-inner"><div className="header-brand">{pathname !== '/dashboard' && <Link className="mobile-only mobile-icon-button back-link" to="/dashboard" aria-label="К поездкам"><Icon name="arrow"/></Link>}<Link className="brand" to="/dashboard">Т-путешествия</Link></div><div className="header-right"><button className="theme-switch" type="button" aria-label="Тёмная тема" aria-pressed={Boolean(user.isDarkTheme)} disabled={busy} onClick={onTheme}><span><Icon name={user.isDarkTheme ? "moon" : "sun"} /></span></button><div className="profile"><button className="profile-button" type="button" aria-expanded={open} onClick={() => setOpen(!open)}><span className="desktop-only">{user.name}</span><Avatar name={user.name} size={48} photo /></button>{open && <div className="profile-menu"><Button variant="text" disabled={busy} onClick={() => {setOpen(false); onProfile();}}>Редактировать профиль</Button><Button variant="text" disabled={busy} onClick={() => {setOpen(false); onInvitations();}}>Входящие приглашения</Button><Button variant="secondary" onClick={onLogout}>Выйти</Button></div>}{error && <p className="header-error form-error" role="alert">{error}</p>}</div></div></div></header>;
}

export function Footer() {
  return <footer className="footer"><div className="container footer-inner"><Link className="brand desktop-only" to="/dashboard">Т-путешествия</Link><div><strong>© 2026 Т-Путешествия</strong><p>Студенческий учебный проект</p></div></div></footer>;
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

import { useEffect, useRef, useState } from 'react';
import useIsMobile from '../hooks/useIsMobile.js';
import { Icon } from './ui.jsx';
import './DateRange.css';
import { dateKey, monthDays } from './calendar.js';

const months = ['Январь', 'Февраль', 'Март', 'Апрель', 'Май', 'Июнь', 'Июль', 'Август', 'Сентябрь', 'Октябрь', 'Ноябрь', 'Декабрь'];
const weekdays = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс'];


function formatDate(value) {
  return value ? value.split('-').reverse().join('.') : `00.00.${new Date().getFullYear()}`;
}

function Calendar({ month, onMonth, start, end, selecting, onSelect, minDate }) {
  const year = month.getFullYear();
  const number = month.getMonth();
  const today = dateKey(new Date());
  function shift(step) { onMonth(new Date(year, number + step, 1)); }
  return <div className="calendar-panel">
    <div className="calendar-month">
      <button type="button" className="calendar-arrow previous" aria-label="Предыдущий месяц" onClick={() => shift(-1)}><Icon name="arrow"/></button>
      <span title={String(year)}>{months[number]}</span>
      <button type="button" className="calendar-arrow" aria-label="Следующий месяц" onClick={() => shift(1)}><Icon name="arrow"/></button>
    </div>
    <div className="calendar-grid">
      {weekdays.map((day, i) => <span key={day} className={`calendar-weekday ${i >= 5 ? 'weekend' : ''}`}>{day}</span>)}
      {monthDays(year, number).map(day => {
        const disabled = day.outside || (minDate && day.key < minDate) || (selecting === 'end' && start && day.key < start);
        const selected = day.key === start || day.key === end;
        const between = start && end && day.key > start && day.key < end;
        const classes = ['calendar-day', day.weekend && 'weekend', selected && 'selected', between && 'between', day.key === today && 'today'].filter(Boolean).join(' ');
        return <button key={day.key} type="button" className={classes} disabled={disabled} aria-label={formatDate(day.key)} aria-pressed={selected && !disabled} onClick={() => onSelect(day.key)}>{day.day}</button>;
      })}
    </div>
  </div>;
}

export default function DateRange({ start, end, onChange }) {
  const isMobile = useIsMobile();
  const [open, setOpen] = useState('');
  const [month, setMonth] = useState(() => new Date());
  const root = useRef(null);
  useEffect(() => {
    function close(event) { if (!root.current?.contains(event.target)) setOpen(''); }
    function escape(event) { if (event.key === 'Escape') setOpen(''); }
    document.addEventListener('pointerdown', close);
    document.addEventListener('keydown', escape);
    return () => { document.removeEventListener('pointerdown', close); document.removeEventListener('keydown', escape); };
  }, []);
  function toggle(field) {
    if (open === field) { setOpen(''); return; }
    const value = field === 'start' ? start : end || start;
    setMonth(value ? new Date(`${value}T12:00:00`) : new Date());
    setOpen(field);
  }
  function select(value) {
    if (open === 'start') {
      onChange(value, end && end >= value ? end : '');
      setOpen('end');
    } else {
      onChange(start || value, value);
      setOpen('');
    }
  }
  if (isMobile) return <div className="dates-field mobile-date-range" ref={root}>
    <strong>Даты поездки</strong>
    <div className="calendar-field">
      <button type="button" className={`calendar-trigger ${start && end ? 'has-value' : ''}`} aria-expanded={Boolean(open)} onClick={() => open ? setOpen('') : toggle('start')}>
        {formatDate(start)} – {formatDate(end)}<Icon name="arrow" className={open ? 'up' : 'down'}/>
      </button>
      {open && <Calendar month={month} onMonth={setMonth} start={start} end={end} selecting={open} onSelect={select}/>}
    </div>
  </div>;
  return <div className="dates-field" ref={root}>
    <strong>Даты</strong>
    <div className="form-columns">
      {[{id:'start', label:'Начало', value:start}, {id:'end', label:'Окончание', value:end}].map(field => <div className="calendar-field" key={field.id}>
        <span className="small">{field.label}</span>
        <button type="button" className={`calendar-trigger ${field.value ? 'has-value' : ''}`} onClick={() => toggle(field.id)} aria-expanded={open === field.id} aria-label={`${field.label}: ${formatDate(field.value)}`}>
          {formatDate(field.value)}<Icon name="arrow" className={open === field.id ? 'up' : 'down'}/>
        </button>
        {open === field.id && <Calendar month={month} onMonth={setMonth} start={start} end={end} selecting={open} onSelect={select}/>}
      </div>)}
    </div>
  </div>;
}

// Single-date version of the same Figma calendar for flight search.
export function SingleDate({ value, onChange, minDate, disabled }) {
  const isMobile = useIsMobile();
  const [open, setOpen] = useState(false);
  const [month, setMonth] = useState(() => new Date());
  const root = useRef(null);
  useEffect(() => {
    if (!open) return;
    function close(event) { if (!root.current?.contains(event.target)) setOpen(false); }
    function escape(event) { if (event.key === 'Escape') setOpen(false); }
    document.addEventListener('pointerdown', close);
    document.addEventListener('keydown', escape);
    return () => { document.removeEventListener('pointerdown', close); document.removeEventListener('keydown', escape); };
  }, [open]);
  if (!isMobile) return <label className="field"><strong>Дата вылета</strong><input className="native-input" type="date" min={minDate} required value={value} disabled={disabled} onChange={event => onChange(event.target.value)}/></label>;
  return <div className="field single-date mobile-date-range" ref={root}>
    <strong>Дата вылета</strong>
    <div className="calendar-field">
      <button type="button" className={`calendar-trigger${value ? ' has-value' : ''}`} aria-label={`Дата вылета: ${formatDate(value)}`} aria-expanded={open && !disabled} disabled={disabled} onClick={() => { if (!open) setMonth(value ? new Date(`${value}T12:00:00`) : new Date()); setOpen(current => !current); }}>
        {formatDate(value)}<Icon name="arrow" className={open ? 'up' : 'down'}/>
      </button>
      {open && !disabled && <Calendar month={month} onMonth={setMonth} start={value} minDate={minDate} onSelect={day => {onChange(day); setOpen(false);}}/>}
    </div>
  </div>;
}

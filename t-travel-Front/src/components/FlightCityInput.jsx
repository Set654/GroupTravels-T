import { useEffect, useId, useRef, useState } from 'react';
import { flightCityCountry, flightCityLabel, getFlightCity, searchFlightCities } from '../api/flightCities.js';

export default function FlightCityInput({ label, placeholder, value, onChange, disabled }) {
  const id = useId();
  const listId = `${id}-options`;
  const [text, setText] = useState('');
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(-1);
  const activeOption = useRef(null);
  const selected = getFlightCity(value);
  const options = !selected && text.trim() ? searchFlightCities(text) : [];
  const expanded = !disabled && open && !selected && !!text.trim();
  const activeId = expanded && options[active] ? `${listId}-${active}` : undefined;

  useEffect(() => {
    if (activeId) activeOption.current?.scrollIntoView({ block: 'nearest' });
  }, [activeId]);

  function choose(city) {
    setText(city.name);
    setOpen(false);
    setActive(-1);
    onChange(city.code);
  }

  function edit(event) {
    setText(event.target.value);
    setOpen(true);
    setActive(-1);
    onChange('');
  }

  function onKeyDown(event) {
    if (event.key === 'Escape' && expanded) {
      event.preventDefault();
      setOpen(false);
      return;
    }
    if (!selected && text.trim() && ['ArrowDown', 'ArrowUp'].includes(event.key)) {
      event.preventDefault();
      setOpen(true);
      if (options.length) {
        const step = event.key === 'ArrowDown' ? 1 : -1;
        setActive(current => current < 0 ? (step === 1 ? 0 : options.length - 1) : (current + step + options.length) % options.length);
      }
    }
    if (event.key === 'Enter' && expanded) {
      event.preventDefault();
      if (options[active]) choose(options[active]);
    }
  }

  return <div className="field flight-city-field">
    <label htmlFor={id}><strong>{label}</strong></label>
    <input id={id} role="combobox" aria-autocomplete="list" aria-expanded={expanded}
      aria-controls={expanded ? listId : undefined} aria-activedescendant={activeId} aria-required="true"
      className="native-input" autoComplete="off" placeholder={placeholder} disabled={disabled}
      value={selected ? flightCityLabel(selected) : text}
      onFocus={event => { setOpen(true); if (selected) event.target.select(); }}
      onBlur={() => { setOpen(false); setActive(-1); }}
      onChange={edit} onKeyDown={onKeyDown}/>
    {expanded && <div className="flight-city-dropdown">
      <ul id={listId} role="listbox" aria-label={`Города: ${label}`} className="flight-city-options">
        {options.map((city, index) => <li key={city.code} id={`${listId}-${index}`} role="option"
          aria-selected={index === active} ref={index === active ? activeOption : null}
          onMouseDown={event => event.preventDefault()} onClick={() => choose(city)}>
          <span>{flightCityLabel(city)}</span>
          {flightCityCountry(city) && <span className="small muted">{flightCityCountry(city)}</span>}
        </li>)}
      </ul>
      {!options.length && <p className="small muted" role="status">Город не найден.</p>}
    </div>}
    {!expanded && !selected && text.trim() && <p className="small muted">Выберите город из подсказок.</p>}
    {selected && flightCityCountry(selected) && <p className="small muted">{flightCityCountry(selected)}</p>}
  </div>;
}

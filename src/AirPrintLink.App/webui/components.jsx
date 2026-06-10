/* components.jsx — icons + small shared UI for AirBridge */

const Icon = ({ name, className }) => {
  const p = { fill: "none", stroke: "currentColor", strokeWidth: 1.7, strokeLinecap: "round", strokeLinejoin: "round" };
  const paths = {
    printer: <g {...p}><path d="M6 9V3h12v6" /><rect x="3" y="9" width="18" height="8" rx="2" /><path d="M6 14h12v7H6z" /><circle cx="17.5" cy="12" r=".6" fill="currentColor" stroke="none" /></g>,
    jobs: <g {...p}><path d="M4 5h16M4 12h16M4 19h10" /></g>,
    list: <g {...p}><path d="M8 6h12M8 12h12M8 18h12" /><circle cx="4" cy="6" r="1" fill="currentColor" stroke="none" /><circle cx="4" cy="12" r="1" fill="currentColor" stroke="none" /><circle cx="4" cy="18" r="1" fill="currentColor" stroke="none" /></g>,
    pulse: <g {...p}><path d="M3 12h4l2.5-7 5 14L17 12h4" /></g>,
    gear: <g {...p}><circle cx="12" cy="12" r="3.2" /><path d="M19.4 13.5a1.6 1.6 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.6 1.6 0 0 0-2.7 1.1v.2a2 2 0 0 1-4 0v-.1A1.6 1.6 0 0 0 6.6 18a1.6 1.6 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.6 1.6 0 0 0-1.1-2.7H.6a2 2 0 0 1 0-4h.1A1.6 1.6 0 0 0 2.4 6.6a1.6 1.6 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.6 1.6 0 0 0 1.8.3H6.8A1.6 1.6 0 0 0 8 .6V.5a2 2 0 0 1 4 0v.1a1.6 1.6 0 0 0 2.7 1.1 1.6 1.6 0 0 0 .3-1.8" transform="translate(4 4) scale(0.62)" /></g>,
    wifi: <g {...p}><path d="M5 12.5a10 10 0 0 1 14 0M8 15.5a6 6 0 0 1 8 0" /><circle cx="12" cy="19" r="1.1" fill="currentColor" stroke="none" /></g>,
    shield: <g {...p}><path d="M12 3l7 3v5c0 4.5-3 8-7 10-4-2-7-5.5-7-10V6z" /><path d="M9 12l2 2 4-4" /></g>,
    port: <g {...p}><rect x="4" y="9" width="16" height="11" rx="2" /><path d="M8 9V6a4 4 0 0 1 8 0v3" /></g>,
    refresh: <g {...p}><path d="M4 12a8 8 0 0 1 13.7-5.6L20 8" /><path d="M20 4v4h-4" /><path d="M20 12a8 8 0 0 1-13.7 5.6L4 16" /><path d="M4 20v-4h4" /></g>,
    plus: <g {...p}><path d="M12 5v14M5 12h14" /></g>,
    caret: <g {...p}><path d="M9 6l6 6-6 6" /></g>,
    check: <g {...p}><path d="M5 12l5 5 9-11" /></g>,
    pdf: <g {...p}><path d="M14 3v5h5" /><path d="M7 3h7l5 5v11a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2z" /></g>,
    photo: <g {...p}><rect x="3" y="5" width="18" height="14" rx="2" /><circle cx="8.5" cy="10" r="1.5" /><path d="M21 16l-5-5-9 8" /></g>,
    globe: <g {...p}><circle cx="12" cy="12" r="9" /><path d="M3 12h18M12 3c3 3 3 15 0 18M12 3c-3 3-3 15 0 18" /></g>,
    min: <g {...p}><path d="M5 12h14" /></g>,
    max: <g {...p}><rect x="5" y="5" width="14" height="14" rx="1.5" /></g>,
    close: <g {...p}><path d="M6 6l12 12M18 6L6 18" /></g>,
    play: <g {...p}><path d="M7 5l12 7-12 7z" /></g>,
    stop: <g {...p}><rect x="6" y="6" width="12" height="12" rx="1.5" /></g>,
    bell: <g {...p}><path d="M18 8a6 6 0 1 0-12 0c0 7-3 8-3 8h18s-3-1-3-8" /><path d="M13.7 21a2 2 0 0 1-3.4 0" /></g>,
    info: <g {...p}><circle cx="12" cy="12" r="9" /><path d="M12 11v5" /><circle cx="12" cy="7.6" r=".6" fill="currentColor" stroke="none" /></g>,
    power: <g {...p}><path d="M12 4v8" /><path d="M7.5 7a7 7 0 1 0 9 0" /></g>,
    appwindow: <g {...p}><rect x="3" y="5" width="18" height="14" rx="2.5" /><path d="M3 9h18" /><circle cx="6.2" cy="7" r=".5" fill="currentColor" stroke="none" /></g>,
    share: <g {...p}><circle cx="6" cy="12" r="2.4" /><circle cx="17" cy="6" r="2.4" /><circle cx="17" cy="18" r="2.4" /><path d="M8.1 10.9l6.8-3.6M8.1 13.1l6.8 3.6" /></g>,
    grid: <g {...p}><rect x="4" y="4" width="7" height="7" rx="1.5" /><rect x="13" y="4" width="7" height="7" rx="1.5" /><rect x="4" y="13" width="7" height="7" rx="1.5" /><rect x="13" y="13" width="7" height="7" rx="1.5" /></g>,
    search: <g {...p}><circle cx="11" cy="11" r="6.5" /><path d="M20 20l-4-4" /></g>,
    volume: <g {...p}><path d="M11 5L6 9H3v6h3l5 4z" /><path d="M16 9a4 4 0 0 1 0 6" /></g>,
  };
  return (
    <svg viewBox="0 0 24 24" className={className} aria-hidden="true">
      {paths[name] || null}
    </svg>
  );
};

const Switch = ({ checked, onChange }) => (
  <label className="switch" onClick={(e) => e.stopPropagation()}>
    <input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} />
    <span className="track" />
    <span className="knob" />
  </label>
);

const ToggleRow = ({ title, sub, checked, onChange }) => (
  <div className="toggle-row">
    <div>
      <div className="tl">{title}</div>
      {sub && <div className="ts">{sub}</div>}
    </div>
    <Switch checked={checked} onChange={onChange} />
  </div>
);

const Badge = ({ kind, children }) => (
  <span className={"badge " + kind}><span className="bd" />{children}</span>
);

Object.assign(window, { Icon, Switch, ToggleRow, Badge });

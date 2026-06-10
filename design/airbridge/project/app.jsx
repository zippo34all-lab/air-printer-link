/* app.jsx — AirBridge root: window chrome, sidebar, state, tweaks */
const { useState, useEffect } = React;

const TWEAK_DEFAULTS = /*EDITMODE-BEGIN*/{
  "accent": "#2a6fdb",
  "dark": false,
  "density": "regular",
  "radius": "soft"
}/*EDITMODE-END*/;

const DENSITY = {
  compact: { "--row-pad": "11px", "--gap": "10px" },
  regular: { "--row-pad": "16px", "--gap": "14px" },
  comfy:   { "--row-pad": "21px", "--gap": "18px" },
};
const RADIUS = {
  soft:  { "--radius": "10px", "--radius-sm": "7px" },
  sharp: { "--radius": "4px",  "--radius-sm": "3px" },
};

const INITIAL_PRINTERS = [
  { id: "hp", name: "HP LaserJet Pro M404", driver: "HP LaserJet · USB001", shared: true, expanded: true,
    shareName: "HP LaserJet — Кабинет", location: "Кабинет", color: false, duplex: true,
    colorCapable: false, duplexCapable: true, uuid: "e9b1c2a4-7f30-4d11-9a02-1c4f5e8a6b21", rp: "ipp/print" },
  { id: "canon", name: "Canon PIXMA TS8350", driver: "Canon Inkjet · Wi-Fi", shared: true, expanded: false,
    shareName: "Canon PIXMA — Гостиная", location: "Гостиная", color: true, duplex: true,
    colorCapable: true, duplexCapable: true, uuid: "a1f4d290-22be-4c08-bb71-90e3c1d7f045", rp: "ipp/print/canon" },
  { id: "pdf", name: "Microsoft Print to PDF", driver: "Виртуальный · отладка", shared: false, expanded: false,
    shareName: "Print to PDF", location: "", color: true, duplex: false,
    colorCapable: true, duplexCapable: false, uuid: "0c77a531-8e44-4f9a-9c2d-3b6e7a1f0d88", rp: "ipp/print/pdf" },
  { id: "brother", name: "Brother MFC-L2710DW", driver: "Brother · сеть", shared: false, expanded: false,
    shareName: "Brother MFC", location: "", color: false, duplex: true,
    colorCapable: false, duplexCapable: true, uuid: "5d2e9b07-1a63-44c5-8f0e-2c9a7b4d6e13", rp: "ipp/print/brother" },
];

const JOBS = [
  { id: 1, name: "Договор-аренды-2026.pdf", type: "pdf", source: "Safari", printer: "HP LaserJet Pro M404", pages: 3, state: "proc", progress: 64, time: "сейчас" },
  { id: 2, name: "Билеты-на-поезд.pdf", type: "pdf", source: "Почта", printer: "HP LaserJet Pro M404", pages: 2, state: "pend", progress: 0, time: "в очереди" },
  { id: 3, name: "IMG_4821.jpeg", type: "photo", source: "Фото", printer: "Canon PIXMA TS8350", pages: 1, state: "done", progress: 100, time: "2 мин назад" },
  { id: 4, name: "Презентация.pdf", type: "pdf", source: "Файлы", printer: "Canon PIXMA TS8350", pages: 12, state: "done", progress: 100, time: "14 мин назад" },
  { id: 5, name: "Чек-2271.pdf", type: "pdf", source: "Safari", printer: "Microsoft Print to PDF", pages: 1, state: "fail", progress: 0, time: "28 мин назад" },
];

const NAV = [
  { id: "printers", label: "Принтеры", icon: "printer" },
  { id: "jobs", label: "Задания", icon: "list" },
  { id: "status", label: "Статус службы", icon: "pulse" },
  { id: "settings", label: "Настройки", icon: "gear" },
];

const NET = { name: "HomeNet", host: "192.168.1.24" };

function App() {
  const [t, setTweak] = useTweaks(TWEAK_DEFAULTS);
  const [tab, setTab] = useState(localStorage.getItem("ab_tab") || "printers");
  const [printers, setPrinters] = useState(INITIAL_PRINTERS);
  const [jobs, setJobs] = useState(JOBS);
  const [running, setRunning] = useState(true);
  const [tray, setTray] = useState(localStorage.getItem("ab_tray") === "1");
  const [settings, setSettings] = useState({
    port: "631", mdns: "Managed", dpi: "300", autostart: true,
    formats: { pdf: true, urf: true, jpeg: true, png: true },
  });

  const theme = t.dark ? "dark" : "light";
  useEffect(() => { document.documentElement.setAttribute("data-theme", theme); }, [theme]);
  useEffect(() => { localStorage.setItem("ab_tab", tab); }, [tab]);

  // animate the in-progress job
  useEffect(() => {
    const iv = setInterval(() => {
      setJobs((js) => js.map((j) => j.state === "proc"
        ? { ...j, progress: j.progress >= 100 ? (j.progress) : Math.min(100, j.progress + 3) } : j));
    }, 700);
    return () => clearInterval(iv);
  }, []);

  const update = (id, patch) => setPrinters((ps) => ps.map((p) => p.id === id ? { ...p, ...patch } : p));
  const refresh = () => { setTab("printers"); };
  const setTheme = (v) => setTweak("dark", v === "dark");

  const winVars = {
    "--accent": t.accent,
    "--accent-ink": "#ffffff",
    ...DENSITY[t.density] || DENSITY.regular,
    ...RADIUS[t.radius] || RADIUS.soft,
  };

  const activeJobs = jobs.filter((j) => j.state === "proc" || j.state === "pend").length;
  const sharedCount = printers.filter((p) => p.shared).length;
  const now = new Date();
  const clockT = now.toLocaleTimeString("ru-RU", { hour: "2-digit", minute: "2-digit" });
  const clockD = now.toLocaleDateString("ru-RU", { day: "2-digit", month: "2-digit", year: "numeric" });
  const go = (id) => { setTab(id); setTray(false); };

  return (
    <React.Fragment>
    <div className="window" style={winVars} data-theme={theme}>
      {/* title bar */}
      <div className="titlebar">
        <div className="brand">
          <span className="logo"><Icon name="wifi" /></span>
          AirBridge
        </div>
        <div className="spacer" />
        <div className="wincontrols">
          <button title="Свернуть"><Icon name="min" /></button>
          <button title="Развернуть"><Icon name="max" /></button>
          <button className="close" title="Закрыть"><Icon name="close" /></button>
        </div>
      </div>

      <div className="shell">
        {/* sidebar */}
        <aside className="sidebar">
          <div className="nav-section">AirBridge</div>
          <nav className="nav">
            {NAV.map((n) => (
              <button key={n.id} className={"nav-item" + (tab === n.id ? " active" : "")} onClick={() => setTab(n.id)}>
                <Icon name={n.icon} className="ico" />
                {n.label}
                {n.id === "jobs" && activeJobs > 0 && <span className="count">{activeJobs}</span>}
              </button>
            ))}
          </nav>
          <div className="grow" />
          <div className="sidebar-foot">
            <div className="nav-section">Сведения</div>
            <nav className="nav">
              <button className={"nav-item" + (tab === "about" ? " active" : "")} onClick={() => setTab("about")}>
                <Icon name="info" className="ico" />О программе
              </button>
            </nav>
            <div className="build">AirBridge <span className="mono">0.6.0</span> · net8.0-windows</div>
          </div>
        </aside>

        {/* content */}
        <main className="content">
          <div className="topbar">
            <div className="tb-net">
              <Icon name="wifi" className="ico" />
              <span>Wi-Fi</span><span className="sep" />
              <b>{NET.name}</b><span className="sep" />
              <span className="host">{NET.host}</span>
            </div>
            <div className="spacer" />
            <div className="tb-pill">
              <span className={"dot " + (running ? "ok" : "warn")} />
              {running ? "Служба активна" : "Приостановлено"}
              <span className="mono">· :{settings.port}</span>
            </div>
            <button className="tb-ico-btn" onClick={() => setTab("jobs")} title="Задания">
              <Icon name="bell" />{activeJobs > 0 && <span className="nd" />}
            </button>
          </div>
          <div className="content-scroll" key={tab}>
            {tab === "printers" && <PrintersView printers={printers} update={update} refresh={refresh} />}
            {tab === "jobs" && <JobsView jobs={jobs} />}
            {tab === "status" && <StatusView printers={printers} jobs={jobs} running={running} toggleRunning={() => setRunning((r) => !r)} />}
            {tab === "settings" && <SettingsView settings={settings} setSettings={setSettings} theme={theme} setTheme={setTheme} />}
            {tab === "about" && <AboutView />}
          </div>
        </main>
      </div>

      <TweaksPanel>
        <TweakSection label="Оформление" />
        <TweakColor label="Акцент" value={t.accent}
          options={["#2a6fdb", "#1f8a5b", "#d97757", "#7a5af0", "#3a3a3a"]}
          onChange={(v) => setTweak("accent", v)} />
        <TweakToggle label="Тёмная тема" value={t.dark} onChange={(v) => setTweak("dark", v)} />
        <TweakSection label="Компоновка" />
        <TweakRadio label="Плотность" value={t.density}
          options={["compact", "regular", "comfy"]}
          onChange={(v) => setTweak("density", v)} />
        <TweakRadio label="Скругление" value={t.radius}
          options={["soft", "sharp"]}
          onChange={(v) => setTweak("radius", v)} />
      </TweaksPanel>
    </div>

      {/* desktop taskbar */}
      <div className="taskbar" data-theme={theme} style={winVars}>
        <div className="tb-left" />
        <div className="tb-center">
          <div className="tb-app" title="Пуск"><Icon name="grid" /></div>
          <div className="tb-app" title="Поиск"><Icon name="search" /></div>
          <div className="tb-app" title="AirBridge" onClick={() => setTray((v) => !v)}><Icon name="printer" /></div>
        </div>
        <div className="tb-right">
          <div className="tray-cluster">
            <button className="ti" title="Скрытые значки"><Icon name="caret" /></button>
            <button className="ti" title="Сеть"><Icon name="wifi" /></button>
            <button className="ti" title="Звук"><Icon name="volume" /></button>
            <button className={"ti tray-ab" + (tray ? " open" : "")} title="AirBridge" onClick={() => setTray((v) => !v)}>
              <span className="abm"><Icon name="wifi" /></span>
              <span className="badge-dot" />
            </button>
          </div>
          <div className="tb-clock">
            <div>{clockT}</div>
            <div className="d">{clockD}</div>
          </div>
        </div>
      </div>

      {/* tray menu */}
      {tray && <div className="tray-backdrop" onClick={() => setTray(false)} />}
      {tray && (
        <div className="tray-menu" data-theme={theme} style={winVars}>
          <div className="tm-head">
            <span className="tm-logo"><Icon name="wifi" /></span>
            <div className="tm-htext">
              <div className="tm-title">AirBridge</div>
              <div className="tm-sub" style={running ? null : { color: "var(--warn)" }}>
                <span className="d" style={running ? null : { background: "var(--warn)" }} />
                {running ? `AirPrint активен · ${sharedCount} принтер.` : "Общий доступ приостановлен"}
              </div>
            </div>
          </div>
          <div className="tm-body">
            <div className="tm-item" onClick={() => setRunning((r) => !r)}>
              <Icon name="share" className="ico" />
              Общий доступ
              <span className="right"><Switch checked={running} onChange={() => setRunning((r) => !r)} /></span>
            </div>
            <button className="tm-item" onClick={() => go("printers")}>
              <Icon name="appwindow" className="ico" />
              Открыть AirBridge
            </button>
            <button className="tm-item" onClick={() => go("jobs")}>
              <Icon name="list" className="ico" />
              Задания
              <span className="right">{activeJobs > 0 && <span className="count">{activeJobs}</span>}</span>
            </button>
            <div className="tm-sep" />
            <button className="tm-item danger" onClick={() => setTray(false)}>
              <Icon name="power" className="ico" />
              Выход
            </button>
          </div>
        </div>
      )}
    </React.Fragment>
  );
}

ReactDOM.createRoot(document.getElementById("root")).render(<App />);

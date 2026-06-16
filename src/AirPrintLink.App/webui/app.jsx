/* app.jsx — Air Printer Link root: window chrome, sidebar, live state via window.bridge */
const { useState, useEffect, useRef } = React;

/* Invisible edge zones that initiate the native resize loop in the WinForms host. */
function ResizeEdges() {
  const Z = 6, C = 14; // edge thickness / corner size
  const zones = [
    ["t",  { top: 0, left: C, right: C, height: Z, cursor: "ns-resize" }],
    ["b",  { bottom: 0, left: C, right: C, height: Z, cursor: "ns-resize" }],
    ["l",  { left: 0, top: C, bottom: C, width: Z, cursor: "ew-resize" }],
    ["r",  { right: 0, top: C, bottom: C, width: Z, cursor: "ew-resize" }],
    ["tl", { top: 0, left: 0, width: C, height: C, cursor: "nwse-resize" }],
    ["tr", { top: 0, right: 0, width: C, height: C, cursor: "nesw-resize" }],
    ["bl", { bottom: 0, left: 0, width: C, height: C, cursor: "nesw-resize" }],
    ["br", { bottom: 0, right: 0, width: C, height: C, cursor: "nwse-resize" }],
  ];
  return (
    <React.Fragment>
      {zones.map(([edge, style]) => (
        <div key={edge} style={{ position: "fixed", zIndex: 9999, ...style }}
          onMouseDown={(e) => { e.preventDefault(); window.bridge.win("resize-" + edge); }} />
      ))}
    </React.Fragment>
  );
}

const DEFAULT_FORMATS = { pdf: true, urf: true, pwgRaster: true, jpeg: true, png: true };
const withRequiredFormats = (s) => ({
  ...s,
  formats: { ...DEFAULT_FORMATS, ...(s.formats || {}), urf: true, pwgRaster: true },
  language: ["system", "ru", "en"].includes(s.language) ? s.language : "system",
});

const SYSTEM_LANG = ((navigator.language || navigator.userLanguage || "en").toLowerCase().startsWith("ru")) ? "ru" : "en";
const LANG_LABELS = {
  system: { ru: "Системный", en: "System" },
  ru: { ru: "Русский", en: "Russian" },
  en: { ru: "English", en: "English" },
};
const I18N = {
  ru: {
    navPrinters: "Принтеры", navJobs: "Задания", navStatus: "Статус службы", navSettings: "Настройки",
    navInfo: "Сведения", about: "О программе", build: "сборка", serviceActive: "Служба активна",
    servicePaused: "Приостановлено", serviceDown: "Служба недоступна",
    minimize: "Свернуть", maximize: "Развернуть", close: "Закрыть",
    jobsTitle: "Задания",
  },
  en: {
    navPrinters: "Printers", navJobs: "Jobs", navStatus: "Service Status", navSettings: "Settings",
    navInfo: "Info", about: "About", build: "build", serviceActive: "Service active",
    servicePaused: "Paused", serviceDown: "Service unavailable",
    minimize: "Minimize", maximize: "Maximize", close: "Close",
    jobsTitle: "Jobs",
  },
};

function App() {
  const [tab, setTab] = useState(localStorage.getItem("apl_tab") || "printers");
  const [printers, setPrinters] = useState([]);
  const [jobs, setJobs] = useState([]);
  const [status, setStatus] = useState(null);
  const [connected, setConnected] = useState(true); // pipe link to the background service
  const [ver, setVer] = useState({ version: "0.1.0", build: "" });
  const [settings, setSettings] = useState({
    port: "631", mdns: "Managed", dpi: "300", autostart: true,
    formats: { pdf: true, urf: true, pwgRaster: true, jpeg: true, png: true }, theme: "light", language: "system",
  });
  const pendingRef = useRef({}); // printer id -> { patch, timer } (debounced server sync)

  const theme = settings.theme === "dark" ? "dark" : "light";
  const lang = settings.language === "ru" || settings.language === "en" ? settings.language : SYSTEM_LANG;
  const t = (key) => (I18N[lang] && I18N[lang][key]) || I18N.en[key] || key;
  const nav = [
    { id: "printers", label: t("navPrinters"), icon: "printer" },
    { id: "jobs", label: t("navJobs"), icon: "list" },
    { id: "status", label: t("navStatus"), icon: "pulse" },
    { id: "settings", label: t("navSettings"), icon: "gear" },
  ];
  useEffect(() => { document.documentElement.setAttribute("data-theme", theme); }, [theme]);
  useEffect(() => { document.documentElement.lang = lang; }, [lang]);
  useEffect(() => { localStorage.setItem("apl_tab", tab); }, [tab]);

  // Initial load + live event subscriptions.
  useEffect(() => {
    const b = window.bridge;
    fetch("version.json").then((r) => r.json()).then(setVer).catch(() => {});

    const reload = async () => {
      try {
        let [pl, st, gs, jl] = await Promise.all([
          b.request("printers.list"), b.request("status.get"),
          b.request("settings.get"), b.request("jobs.list"),
        ]);
        if (!pl || pl.length === 0) pl = await b.request("printers.refresh");
        setPrinters((pl || []).map((p) => ({ ...p, expanded: false })));
        setStatus(st);
        setJobs(jl || []);
        setSettings((s) => withRequiredFormats({ ...s, ...gs, port: String(gs.port), dpi: String(gs.dpi) }));
      } catch (e) { console.error("load failed", e); }
    };
    reload();

    b.on("jobs", (d) => setJobs(d || []));
    b.on("status", (d) => setStatus(d));
    b.on("log", (d) => setStatus((s) => (s ? { ...s, log: [...(s.log || []).slice(-79), d] } : s)));
    // Host tells us when the background service drops or comes back. On reconnect, re-pull the
    // snapshot so the UI stops showing stale state after the service was restarted.
    b.on("conn", (d) => {
      const up = !!(d && d.connected);
      setConnected(up);
      if (up) reload();
    });
  }, []);

  // Slow, smooth wheel scrolling for the content pane (raw wheel deltas feel too fast in WebView2).
  useEffect(() => {
    let el = null, goal = 0, raf = 0;
    const step = () => {
      raf = requestAnimationFrame(() => {
        if (!el) { raf = 0; return; }
        const d = goal - el.scrollTop;
        if (Math.abs(d) < 0.6) { el.scrollTop = goal; raf = 0; return; }
        el.scrollTop += d * 0.18;
        step();
      });
    };
    const onWheel = (e) => {
      const t = e.target.closest && e.target.closest(".content-scroll");
      if (!t) return;
      e.preventDefault();
      if (el !== t || !raf) { el = t; goal = t.scrollTop; }
      goal = Math.max(0, Math.min(el.scrollHeight - el.clientHeight, goal + e.deltaY * 0.4));
      if (!raf) step();
    };
    document.addEventListener("wheel", onWheel, { passive: false });
    return () => { document.removeEventListener("wheel", onWheel); cancelAnimationFrame(raf); };
  }, []);

  const running = status ? status.running : true;
  const activeJobs = jobs.filter((j) => j.state === "proc" || j.state === "pend").length;
  const net = status ? status.netInterface : "";

  // Local state is the source of truth while editing; server sync is debounced and its echo is
  // ignored — applying stale responses mid-typing is what made characters vanish/reappear.
  const update = (id, patch) => {
    setPrinters((ps) => ps.map((p) => (p.id === id ? { ...p, ...patch } : p)));
    const server = {};
    ["shared", "shareName", "location", "color", "duplex"].forEach((k) => { if (k in patch) server[k] = patch[k]; });
    if (!Object.keys(server).length) return;

    const slot = (pendingRef.current[id] = pendingRef.current[id] || { patch: {} });
    Object.assign(slot.patch, server);
    clearTimeout(slot.timer);
    slot.timer = setTimeout(() => {
      const p = slot.patch;
      slot.patch = {};
      window.bridge.request("printers.update", { id, patch: p }).catch(() => {});
    }, 350);
  };

  const refresh = () => window.bridge.request("printers.refresh")
    .then((pl) => setPrinters((pl || []).map((p) => ({ ...p, expanded: false })))).catch(() => {});

  const persist = (next) => {
    const normalized = withRequiredFormats(next);
    return window.bridge.request("settings.set", {
      port: parseInt(normalized.port) || 631, mdns: normalized.mdns, dpi: parseInt(normalized.dpi) || 300,
      autostart: !!normalized.autostart, theme: normalized.theme, language: normalized.language, formats: normalized.formats,
    });
  };
  const setSettingsFn = (updater) => setSettings((prev) => {
    const raw = typeof updater === "function" ? updater(prev) : updater;
    const next = withRequiredFormats(raw);
    persist(next).catch(() => {});
    if (next.autostart !== prev.autostart) window.bridge.win(next.autostart ? "autostart-on" : "autostart-off");
    return next;
  });
  const setTheme = (v) => setSettingsFn((s) => ({ ...s, theme: v }));
  const toggleRunning = () => window.bridge.request(running ? "service.stop" : "service.start")
    .then((st) => setStatus(st)).catch(() => {});

  return (
    <div className="window" data-theme={theme}>
      <ResizeEdges />
      <div className="titlebar" onMouseDown={(e) => { if (e.target.closest(".wincontrols")) return; window.bridge.win("drag"); }}>
        <div className="brand">
          <span className="logo"><img src="appicon.png" alt="" /></span>
          Air Printer Link
        </div>
        <div className="spacer" />
        <div className="wincontrols">
          <button title={t("minimize")} onClick={() => window.bridge.win("minimize")}><Icon name="min" /></button>
          <button title={t("maximize")} onClick={() => window.bridge.win("maximize")}><Icon name="max" /></button>
          <button className="close" title={t("close")} onClick={() => window.bridge.win("close")}><Icon name="close" /></button>
        </div>
      </div>

      <div className="shell">
        <aside className="sidebar">
          <div className="nav-section">Air Printer Link</div>
          <nav className="nav">
            {nav.map((n) => (
              <button key={n.id} className={"nav-item" + (tab === n.id ? " active" : "")} onClick={() => setTab(n.id)}>
                <Icon name={n.icon} className="ico" />
                {n.label}
                {n.id === "jobs" && activeJobs > 0 && <span className="count">{activeJobs}</span>}
              </button>
            ))}
          </nav>
          <div className="grow" />
          <div className="sidebar-foot">
            <div className="nav-section">{t("navInfo")}</div>
            <nav className="nav">
              <button className={"nav-item" + (tab === "about" ? " active" : "")} onClick={() => setTab("about")}>
                <Icon name="info" className="ico" />{t("about")}
              </button>
            </nav>
            <div className="build">Air Printer Link <span className="mono">{ver.version}</span> · {t("build")} <span className="mono">{ver.build || "—"}</span></div>
          </div>
        </aside>

        <main className="content">
          <div className="topbar">
            <div className="tb-net">
              <Icon name="wifi" className="ico" />
              <span className="host">{net || "—"}</span>
            </div>
            <div className="spacer" />
            <div className="tb-pill">
              <span className={"dot " + (!connected ? "warn" : running ? "ok" : "warn")} />
              {!connected ? t("serviceDown") : running ? t("serviceActive") : t("servicePaused")}
              <span className="mono">· :{settings.port}</span>
            </div>
            <button className="tb-ico-btn" onClick={() => setTab("jobs")} title={t("jobsTitle")}>
              <Icon name="bell" />{activeJobs > 0 && <span className="nd" />}
            </button>
          </div>
          <div className="content-scroll" key={tab}>
            {tab === "printers" && <PrintersView printers={printers} update={update} refresh={refresh} settings={settings} lang={lang} t={t} />}
            {tab === "jobs" && <JobsView jobs={jobs} lang={lang} />}
            {tab === "status" && <StatusView status={status} toggleRunning={toggleRunning} lang={lang} connected={connected} />}
            {tab === "settings" && <SettingsView settings={settings} setSettings={setSettingsFn} theme={theme} setTheme={setTheme} ver={ver} lang={lang} systemLang={SYSTEM_LANG} langLabels={LANG_LABELS} />}
            {tab === "about" && <AboutView ver={ver} lang={lang} />}
          </div>
        </main>
      </div>
    </div>
  );
}

ReactDOM.createRoot(document.getElementById("root")).render(<App />);

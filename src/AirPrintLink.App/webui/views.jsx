/* views.jsx — AirPrint Link screens (adapted from the design; live data via window.bridge) */

/* ---------------- helpers ---------------- */
const VIEW_DEFAULT_FORMATS = { pdf: true, urf: true, pwgRaster: true, jpeg: true, png: true };
const pdlFromSettings = (settings) => {
  const f = { ...VIEW_DEFAULT_FORMATS, ...((settings && settings.formats) || {}), urf: true, pwgRaster: true };
  const formats = [];
  if (f.pdf) formats.push("application/pdf");
  formats.push("image/urf");
  formats.push("image/pwg-raster");
  if (f.jpeg) formats.push("image/jpeg");
  if (f.png) formats.push("image/png");
  return formats.join(",");
};

const txtRecords = (p, settings) => ([
  ["rp", p.rp], ["txtvers", "1"], ["qtotal", "1"], ["air", "none"], ["TLS", "none"],
  ["ty", p.shareName || p.name],
  ["note", p.location || "—"], ["pdl", pdlFromSettings(settings)],
  ["URF", "V1.4,CP1,PQ4,RS300-600,SRGB24,W8,DM1,IS1"],
  ["Color", (p.color && p.colorCapable) ? "T" : "F"], ["Duplex", (p.duplex && p.duplexCapable) ? "T" : "F"],
  ["Copies", "F"], ["Collate", "F"], ["PaperMax", "legal-A4"],
  ["Scan", "F"], ["kind", "document"], ["UUID", p.uuid], ["priority", "50"],
]);

const VIEW_I18N = {
  ru: {
    printersTitle: "Принтеры",
    printersIntro: "Выберите принтеры, которые станут доступны для печати с iPhone, iPad, macOS и Android-устройств через Wi-Fi.",
    refresh: "Обновить",
    noPrinters: "Принтеры не найдены",
    noPrintersHint: "Нажмите «Обновить», чтобы пересканировать систему.",
    advertised: "Анонсируется",
    notAdvertised: "Не анонсируется",
    notShared: "Не расшарен",
    shareName: "Имя для общего доступа (ty)",
    location: "Расположение (note)",
    locationPlaceholder: "Например: Кабинет",
    color: "Цветная печать",
    bwPrinter: "Принтер чёрно-белый",
    duplex: "Двусторонняя (Duplex)",
    unsupported: "Не поддерживается",
    txtRecords: "Записи DNS-SD TXT",
    jobsTitle: "Задания",
    queueEmpty: "Очередь пуста",
    queueEmptyHint: "Задания печати с устройств появятся здесь.",
    jobsIntro: "Документы, отправленные на печать с устройств в сети. Состояния: ожидает → обрабатывается → готово.",
    error: "Ошибка",
    pages: "стр.",
    done: "Готово",
    pending: "Ожидает",
    processing: "Обработка",
    statusTitle: "Статус службы",
    statusIntro: "Состояние фоновой службы Air Printer Link, анонса по сети и недавних событий.",
    stop: "Остановить",
    start: "Запустить",
    serviceUnreachable: "Служба недоступна",
    serviceUnreachableHint: "Фоновая служба остановлена или была завершена. Запустите её, чтобы возобновить обнаружение и печать.",
    startService: "Запустить службу",
    printedToday: "Напечатано сегодня",
    activeJobs: "Активных заданий",
    sharedPrinters: "Расшарено принтеров",
    service: "Служба",
    serviceName: "Служба Air Printer Link",
    running: "Запущена",
    stopped: "Остановлена",
    ippServer: "IPP-сервер (Kestrel)",
    networkInterface: "Сетевой интерфейс",
    firewall: "Брандмауэр Windows",
    eventLog: "Журнал событий",
    noEvents: "нет событий",
    settingsTitle: "Настройки",
    settingsIntro: "Параметры службы, сети, языка и приёма документов.",
    network: "Сеть",
    ippPort: "IPP-порт",
    ippPortHint: "Стандартный порт AirPrint — 631. Меняйте только при конфликте (применится после перезапуска службы).",
    mdns: "Механизм mDNS",
    mdnsHint: "Встроенный managed-адвертайзер или системный Apple Bonjour как фолбэк.",
    documents: "Приём документов",
    compatibilityFormat: "Обязательный формат совместимости",
    dpi: "Целевой DPI растеризации",
    dpiHint: "Разрешение, в котором PDF, URF и PWG Raster преобразуются в страницы для спулера.",
    system: "Система",
    autostart: "Запускать при входе в Windows",
    autostartHint: "Окно Air Printer Link стартует автоматически; служба работает всегда.",
    appearance: "Внешний вид",
    appearanceHint: "Светлая или тёмная тема интерфейса.",
    light: "Светлая",
    dark: "Тёмная",
    language: "Язык интерфейса",
    languageHint: "При выборе «Системный» язык берётся из настроек Windows/WebView.",
    appInfo: "Air Printer Link",
    versionBuild: "Версия {version} · Сборка {build} · Открытые стандарты DNS-SD + IPP · Лицензия MIT.",
    aboutSubtitle: "Печать с iPhone, iPad, Mac и Android через открытые сетевые протоколы.",
    aboutBody: "Air Printer Link превращает принтеры, подключённые к этому ПК, в устройства, доступные по Wi-Fi с iPhone, iPad, Mac и Android. Для Apple-устройств используется AirPrint, для Android — IPP Everywhere/Mopria. Построен полностью на открытых спецификациях — проприетарный код не используется.",
    info: "Сведения",
    author: "Автор",
    license: "Лицензия",
    licenseText: "MIT License · свободное ПО с открытым кодом",
    version: "Версия / сборка",
    standards: "Открытые стандарты",
    technologies: "Технологии",
    legal: "Правовая информация",
    legalText: "AirPrint®, iPhone®, iPad® и macOS® — товарные знаки Apple Inc., зарегистрированные в США и других странах. Android™ — товарный знак Google LLC. Air Printer Link — независимый проект: он не аффилирован с Apple Inc. или Google LLC, не спонсируется и не одобрен ими. Названия AirPrint, Android, IPP Everywhere и Mopria используются исключительно для указания совместимости. Windows® — товарный знак Microsoft Corporation. Программа распространяется «как есть», без каких-либо гарантий, на условиях лицензии MIT.",
    footer: "© 2026 Denis Kulakov · MIT License · Открытые протоколы DNS-SD и IPP.",
  },
  en: {
    printersTitle: "Printers",
    printersIntro: "Choose the printers that will be available over Wi-Fi from iPhone, iPad, macOS, and Android devices.",
    refresh: "Refresh",
    noPrinters: "No printers found",
    noPrintersHint: "Click Refresh to scan the system again.",
    advertised: "Advertised",
    notAdvertised: "Not advertised",
    notShared: "Not shared",
    shareName: "Share name (ty)",
    location: "Location (note)",
    locationPlaceholder: "For example: Office",
    color: "Color printing",
    bwPrinter: "Black-and-white printer",
    duplex: "Two-sided (Duplex)",
    unsupported: "Not supported",
    txtRecords: "DNS-SD TXT records",
    jobsTitle: "Jobs",
    queueEmpty: "Queue is empty",
    queueEmptyHint: "Print jobs from devices will appear here.",
    jobsIntro: "Documents sent from network devices. States: pending → processing → done.",
    error: "Error",
    pages: "pages",
    done: "Done",
    pending: "Pending",
    processing: "Processing",
    statusTitle: "Service Status",
    statusIntro: "Background service, network advertising, and recent events.",
    stop: "Stop",
    start: "Start",
    serviceUnreachable: "Service unavailable",
    serviceUnreachableHint: "The background service is stopped or was terminated. Start it to resume discovery and printing.",
    startService: "Start service",
    printedToday: "Printed today",
    activeJobs: "Active jobs",
    sharedPrinters: "Shared printers",
    service: "Service",
    serviceName: "Air Printer Link service",
    running: "Running",
    stopped: "Stopped",
    ippServer: "IPP server (Kestrel)",
    networkInterface: "Network interface",
    firewall: "Windows Firewall",
    eventLog: "Event log",
    noEvents: "no events",
    settingsTitle: "Settings",
    settingsIntro: "Service, network, language, and document intake settings.",
    network: "Network",
    ippPort: "IPP port",
    ippPortHint: "The standard AirPrint port is 631. Change this only when there is a conflict; restart the service to apply.",
    mdns: "mDNS mechanism",
    mdnsHint: "Built-in managed advertiser or system Apple Bonjour fallback.",
    documents: "Document intake",
    compatibilityFormat: "Required compatibility format",
    dpi: "Target rasterization DPI",
    dpiHint: "Resolution used to convert PDF, URF, and PWG Raster pages for the spooler.",
    system: "System",
    autostart: "Start at Windows sign-in",
    autostartHint: "Air Printer Link opens automatically; the background service keeps running.",
    appearance: "Appearance",
    appearanceHint: "Light or dark interface theme.",
    light: "Light",
    dark: "Dark",
    language: "Interface language",
    languageHint: "System uses the Windows/WebView language.",
    appInfo: "Air Printer Link",
    versionBuild: "Version {version} · Build {build} · Open standards DNS-SD + IPP · MIT License.",
    aboutSubtitle: "Printing from iPhone, iPad, Mac, and Android through open network protocols.",
    aboutBody: "Air Printer Link turns printers connected to this PC into Wi-Fi printers for iPhone, iPad, Mac, and Android. Apple devices use AirPrint; Android uses IPP Everywhere/Mopria. It is built entirely on open specifications with no proprietary code.",
    info: "Info",
    author: "Author",
    license: "License",
    licenseText: "MIT License · free and open-source software",
    version: "Version / build",
    standards: "Open Standards",
    technologies: "Technologies",
    legal: "Legal",
    legalText: "AirPrint®, iPhone®, iPad®, and macOS® are trademarks of Apple Inc., registered in the U.S. and other countries. Android™ is a trademark of Google LLC. Air Printer Link is an independent project: it is not affiliated with, sponsored by, or endorsed by Apple Inc. or Google LLC. The names AirPrint, Android, IPP Everywhere, and Mopria are used only to indicate compatibility. Windows® is a trademark of Microsoft Corporation. The software is provided as-is, without warranties, under the MIT License.",
    footer: "© 2026 Denis Kulakov · MIT License · Open DNS-SD and IPP protocols.",
  },
};

const vl = (lang, key) => (VIEW_I18N[lang] && VIEW_I18N[lang][key]) || VIEW_I18N.en[key] || key;
const vf = (lang, key, values) => Object.entries(values).reduce(
  (s, [k, v]) => s.replaceAll(`{${k}}`, v || "—"),
  vl(lang, key));

// Localized "x ago" from an absolute epoch-ms timestamp. Computed in the UI (not the service) so
// it stays in the current language and re-renders over time instead of freezing at the last push.
function timeAgo(ms, lang) {
  if (!ms) return "";
  const sec = Math.max(0, Math.floor((Date.now() - ms) / 1000));
  if (sec < 10) return lang === "ru" ? "сейчас" : "just now";
  if (sec < 60) return lang === "ru" ? `${sec} с назад` : `${sec} s ago`;
  const min = Math.floor(sec / 60);
  if (min < 60) return lang === "ru" ? `${min} мин назад` : `${min} min ago`;
  const hr = Math.floor(min / 60);
  if (hr < 24) return lang === "ru" ? `${hr} ч назад` : `${hr} h ago`;
  const d = new Date(ms), p = (n) => String(n).padStart(2, "0");
  return `${p(d.getDate())}.${p(d.getMonth() + 1)} ${p(d.getHours())}:${p(d.getMinutes())}`;
}

// Localized plural for the printer count shown in the mDNS status line.
function printersWord(n, lang) {
  if (lang !== "ru") return n === 1 ? "printer" : "printers";
  const a = Math.abs(n) % 100, b = a % 10;
  if (a > 10 && a < 20) return "принтеров";
  if (b === 1) return "принтер";
  if (b >= 2 && b <= 4) return "принтера";
  return "принтеров";
}

/* ---------------- Printers ---------------- */
function PrintersView({ printers, update, refresh, settings, lang }) {
  return (
    <div className="page fade">
      <div className="page-head head-row">
        <div>
          <h1>{vl(lang, "printersTitle")}</h1>
          <p>{vl(lang, "printersIntro")}</p>
        </div>
        <button className="btn" onClick={refresh}><Icon name="refresh" />{vl(lang, "refresh")}</button>
      </div>

      <div className="stack">
        {printers.length === 0 && (
          <div className="card"><div className="empty">
            <div className="ec"><Icon name="printer" /></div>
            <div style={{ fontWeight: 600, color: "var(--ink)", fontSize: 14 }}>{vl(lang, "noPrinters")}</div>
            <div style={{ marginTop: 4, fontSize: 13 }}>{vl(lang, "noPrintersHint")}</div>
          </div></div>
        )}
        {printers.map((p) => {
          const expanded = p.expanded && p.shared;
          return (
            <div key={p.id} className={"card printer" + (p.shared ? " shared" : "")}>
              <div className="printer-head" onClick={() => p.shared && update(p.id, { expanded: !p.expanded })}>
                <div className="printer-ico"><Icon name="printer" /></div>
                <div className="printer-meta">
                  <div className="printer-name">
                    {p.name}
                    {p.shared && <span className="chip live">{vl(lang, "advertised")}</span>}
                  </div>
                  <div className="printer-sub">
                    <span>{p.driver}</span>
                    <span className="pdot" />
                    <span>{p.shared ? <span className="mono">{p.shareName}</span> : vl(lang, "notShared")}</span>
                  </div>
                </div>
                <Switch checked={p.shared} onChange={(v) => update(p.id, { shared: v, expanded: v })} />
              </div>

              {expanded && (
                <div className="printer-detail">
                  <div className="field-grid">
                    <div className="field">
                      <label>{vl(lang, "shareName")}</label>
                      <input className="txt" value={p.shareName} onChange={(e) => update(p.id, { shareName: e.target.value })} />
                    </div>
                    <div className="field">
                      <label>{vl(lang, "location")}</label>
                      <input className="txt" value={p.location} onChange={(e) => update(p.id, { location: e.target.value })} placeholder={vl(lang, "locationPlaceholder")} />
                    </div>
                  </div>

                  <div className="opts-row">
                    <div className="col">
                      <ToggleRow title={vl(lang, "color")} sub={p.colorCapable ? "Color = T" : vl(lang, "bwPrinter")}
                        checked={p.color && p.colorCapable} onChange={(v) => p.colorCapable && update(p.id, { color: v })} />
                    </div>
                    <div className="col">
                      <ToggleRow title={vl(lang, "duplex")} sub={p.duplexCapable ? "sides — two-sided" : vl(lang, "unsupported")}
                        checked={p.duplex && p.duplexCapable} onChange={(v) => p.duplexCapable && update(p.id, { duplex: v })} />
                    </div>
                  </div>

                  <details className="txt-box">
                    <summary><Icon name="caret" className="caret" />{vl(lang, "txtRecords")} · <span className="mono">_universal/_print._sub._ipp._tcp</span></summary>
                    <div className="txt-records mono">
                      {txtRecords(p, settings).map(([k, v], i) => (
                        <div key={i}><span className="k">{k}</span>={v}</div>
                      ))}
                    </div>
                  </details>
                </div>
              )}
            </div>
          );
        })}
      </div>
    </div>
  );
}

/* ---------------- Jobs ---------------- */
function JobsView({ jobs, lang }) {
  // Re-render periodically so the "x ago" labels keep advancing even when no new job events arrive.
  const [, tick] = React.useState(0);
  React.useEffect(() => {
    const t = setInterval(() => tick((n) => n + 1), 15000);
    return () => clearInterval(t);
  }, []);

  if (!jobs || jobs.length === 0) {
    return (
      <div className="page fade">
        <div className="page-head"><h1>{vl(lang, "jobsTitle")}</h1></div>
        <div className="card"><div className="empty">
          <div className="ec"><Icon name="jobs" /></div>
          <div style={{ fontWeight: 600, color: "var(--ink)", fontSize: 14 }}>{vl(lang, "queueEmpty")}</div>
          <div style={{ marginTop: 4, fontSize: 13 }}>{vl(lang, "queueEmptyHint")}</div>
        </div></div>
      </div>
    );
  }
  return (
    <div className="page fade">
      <div className="page-head head-row">
        <div>
          <h1>{vl(lang, "jobsTitle")}</h1>
          <p>{vl(lang, "jobsIntro")}</p>
        </div>
      </div>
      <div className="card">
        {jobs.map((j) => (
          <div key={j.id} className="job">
            <div className="job-ico"><Icon name={j.type === "photo" ? "photo" : "pdf"} /></div>
            <div className="job-meta">
              <div className="job-name">{j.name}</div>
              <div className={"job-sub" + (j.state === "fail" ? " err" : "")}>
                {j.state === "fail" && j.error ? `${vl(lang, "error")}: ${j.error}` : `${j.source} · ${j.printer} · ${j.pages} ${vl(lang, "pages")}`}
              </div>
            </div>
            <div className="job-right">
              {j.state === "proc"
                ? <div className="progress"><i style={{ width: j.progress + "%" }} /></div>
                : <Badge kind={j.state}>{{ done: vl(lang, "done"), pend: vl(lang, "pending"), fail: vl(lang, "error") }[j.state]}</Badge>}
              <div className="job-time">{j.state === "proc" ? `${vl(lang, "processing")} · ${j.progress}%` : timeAgo(j.createdAtMs, lang)}</div>
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}

/* ---------------- Status ---------------- */
function StatusView({ status, toggleRunning, lang, connected = true }) {
  const s = status || { running: true, metrics: {}, kestrel: "—", mdnsActive: false, firewall: "", netInterface: "", log: [] };
  const m = s.metrics || { doneToday: 0, active: 0, shared: 0, total: 0 };
  const running = s.running;
  const logClass = (lvl) => lvl === "warning" || lvl === "error" ? "wn" : "ac";

  return (
    <div className="page fade">
      <div className="page-head head-row">
        <div>
          <h1>{vl(lang, "statusTitle")}</h1>
          <p>{vl(lang, "statusIntro")}</p>
        </div>
        {connected
          ? <button className={"btn" + (running ? "" : " primary")} onClick={toggleRunning}>
              <Icon name={running ? "stop" : "play"} />{running ? vl(lang, "stop") : vl(lang, "start")}
            </button>
          : <button className="btn primary" onClick={() => window.bridge.win("restart-service")}>
              <Icon name="play" />{vl(lang, "startService")}
            </button>}
      </div>

      {!connected && (
        <div className="card banner-warn">
          <Icon name="pulse" className="ico" />
          <div>
            <div className="banner-title">{vl(lang, "serviceUnreachable")}</div>
            <div className="banner-sub">{vl(lang, "serviceUnreachableHint")}</div>
          </div>
          <button className="btn primary" onClick={() => window.bridge.win("restart-service")}>
            <Icon name="play" />{vl(lang, "startService")}
          </button>
        </div>
      )}

      <div className="metrics">
        <div className="metric"><div className="mv">{m.doneToday || 0}</div><div className="ml">{vl(lang, "printedToday")}</div></div>
        <div className="metric"><div className="mv">{m.active || 0}</div><div className="ml">{vl(lang, "activeJobs")}</div></div>
        <div className="metric"><div className="mv">{m.shared || 0} <small>/ {m.total || 0}</small></div><div className="ml">{vl(lang, "sharedPrinters")}</div></div>
      </div>

      <div className="section-label">{vl(lang, "service")}</div>
      <div className="card kv-card">
        <div className="kv">
          <div className="kl"><Icon name="pulse" className="ico" />{vl(lang, "serviceName")}</div>
          <div className="kr"><span className={"dot " + (running ? "ok" : "err")} />{running ? vl(lang, "running") : vl(lang, "stopped")}</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="port" className="ico" />{vl(lang, "ippServer")}</div>
          <div className="kr mono">{s.kestrel}</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="wifi" className="ico" />mDNS / Bonjour</div>
          <div className="kr">{s.mdnsActive && <span className="dot ok" />}{s.mdnsActive ? `${vl(lang, "advertised")} · ${m.shared || 0} ${printersWord(m.shared || 0, lang)}` : vl(lang, "notAdvertised")}</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="globe" className="ico" />{vl(lang, "networkInterface")}</div>
          <div className="kr mono">{s.netInterface}</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="shield" className="ico" />{vl(lang, "firewall")}</div>
          <div className="kr"><span className="dot ok" />{s.firewall}</div>
        </div>
      </div>

      <div className="section-label">{vl(lang, "eventLog")}</div>
      <div className="log mono">
        {(!s.log || s.log.length === 0) && <div><span className="ts">—</span> {vl(lang, "noEvents")}</div>}
        {(s.log || []).map((l, i) => (
          <div key={i}><span className="ts">{l.time}</span> <span className={logClass(l.level)}>{l.message}</span></div>
        ))}
      </div>
    </div>
  );
}

/* ---------------- Settings ---------------- */
function SettingsView({ settings, setSettings, theme, setTheme, ver, lang, systemLang, langLabels }) {
  const formats = [
    { id: "pdf", label: "application/pdf" },
    { id: "urf", label: "image/urf", required: true },
    { id: "pwgRaster", label: "image/pwg-raster", required: true, note: "Android" },
    { id: "jpeg", label: "image/jpeg" },
    { id: "png", label: "image/png" },
  ];
  const fmts = { ...VIEW_DEFAULT_FORMATS, ...(settings.formats || {}), urf: true, pwgRaster: true };
  const toggleFmt = (id) => {
    if (id === "urf" || id === "pwgRaster") return;
    setSettings((s) => {
      const current = { ...VIEW_DEFAULT_FORMATS, ...(s.formats || {}), urf: true, pwgRaster: true };
      return { ...s, formats: { ...current, [id]: !current[id], urf: true, pwgRaster: true } };
    });
  };

  return (
    <div className="page fade">
      <div className="page-head"><h1>{vl(lang, "settingsTitle")}</h1><p>{vl(lang, "settingsIntro")}</p></div>

      <div className="section-label">{vl(lang, "network")}</div>
      <div className="card">
        <div className="set-row">
          <div>
            <div className="sl">{vl(lang, "ippPort")}</div>
            <div className="ss">{vl(lang, "ippPortHint")}</div>
          </div>
          <input className="input-inline" value={settings.port} onChange={(e) => setSettings((s) => ({ ...s, port: e.target.value.replace(/\D/g, "").slice(0, 5) }))} />
        </div>
        <div className="set-row">
          <div>
            <div className="sl">{vl(lang, "mdns")}</div>
            <div className="ss">{vl(lang, "mdnsHint")}</div>
          </div>
          <div className="seg">
            {["Managed", "Bonjour"].map((o) => (
              <button key={o} className={settings.mdns === o ? "on" : ""} onClick={() => setSettings((s) => ({ ...s, mdns: o }))}>{o}</button>
            ))}
          </div>
        </div>
      </div>

      <div className="section-label">{vl(lang, "documents")}</div>
      <div className="card">
        <div className="fmt-list">
          {formats.map((f) => (
            <button key={f.id} className={"fmt" + (fmts[f.id] ? " on" : "") + (f.required ? " locked" : "")}
              disabled={!!f.required} title={f.required ? vl(lang, "compatibilityFormat") : ""}
              onClick={() => toggleFmt(f.id)}>
              {fmts[f.id] && <Icon name="check" className="check" />}{f.label}
              {f.required && <span className="fmt-note">{f.note || "AirPrint"}</span>}
            </button>
          ))}
        </div>
        <div className="set-row" style={{ borderTop: "1px solid var(--line-soft)" }}>
          <div>
            <div className="sl">{vl(lang, "dpi")}</div>
            <div className="ss">{vl(lang, "dpiHint")}</div>
          </div>
          <div className="seg">
            {["150", "300", "600"].map((o) => (
              <button key={o} className={settings.dpi === o ? "on" : ""} onClick={() => setSettings((s) => ({ ...s, dpi: o }))}>{o}</button>
            ))}
          </div>
        </div>
      </div>

      <div className="section-label">{vl(lang, "system")}</div>
      <div className="card">
        <div className="set-row">
          <div>
            <div className="sl">{vl(lang, "autostart")}</div>
            <div className="ss">{vl(lang, "autostartHint")}</div>
          </div>
          <Switch checked={!!settings.autostart} onChange={(v) => setSettings((s) => ({ ...s, autostart: v }))} />
        </div>
        <div className="set-row">
          <div>
            <div className="sl">{vl(lang, "appearance")}</div>
            <div className="ss">{vl(lang, "appearanceHint")}</div>
          </div>
          <div className="seg">
            {[["light", vl(lang, "light")], ["dark", vl(lang, "dark")]].map(([v, l]) => (
              <button key={v} className={theme === v ? "on" : ""} onClick={() => setTheme(v)}>{l}</button>
            ))}
          </div>
        </div>
        <div className="set-row">
          <div>
            <div className="sl">{vl(lang, "language")}</div>
            <div className="ss">{vl(lang, "languageHint")} ({systemLang.toUpperCase()})</div>
          </div>
          <div className="seg">
            {["system", "ru", "en"].map((v) => (
              <button key={v} className={(settings.language || "system") === v ? "on" : ""} onClick={() => setSettings((s) => ({ ...s, language: v }))}>
                {langLabels[v][lang]}
              </button>
            ))}
          </div>
        </div>
        <div className="set-row">
          <div>
            <div className="sl">{vl(lang, "appInfo")}</div>
            <div className="ss">{vf(lang, "versionBuild", { version: ver ? ver.version : "—", build: ver && ver.build ? ver.build : "—" })}</div>
          </div>
          <span className="chip accent">net8.0-windows</span>
        </div>
      </div>
    </div>
  );
}

/* ---------------- About ---------------- */
function AboutView({ ver, lang }) {
  const standards = [
    { icon: "wifi", name: "DNS-SD / Bonjour", note: lang === "ru" ? "Обнаружение принтеров в сети" : "Network printer discovery", tag: "RFC 6763" },
    { icon: "port", name: "IPP", note: lang === "ru" ? "Приём и статус заданий печати" : "Print submission and job status", tag: "RFC 8011" },
    { icon: "printer", name: "AirPrint", note: lang === "ru" ? "Печать для iPhone, iPad и Mac" : "Printing for iPhone, iPad, and Mac", tag: "_universal._sub" },
    { icon: "printer", name: "IPP Everywhere / Mopria", note: lang === "ru" ? "Печать для Android и driverless-клиентов" : "Printing for Android and driverless clients", tag: "_print._sub" },
  ];
  const tech = [
    { name: ".NET 8", note: "net8.0-windows · служба + приложение" },
    { name: "Kestrel", note: "IPP-сервер на TCP 631" },
    { name: "Makaretu.Dns", note: "managed-mDNS адвертайзер" },
    { name: "Windows.Data.Pdf", note: lang === "ru" ? "рендер PDF → спулер" : "PDF rendering → spooler" },
  ];
  return (
    <div className="page fade">
      <div className="about-hero">
        <span className="about-logo"><img src="appicon.png" alt="" /></span>
        <div>
          <div className="about-name">Air Printer Link</div>
          <div className="about-ver">
            {lang === "ru" ? "Версия" : "Version"} <span className="mono">{ver ? ver.version : "—"}</span>
            <span className="chip accent">{lang === "ru" ? "Сборка" : "Build"} {ver && ver.build ? ver.build : "—"}</span>
          </div>
        </div>
      </div>

      <p className="about-tag" style={{ marginTop: 10, color: "var(--ink)" }}>
        {vl(lang, "aboutSubtitle")}
      </p>
      <p className="about-tag">
        {vl(lang, "aboutBody")}
      </p>

      <div className="section-label">{vl(lang, "info")}</div>
      <div className="card kv-card">
        <div className="kv">
          <div className="kl"><Icon name="info" className="ico" />{vl(lang, "author")}</div>
          <div className="kr">Denis Kulakov</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="shield" className="ico" />{vl(lang, "license")}</div>
          <div className="kr">{vl(lang, "licenseText")}</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="pulse" className="ico" />{vl(lang, "version")}</div>
          <div className="kr mono">{ver ? ver.version : "—"} · {ver && ver.build ? ver.build : "—"}</div>
        </div>
      </div>

      <div className="section-label">{vl(lang, "standards")}</div>
      <div className="card kv-card">
        {standards.map((s) => (
          <div className="kv" key={s.name}>
            <div className="kl">
              <Icon name={s.icon} className="ico" />
              <span>{s.name}<div style={{ fontSize: 11.5, fontWeight: 400, color: "var(--ink-2)", marginTop: 2 }}>{s.note}</div></span>
            </div>
            <div className="kr mono">{s.tag}</div>
          </div>
        ))}
      </div>

      <div className="section-label">{vl(lang, "technologies")}</div>
      <div className="card kv-card">
        {tech.map((tx) => (
          <div className="kv" key={tx.name}>
            <div className="kl"><span className="mono" style={{ color: "var(--ink)", fontWeight: 500 }}>{tx.name}</span></div>
            <div className="kr">{tx.note}</div>
          </div>
        ))}
      </div>

      <div className="section-label">{vl(lang, "legal")}</div>
      <p className="about-tag" style={{ fontSize: 12, color: "var(--ink-3)", lineHeight: 1.65, marginTop: 4 }}>
        {vl(lang, "legalText")}
      </p>

      <div className="about-foot">{vl(lang, "footer")}</div>
    </div>
  );
}

Object.assign(window, { PrintersView, JobsView, StatusView, SettingsView, AboutView });

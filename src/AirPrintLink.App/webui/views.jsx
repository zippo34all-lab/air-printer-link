/* views.jsx — AirPrint Link screens (adapted from the design; live data via window.bridge) */

/* ---------------- helpers ---------------- */
const VIEW_DEFAULT_FORMATS = { pdf: true, urf: true, jpeg: true, png: true };
const pdlFromSettings = (settings) => {
  const f = { ...VIEW_DEFAULT_FORMATS, ...((settings && settings.formats) || {}), urf: true };
  const formats = [];
  if (f.pdf) formats.push("application/pdf");
  formats.push("image/urf");
  if (f.jpeg) formats.push("image/jpeg");
  if (f.png) formats.push("image/png");
  return formats.join(",");
};

const txtRecords = (p, settings) => ([
  ["txtvers", "1"], ["qtotal", "1"], ["rp", p.rp], ["ty", p.shareName || p.name],
  ["note", p.location || "—"], ["pdl", pdlFromSettings(settings)],
  ["URF", "V1.4,CP1,PQ4,RS300-600,SRGB24,W8,DM1,IS1"],
  ["Color", (p.color && p.colorCapable) ? "T" : "F"], ["Duplex", (p.duplex && p.duplexCapable) ? "T" : "F"],
  ["Scan", "F"], ["kind", "document"], ["UUID", p.uuid], ["priority", "50"],
]);

/* ---------------- Printers ---------------- */
function PrintersView({ printers, update, refresh, settings }) {
  return (
    <div className="page fade">
      <div className="page-head head-row">
        <div>
          <h1>Принтеры</h1>
          <p>Выберите принтеры, которые станут доступны для печати с iPhone и iPad по AirPrint через Wi-Fi.</p>
        </div>
        <button className="btn" onClick={refresh}><Icon name="refresh" />Обновить</button>
      </div>

      <div className="stack">
        {printers.length === 0 && (
          <div className="card"><div className="empty">
            <div className="ec"><Icon name="printer" /></div>
            <div style={{ fontWeight: 600, color: "var(--ink)", fontSize: 14 }}>Принтеры не найдены</div>
            <div style={{ marginTop: 4, fontSize: 13 }}>Нажмите «Обновить», чтобы пересканировать систему.</div>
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
                    {p.shared && <span className="chip live">Анонсируется</span>}
                  </div>
                  <div className="printer-sub">
                    <span>{p.driver}</span>
                    <span className="pdot" />
                    <span>{p.shared ? <span className="mono">{p.shareName}</span> : "Не расшарен"}</span>
                  </div>
                </div>
                <Switch checked={p.shared} onChange={(v) => update(p.id, { shared: v, expanded: v })} />
              </div>

              {expanded && (
                <div className="printer-detail">
                  <div className="field-grid">
                    <div className="field">
                      <label>Имя для общего доступа (ty)</label>
                      <input className="txt" value={p.shareName} onChange={(e) => update(p.id, { shareName: e.target.value })} />
                    </div>
                    <div className="field">
                      <label>Расположение (note)</label>
                      <input className="txt" value={p.location} onChange={(e) => update(p.id, { location: e.target.value })} placeholder="Например: Кабинет" />
                    </div>
                  </div>

                  <div className="opts-row">
                    <div className="col">
                      <ToggleRow title="Цветная печать" sub={p.colorCapable ? "Color = T" : "Принтер чёрно-белый"}
                        checked={p.color && p.colorCapable} onChange={(v) => p.colorCapable && update(p.id, { color: v })} />
                    </div>
                    <div className="col">
                      <ToggleRow title="Двусторонняя (Duplex)" sub={p.duplexCapable ? "sides — two-sided" : "Не поддерживается"}
                        checked={p.duplex && p.duplexCapable} onChange={(v) => p.duplexCapable && update(p.id, { duplex: v })} />
                    </div>
                  </div>

                  <details className="txt-box">
                    <summary><Icon name="caret" className="caret" />Записи AirPrint TXT · <span className="mono">_universal._sub._ipp._tcp</span></summary>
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
function JobsView({ jobs }) {
  if (!jobs || jobs.length === 0) {
    return (
      <div className="page fade">
        <div className="page-head"><h1>Задания</h1></div>
        <div className="card"><div className="empty">
          <div className="ec"><Icon name="jobs" /></div>
          <div style={{ fontWeight: 600, color: "var(--ink)", fontSize: 14 }}>Очередь пуста</div>
          <div style={{ marginTop: 4, fontSize: 13 }}>Задания печати с устройств появятся здесь.</div>
        </div></div>
      </div>
    );
  }
  return (
    <div className="page fade">
      <div className="page-head head-row">
        <div>
          <h1>Задания</h1>
          <p>Документы, отправленные на печать с устройств в сети. Состояния: ожидает → обрабатывается → готово.</p>
        </div>
      </div>
      <div className="card">
        {jobs.map((j) => (
          <div key={j.id} className="job">
            <div className="job-ico"><Icon name={j.type === "photo" ? "photo" : "pdf"} /></div>
            <div className="job-meta">
              <div className="job-name">{j.name}</div>
              <div className={"job-sub" + (j.state === "fail" ? " err" : "")}>
                {j.state === "fail" && j.error ? `Ошибка: ${j.error}` : `${j.source} · ${j.printer} · ${j.pages} стр.`}
              </div>
            </div>
            <div className="job-right">
              {j.state === "proc"
                ? <div className="progress"><i style={{ width: j.progress + "%" }} /></div>
                : <Badge kind={j.state}>{{ done: "Готово", pend: "Ожидает", fail: "Ошибка" }[j.state]}</Badge>}
              <div className="job-time">{j.state === "proc" ? `Обработка · ${j.progress}%` : j.time}</div>
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}

/* ---------------- Status ---------------- */
function StatusView({ status, toggleRunning }) {
  const s = status || { running: true, metrics: {}, kestrel: "—", mdnsActive: false, mdnsText: "—", firewall: "", netInterface: "", log: [] };
  const m = s.metrics || { doneToday: 0, active: 0, shared: 0, total: 0 };
  const running = s.running;
  const logClass = (lvl) => lvl === "warning" || lvl === "error" ? "wn" : "ac";

  return (
    <div className="page fade">
      <div className="page-head head-row">
        <div>
          <h1>Статус службы</h1>
          <p>Состояние фоновой службы Air Printer Link, анонса по сети и недавних событий.</p>
        </div>
        <button className={"btn" + (running ? "" : " primary")} onClick={toggleRunning}>
          <Icon name={running ? "stop" : "play"} />{running ? "Остановить" : "Запустить"}
        </button>
      </div>

      <div className="metrics">
        <div className="metric"><div className="mv">{m.doneToday || 0}</div><div className="ml">Напечатано сегодня</div></div>
        <div className="metric"><div className="mv">{m.active || 0}</div><div className="ml">Активных заданий</div></div>
        <div className="metric"><div className="mv">{m.shared || 0} <small>/ {m.total || 0}</small></div><div className="ml">Расшарено принтеров</div></div>
      </div>

      <div className="section-label">Служба</div>
      <div className="card kv-card">
        <div className="kv">
          <div className="kl"><Icon name="pulse" className="ico" />Служба Air Printer Link</div>
          <div className="kr"><span className={"dot " + (running ? "ok" : "err")} />{running ? "Запущена" : "Остановлена"}</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="port" className="ico" />IPP-сервер (Kestrel)</div>
          <div className="kr mono">{s.kestrel}</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="wifi" className="ico" />mDNS / Bonjour</div>
          <div className="kr">{s.mdnsActive && <span className="dot ok" />}{s.mdnsText}</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="globe" className="ico" />Сетевой интерфейс</div>
          <div className="kr mono">{s.netInterface}</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="shield" className="ico" />Брандмауэр Windows</div>
          <div className="kr"><span className="dot ok" />{s.firewall}</div>
        </div>
      </div>

      <div className="section-label">Журнал событий</div>
      <div className="log mono">
        {(!s.log || s.log.length === 0) && <div><span className="ts">—</span> нет событий</div>}
        {(s.log || []).map((l, i) => (
          <div key={i}><span className="ts">{l.time}</span> <span className={logClass(l.level)}>{l.message}</span></div>
        ))}
      </div>
    </div>
  );
}

/* ---------------- Settings ---------------- */
function SettingsView({ settings, setSettings, theme, setTheme, ver }) {
  const formats = [
    { id: "pdf", label: "application/pdf" },
    { id: "urf", label: "image/urf", required: true },
    { id: "jpeg", label: "image/jpeg" },
    { id: "png", label: "image/png" },
  ];
  const fmts = { ...VIEW_DEFAULT_FORMATS, ...(settings.formats || {}), urf: true };
  const toggleFmt = (id) => {
    if (id === "urf") return;
    setSettings((s) => {
      const current = { ...VIEW_DEFAULT_FORMATS, ...(s.formats || {}), urf: true };
      return { ...s, formats: { ...current, [id]: !current[id], urf: true } };
    });
  };

  return (
    <div className="page fade">
      <div className="page-head"><h1>Настройки</h1><p>Параметры службы, сети и приёма документов.</p></div>

      <div className="section-label">Сеть</div>
      <div className="card">
        <div className="set-row">
          <div>
            <div className="sl">IPP-порт</div>
            <div className="ss">Стандартный порт AirPrint — 631. Меняйте только при конфликте (применится после перезапуска службы).</div>
          </div>
          <input className="input-inline" value={settings.port} onChange={(e) => setSettings((s) => ({ ...s, port: e.target.value.replace(/\D/g, "").slice(0, 5) }))} />
        </div>
        <div className="set-row">
          <div>
            <div className="sl">Механизм mDNS</div>
            <div className="ss">Встроенный managed-адвертайзер или системный Apple Bonjour как фолбэк.</div>
          </div>
          <div className="seg">
            {["Managed", "Bonjour"].map((o) => (
              <button key={o} className={settings.mdns === o ? "on" : ""} onClick={() => setSettings((s) => ({ ...s, mdns: o }))}>{o}</button>
            ))}
          </div>
        </div>
      </div>

      <div className="section-label">Приём документов</div>
      <div className="card">
        <div className="fmt-list">
          {formats.map((f) => (
            <button key={f.id} className={"fmt" + (fmts[f.id] ? " on" : "") + (f.required ? " locked" : "")}
              disabled={!!f.required} title={f.required ? "Обязательный формат AirPrint" : ""}
              onClick={() => toggleFmt(f.id)}>
              {fmts[f.id] && <Icon name="check" className="check" />}{f.label}
              {f.required && <span className="fmt-note">AirPrint</span>}
            </button>
          ))}
        </div>
        <div className="set-row" style={{ borderTop: "1px solid var(--line-soft)" }}>
          <div>
            <div className="sl">Целевой DPI растеризации</div>
            <div className="ss">Разрешение, в котором PDF и URF преобразуются в страницы для спулера.</div>
          </div>
          <div className="seg">
            {["150", "300", "600"].map((o) => (
              <button key={o} className={settings.dpi === o ? "on" : ""} onClick={() => setSettings((s) => ({ ...s, dpi: o }))}>{o}</button>
            ))}
          </div>
        </div>
      </div>

      <div className="section-label">Система</div>
      <div className="card">
        <div className="set-row">
          <div>
            <div className="sl">Запускать при входе в Windows</div>
            <div className="ss">Окно Air Printer Link стартует автоматически; служба работает всегда.</div>
          </div>
          <Switch checked={!!settings.autostart} onChange={(v) => setSettings((s) => ({ ...s, autostart: v }))} />
        </div>
        <div className="set-row">
          <div>
            <div className="sl">Внешний вид</div>
            <div className="ss">Светлая или тёмная тема интерфейса.</div>
          </div>
          <div className="seg">
            {[["light", "Светлая"], ["dark", "Тёмная"]].map(([v, l]) => (
              <button key={v} className={theme === v ? "on" : ""} onClick={() => setTheme(v)}>{l}</button>
            ))}
          </div>
        </div>
        <div className="set-row">
          <div>
            <div className="sl">Air Printer Link</div>
            <div className="ss">Версия {ver ? ver.version : "—"} · Сборка {ver && ver.build ? ver.build : "—"} · Открытые стандарты DNS-SD + IPP · Лицензия MIT.</div>
          </div>
          <span className="chip accent">net8.0-windows</span>
        </div>
      </div>
    </div>
  );
}

/* ---------------- About ---------------- */
function AboutView({ ver }) {
  const standards = [
    { icon: "wifi", name: "DNS-SD / Bonjour", note: "Обнаружение принтеров в сети", tag: "RFC 6763" },
    { icon: "port", name: "IPP", note: "Приём и статус заданий печати", tag: "RFC 8011" },
    { icon: "printer", name: "AirPrint", note: "Профиль печати для iPhone и iPad", tag: "_universal._sub" },
  ];
  const tech = [
    { name: ".NET 8", note: "net8.0-windows · служба + приложение" },
    { name: "Kestrel", note: "IPP-сервер на TCP 631" },
    { name: "Makaretu.Dns", note: "managed-mDNS адвертайзер" },
    { name: "Windows.Data.Pdf", note: "рендер PDF → спулер" },
  ];
  return (
    <div className="page fade">
      <div className="about-hero">
        <span className="about-logo"><Icon name="wifi" /></span>
        <div>
          <div className="about-name">Air Printer Link</div>
          <div className="about-ver">
            Версия <span className="mono">{ver ? ver.version : "—"}</span>
            <span className="chip accent">Сборка {ver && ver.build ? ver.build : "—"}</span>
          </div>
        </div>
      </div>

      <p className="about-tag">
        Air Printer Link превращает принтеры, подключённые к этому ПК, в устройства,
        доступные для печати с iPhone и iPad по Wi-Fi через технологию <b>AirPrint</b>.
        Построен полностью на открытых спецификациях — <b>проприетарный код не используется</b>.
      </p>

      <div className="section-label">Сведения</div>
      <div className="card kv-card">
        <div className="kv">
          <div className="kl"><Icon name="info" className="ico" />Автор</div>
          <div className="kr">Denis Kulakov</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="shield" className="ico" />Лицензия</div>
          <div className="kr">MIT License · свободное ПО с открытым кодом</div>
        </div>
        <div className="kv">
          <div className="kl"><Icon name="pulse" className="ico" />Версия / сборка</div>
          <div className="kr mono">{ver ? ver.version : "—"} · {ver && ver.build ? ver.build : "—"}</div>
        </div>
      </div>

      <div className="section-label">Открытые стандарты</div>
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

      <div className="section-label">Технологии</div>
      <div className="card kv-card">
        {tech.map((tx) => (
          <div className="kv" key={tx.name}>
            <div className="kl"><span className="mono" style={{ color: "var(--ink)", fontWeight: 500 }}>{tx.name}</span></div>
            <div className="kr">{tx.note}</div>
          </div>
        ))}
      </div>

      <div className="section-label">Правовая информация</div>
      <p className="about-tag" style={{ fontSize: 12, color: "var(--ink-3)", lineHeight: 1.65, marginTop: 4 }}>
        AirPrint®, iPhone® и iPad® — товарные знаки Apple Inc., зарегистрированные в США и других
        странах. Air Printer Link — независимый проект: он не аффилирован с Apple Inc., не
        спонсируется и не одобрен ею. Название AirPrint используется исключительно для указания
        совместимости с этой технологией. Windows® — товарный знак Microsoft Corporation.
        Программа распространяется «как есть», без каких-либо гарантий, на условиях лицензии MIT.
      </p>

      <div className="about-foot">© 2026 Denis Kulakov · MIT License · Открытые протоколы DNS-SD и IPP.</div>
    </div>
  );
}

Object.assign(window, { PrintersView, JobsView, StatusView, SettingsView, AboutView });

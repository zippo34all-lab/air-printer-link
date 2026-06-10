/* bridge.js — relays UI <-> WinForms host <-> service (named pipe).
   request(method, params) -> Promise(result); on(event, fn) for pushed jobs/status/log;
   win(action) for native window controls (minimize/maximize/close/drag). */
(function () {
  const wv = window.chrome && window.chrome.webview;
  const pending = new Map();
  const listeners = {};
  let nextId = 1;

  function emit(name, data) {
    (listeners[name] || []).forEach(fn => { try { fn(data); } catch (e) { console.error(e); } });
  }

  if (wv) {
    wv.addEventListener('message', e => {
      let msg = e.data;
      if (typeof msg === 'string') { try { msg = JSON.parse(msg); } catch { return; } }
      if (msg.event) { emit(msg.event, msg.data); return; }
      const p = pending.get(msg.id);
      if (p) { pending.delete(msg.id); msg.ok ? p.resolve(msg.result) : p.reject(new Error(msg.error || 'ipc error')); }
    });
  }

  function request(method, params) {
    return new Promise((resolve, reject) => {
      if (!wv) { reject(new Error('host bridge unavailable')); return; }
      const id = nextId++;
      pending.set(id, { resolve, reject });
      wv.postMessage(JSON.stringify({ id, method, params: params ?? null }));
    });
  }

  function on(ev, fn) { (listeners[ev] = listeners[ev] || []).push(fn); }
  function win(action) { if (wv) wv.postMessage(JSON.stringify({ id: 0, method: 'window.' + action, params: null })); }

  window.bridge = { request, on, win };
})();

/* Headroom UI core: bridge, formatters, icons, toasts, and dialogs. */
(function () {
  'use strict';
  var HR = window.HR = window.HR || {};
  var pending = new Map();
  var seq = 0;

  HR.state = {
    snapshot: null, page: 'overview', refreshing: false, firstLoad: true,
    deselectedPlan: new Set(), showAllPlan: false,
    proc: { filter: 'all', search: '', sortKey: 'memory', sortDir: 'desc' },
    drawer: { pid: null, startTicks: 0, summary: null, details: null, loading: false, open: false, ended: false },
    scan: { id: null, path: null, name: null, status: 'idle', stepIndex: 0, progress: 0, message: '', result: null, upload: null, uploadError: null, error: null },
    gameBusy: false, applyBusy: false, windowMax: false
  };

  HR.bridge = {
    init: function () {
      if (!window.chrome || !window.chrome.webview) return;
      window.chrome.webview.addEventListener('message', function (e) {
        var m = e.data;
        if (!m || typeof m !== 'object') return;
        if (m.id && pending.has(m.id)) {
          var p = pending.get(m.id); pending.delete(m.id);
          if (m.ok) p.resolve(m.result);
          else { var err = new Error((m.error && m.error.message) || 'Something went wrong.'); err.code = (m.error && m.error.code) || 'error'; p.reject(err); }
          return;
        }
        if (m.event === 'file.scan' && HR.onFileScan) HR.onFileScan(m.data || {});
        else if (m.event === 'ui.command' && HR.onUiCommand) HR.onUiCommand(m.data || {});
      });
    },
    call: function (method, params) {
      if (!window.chrome || !window.chrome.webview) return Promise.reject(new Error('This interface must run inside the Headroom desktop app.'));
      return new Promise(function (resolve, reject) {
        var id = 'req_' + (++seq);
        pending.set(id, { resolve: resolve, reject: reject });
        window.chrome.webview.postMessage({ id: id, method: method, params: params || {} });
      });
    }
  };
  HR.api = HR.bridge.call;

  /* ---------------- formatters ---------------- */
  var KB = 1024, MB = KB * 1024, GB = MB * 1024;
  HR.fmt = {
    bytes: function (b, digits) {
      b = Number(b) || 0; if (digits === undefined || digits === null) digits = 1;
      if (b >= GB) return (b / GB).toFixed(digits) + ' GB';
      if (b >= MB) return (b >= 100 * MB ? Math.round(b / MB) : (b / MB).toFixed(digits)) + ' MB';
      if (b >= KB) return Math.round(b / KB) + ' KB';
      return Math.max(0, Math.round(b)) + ' B';
    },
    smart: function (b) {
      b = Number(b) || 0;
      if (b >= GB) return { value: (b / GB).toFixed(b >= 10 * GB ? 1 : 1), unit: 'GB' };
      if (b >= MB) return { value: String(Math.round(b / MB)), unit: 'MB' };
      if (b >= KB) return { value: String(Math.round(b / KB)), unit: 'KB' };
      return { value: String(Math.max(0, Math.round(b))), unit: 'B' };
    },
    gb: function (b, digits) { return ((Number(b) || 0) / GB).toFixed(digits === undefined ? 1 : digits); },
    short: function (b, digits) {
      var p = HR.fmt.smart(b); return p.value + ' ' + p.unit;
    },
    num: function (n) { return (Number(n) || 0).toLocaleString('en-US'); },
    percent: function (n, digits) { return (Number(n) || 0).toFixed(digits === undefined ? 1 : digits) + '%'; },
    uptime: function (sec) {
      sec = Math.max(0, Math.floor(sec || 0));
      var d = Math.floor(sec / 86400), h = Math.floor((sec % 86400) / 3600), m = Math.floor((sec % 3600) / 60);
      if (d > 0) return d + 'd ' + h + 'h';
      if (h > 0) return h + 'h ' + m + 'm';
      return m + 'm';
    },
    clock: function (totalSec) {
      totalSec = Math.max(0, Math.floor(totalSec || 0));
      var h = Math.floor(totalSec / 3600), m = Math.floor((totalSec % 3600) / 60), s = totalSec % 60;
      var mm = String(m).padStart(2, '0'), ss = String(s).padStart(2, '0');
      return h > 0 ? h + ':' + mm + ':' + ss : mm + ':' + ss;
    },
    rel: function (ms) {
      if (!ms) return '';
      var diff = Date.now() - ms;
      if (diff < 45000) return 'Just now';
      var m = Math.floor(diff / 60000);
      if (m < 60) return m + ' min ago';
      var h = Math.floor(m / 60);
      if (h < 24) return h + 'h ago';
      var d = Math.floor(h / 24);
      if (d < 7) return d + 'd ago';
      return new Date(ms).toLocaleDateString('en-US', { month: 'short', day: 'numeric' });
    },
    dateTime: function (ms) {
      if (!ms) return 'Unknown';
      try { return new Date(ms).toLocaleString('en-US', { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' }); }
      catch (e) { return ''; }
    },
    fileExt: function (name) {
      var i = (name || '').lastIndexOf('.'); return i > 0 ? name.slice(i + 1).toLowerCase() : '';
    }
  };
  HR.esc = function (s) {
    return String(s === null || s === undefined ? '' : s).replace(/[&<>"']/g, function (c) {
      return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
    });
  };
  HR.icon = function (name, cls) {
    return '<svg class="ic ' + (cls || '') + '" aria-hidden="true"><use href="#i-' + name + '"></use></svg>';
  };
  HR.initials = function (name) {
    var words = String(name || '').replace(/[^\w\s-]/g, ' ').split(/[\s_-]+/).filter(Boolean);
    if (!words.length) return '?';
    if (words.length === 1) return words[0].slice(0, 2).toUpperCase();
    return (words[0][0] + words[1][0]).toUpperCase();
  };
  HR.hash = function (str) {
    var h = 0; str = String(str || '');
    for (var i = 0; i < str.length; i++) { h = ((h << 5) - h) + str.charCodeAt(i); h |= 0; }
    return Math.abs(h);
  };

  /* ---------------- app + game icons ---------------- */
  var APP_ICONS = {
    'chrome.exe': ['globe', '#f2c94c'], 'msedge.exe': ['globe', '#5db4ff'], 'firefox.exe': ['globe', '#ff9a4d'], 'brave.exe': ['globe', '#ff825f'], 'opera.exe': ['globe', '#ff5f70'], 'vivaldi.exe': ['globe', '#ff6e6e'],
    'discord.exe': ['message', '#8f9eff'], 'slack.exe': ['hash', '#e3a6ff'], 'ms-teams.exe': ['users', '#8f9eff'], 'teams.exe': ['users', '#8f9eff'], 'skype.exe': ['phone', '#67c8ff'], 'zoom.exe': ['video', '#72aaff'], 'telegram.exe': ['send', '#5fc9f5'], 'whatsapp.exe': ['message', '#63e38a'], 'signal.exe': ['message', '#7fa4ff'],
    'spotify.exe': ['music', '#6be38a'], 'onedrive.exe': ['cloud', '#63a9ff'], 'dropbox.exe': ['box', '#72aaff'], 'googledrivefs.exe': ['cloud', '#7cdd8a'], 'acrobat.exe': ['file', '#ff8070'], 'acrord32.exe': ['file', '#ff8070'], 'creative cloud.exe': ['cloud', '#ff7f8e'], 'ccxprocess.exe': ['cloud', '#ff7f8e'],
    'steam.exe': ['gamepad', '#7ab5ff'], 'steamwebhelper.exe': ['gamepad', '#7ab5ff'], 'gameoverlayui.exe': ['gamepad', '#7ab5ff'], 'epicgameslauncher.exe': ['gamepad', '#c9d4dc'], 'epicwebhelper.exe': ['gamepad', '#c9d4dc'], 'riotclientservices.exe': ['gamepad', '#ff6b70'], 'riotclientux.exe': ['gamepad', '#ff6b70'], 'leagueclient.exe': ['gamepad', '#ff6b70'], 'leagueclientux.exe': ['gamepad', '#ff6b70'], 'valorant.exe': ['gamepad', '#ff6b70'], 'valorant-win64-shipping.exe': ['gamepad', '#ff6b70'], 'battlenet.exe': ['gamepad', '#5fa8ff'], 'battle.net.exe': ['gamepad', '#5fa8ff'],
    'explorer.exe': ['folder', '#f3c95b'], 'svchost.exe': ['layers', '#8195a0'], 'dwm.exe': ['monitor', '#8fb5ff'], 'audiodg.exe': ['volume', '#b391ff'], 'msmpeng.exe': ['shield', '#6fe3c0'], 'nissrv.exe': ['shield', '#6fe3c0'], 'securityhealthsystray.exe': ['shield', '#6fe3c0'], 'securityhealthservice.exe': ['shield', '#6fe3c0'], 'headroom.exe': ['logo', '#cdf564'], 'msedgewebview2.exe': ['globe', '#6fb7ff'],
    'code.exe': ['code', '#63aaff'], 'powershell.exe': ['terminal', '#7ea6ff'], 'pwsh.exe': ['terminal', '#7ea6ff'], 'cmd.exe': ['terminal', '#a0adb4'], 'windows terminal.exe': ['terminal', '#a0adb4'], 'node.exe': ['code', '#8be28b'], 'explorer': ['folder', '#f3c95b'],
    'nvdisplay.container.exe': ['monitor', '#86e36e'], 'nvdisplay.container': ['monitor', '#86e36e'], 'nvcontainer.exe': ['monitor', '#86e36e'], 'nvsphelper64.exe': ['monitor', '#86e36e'], 'nvidia share.exe': ['monitor', '#86e36e'], 'nvidia web helper.exe': ['globe', '#86e36e'], 'nvidia overlay.exe': ['monitor', '#86e36e'],
    'radeonsoftware.exe': ['monitor', '#ff7b6e'], 'amdrsserv.exe': ['monitor', '#ff7b6e'], 'amdow.exe': ['monitor', '#ff7b6e'], 'atiesrxx.exe': ['cpu', '#ff7b6e'], 'amdpmfservice.exe': ['cpu', '#ff7b6e'],
    'registry': ['database', '#8fa0a9'], 'system': ['cpu', '#8fa0a9'], 'system idle process': ['cpu', '#71828a'], 'memory compression': ['layers', '#8fa0a9'], 'secure system': ['shield', '#8fa0a9'], 'fontdrvhost.exe': ['file', '#8fa0a9'], 'csrss.exe': ['cpu', '#8fa0a9'], 'winlogon.exe': ['lock', '#8fa0a9'], 'wininit.exe': ['power', '#8fa0a9'], 'lsass.exe': ['shield', '#8fa0a9'], 'services.exe': ['settings', '#8fa0a9'], 'runtimebroker.exe': ['box', '#8fa0a9'], 'searchhost.exe': ['search', '#8fa0a9'], 'searchindexer.exe': ['search', '#8fa0a9'], 'sihost.exe': ['layers', '#8fa0a9'], 'ctfmon.exe': ['code', '#8fa0a9'], 'dllhost.exe': ['box', '#8fa0a9'], 'spoolsv.exe': ['file', '#8fa0a9'], 'taskhostw.exe': ['settings', '#8fa0a9']
  };
  HR.CATEGORY_STYLE = {
    optional: { icon: 'box', color: '#8fb3ff' }, suspicious: { icon: 'alert-triangle', color: '#ffbd6b' },
    protected: { icon: 'lock', color: '#9eb0b8' }, game: { icon: 'gamepad', color: '#cdf564' },
    app: { icon: 'box', color: '#7fdcc5' }, background: { icon: 'layers', color: '#94a6ae' }, unknown: { icon: 'eye', color: '#8f9da4' }
  };
  HR.appIcon = function (obj, size) {
    var p = (typeof obj === 'string') ? { name: obj, appKey: obj, displayName: obj } : (obj || {});
    var key = String(p.appKey || p.name || p.displayName || '').toLowerCase();
    var def = APP_ICONS[key];
    var name = p.displayName || p.appName || key || 'Process';
    if (!def) {
      var low = name.toLowerCase();
      if (low.indexOf('nvidia') >= 0 || low.indexOf('nvdisplay') >= 0 || low.indexOf('nvcontainer') >= 0) def = ['monitor', '#86e36e'];
      else if (low.indexOf('radeon') >= 0 || low.indexOf('amd ') === 0) def = ['monitor', '#ff7b6e'];
      else if (low.indexOf('steam') >= 0) def = ['gamepad', '#7ab5ff'];
      else if (low.indexOf('acer') >= 0 || low.indexOf('quickpanel') >= 0 || low.indexOf('killer') >= 0) def = ['monitor', '#65d6c0'];
      else if (low.indexOf('defender') >= 0 || low.indexOf('security') >= 0) def = ['shield', '#6fe3c0'];
      else if (low.indexOf('audio') >= 0 || low.indexOf('realtek') >= 0 || low.indexOf('sound') >= 0) def = ['volume', '#b391ff'];
      else if (p.category === 'game') def = ['gamepad', '#cdf564'];
      else {
        var cs = HR.CATEGORY_STYLE[p.category] || HR.CATEGORY_STYLE.unknown;
        var pal = ['#7fdcc5', '#8fb3ff', '#d6b07a', '#b398f0', '#7fcfe0', '#e39baa', '#a5c77f', '#8fa6b0'];
        def = [cs.icon, pal[HR.hash(key) % pal.length]];
      }
    }
    var cls = size ? (' ' + size) : '';
    return '<span class="app-icon' + cls + '" style="--tc:' + def[1] + '" aria-hidden="true">' + HR.icon(def[0]) + '</span>';
  };
  var GAME_PALETTE = [
    ['#3c5a2a', '#16211b', '#d7ff7f'], ['#25426e', '#111825', '#8dc0ff'], ['#6b3324', '#21130f', '#ffb38e'],
    ['#4a3278', '#181225', '#c7adff'], ['#184d47', '#0d1c1c', '#86edd2'], ['#6b4c20', '#211a0e', '#ffd784'],
    ['#5b2540', '#20101a', '#ffa0c0'], ['#1e4d63', '#0e1b23', '#8fe4ff'], ['#3d4b57', '#141a1f', '#cfdae1']
  ];
  HR.gameCover = function (game, size) {
    var name = (game && game.name) || 'Game';
    var pal = GAME_PALETTE[HR.hash((game && game.id) || name) % GAME_PALETTE.length];
    var url = game && game.artUrl;
    if (url) {
      var accent = game.artAccent ? HR.esc(game.artAccent) : pal[2];
      return '<div class="game-cover has-art ' + (size || 'sm') + '" style="--g1:' + pal[0] + ';--g2:' + pal[1] + ';--art:' + accent + '"><img class="game-cover-art" src="' + HR.esc(url) + '" alt="" aria-hidden="true" draggable="false"></div>';
    }
    return '<div class="game-cover ' + (size || 'sm') + '" style="--g1:' + pal[0] + ';--g2:' + pal[1] + '"><span class="mono">' + HR.esc(HR.initials(name)) + '</span></div>';
  };
  HR.coverColor = function (game) { return GAME_PALETTE[HR.hash((game && game.id) || (game && game.name) || '') % GAME_PALETTE.length][2]; };

  /* ---------------- modal foundation ---------------- */
  var modalStack = [];
  HR.openModal = function (html, opts) {
    opts = opts || {};
    var root = document.getElementById('modal-root');
    var back = document.createElement('div');
    back.className = 'modal-backdrop';
    back.innerHTML = html;
    root.appendChild(back);
    var api = {
      el: back,
      close: function (result) {
        var idx = modalStack.indexOf(api); if (idx >= 0) modalStack.splice(idx, 1);
        back.classList.remove('open');
        setTimeout(function () { if (back.parentNode) back.parentNode.removeChild(back); }, 170);
        if (opts.onClose) opts.onClose(result);
      }
    };
    modalStack.push(api);
    back.addEventListener('mousedown', function (e) { if (e.target === back && opts.dismissable !== false) api.close(); });
    requestAnimationFrame(function () { back.classList.add('open'); });
    return api;
  };
  HR.closeTopModal = function () {
    if (!modalStack.length) return false;
    var top = modalStack[modalStack.length - 1];
    top.close(); return true;
  };
  HR.confirm = function (opts) {
    return new Promise(function (resolve) {
      var tone = opts.tone || 'lime', ic = opts.icon || (tone === 'bad' || tone === 'warn' ? 'alert-triangle' : (tone === 'info' ? 'info' : 'shield-check'));
      var body = '';
      if (opts.bodyHtml) body += opts.bodyHtml;
      if (opts.file) body += '<div class="confirm-file">' + HR.icon('file') + '<div><strong>' + HR.esc(opts.file.name) + '</strong><span>' + HR.esc(opts.file.meta || '') + '</span></div></div>';
      if (opts.points && opts.points.length) body += '<ul class="confirm-points">' + opts.points.map(function (p) { return '<li>' + HR.icon(p.icon || 'check') + '<span>' + HR.esc(p.text) + '</span></li>'; }).join('') + '</ul>';
      if (opts.privacyHtml) body += '<div class="privacy-box">' + HR.icon('info') + '<span>' + opts.privacyHtml + '</span></div>';
      var html = '<div class="modal confirm-modal" role="dialog" aria-modal="true">' +
        '<div class="modal-head"><div class="modal-head-icon ' + tone + '">' + HR.icon(ic) + '</div><div class="modal-title-wrap"><h2 class="modal-title">' + HR.esc(opts.title || 'Are you sure?') + '</h2>' + (opts.subtitle ? '<p class="modal-sub">' + HR.esc(opts.subtitle) + '</p>' : '') + '</div><button class="icon-btn modal-close" data-mc="x" type="button" aria-label="Close">' + HR.icon('x') + '</button></div>' +
        '<div class="modal-body">' + body + '</div>' +
        '<div class="modal-foot"><button class="btn btn-ghost" type="button" data-mc="cancel">' + HR.esc(opts.cancelLabel || 'Cancel') + '</button><button class="btn ' + (tone === 'bad' || tone === 'warn' ? 'btn-danger' : 'btn-primary') + '" type="button" data-mc="ok">' + HR.esc(opts.confirmLabel || 'Continue') + '</button></div></div>';
      var done = false;
      var modal = HR.openModal(html, { dismissable: true, onClose: function () { if (!done) { done = true; resolve(false); } } });
      function finish(v) { if (done) return; done = true; modal.close(); resolve(v); }
      modal.el.querySelector('[data-mc="cancel"]').addEventListener('click', function () { finish(false); });
      modal.el.querySelector('[data-mc="x"]').addEventListener('click', function () { finish(false); });
      var okBtn = modal.el.querySelector('[data-mc="ok"]');
      okBtn.addEventListener('click', function () { finish(true); });
      setTimeout(function () { try { okBtn.focus(); } catch (e) { } }, 40);
    });
  };
  HR.afterNextPaint = function (fn) { requestAnimationFrame(function () { requestAnimationFrame(fn); }); };

  /* ---------------- toast + helpers ---------------- */
  HR.toast = function (msg, tone, ms) {
    tone = tone || 'info'; ms = ms || (tone === 'bad' ? 5600 : 4200);
    var stack = document.getElementById('toasts'); if (!stack) return;
    var ic = tone === 'good' ? 'check' : tone === 'warn' ? 'alert-triangle' : tone === 'bad' ? 'alert-circle' : 'info';
    var el = document.createElement('div');
    el.className = 'toast ' + tone;
    el.innerHTML = '<div class="toast-ic">' + HR.icon(ic) + '</div><div class="toast-msg">' + HR.esc(msg) + '</div><button class="toast-close" type="button" aria-label="Dismiss">' + HR.icon('x') + '</button>';
    stack.appendChild(el);
    var gone = false;
    function remove() { if (gone) return; gone = true; el.classList.add('out'); setTimeout(function () { if (el.parentNode) el.parentNode.removeChild(el); }, 220); }
    el.querySelector('.toast-close').addEventListener('click', remove);
    setTimeout(remove, ms);
  };
  HR.fail = function (err) {
    var msg = err && err.message ? err.message : String(err || 'Something went wrong.');
    HR.toast(msg, 'bad');
  };
  HR.copy = function (text, label) {
    HR.api('app.copy', { text: String(text || '') }).then(function () { HR.toast(label || 'Copied to clipboard', 'good', 2200); }).catch(HR.fail);
  };
  HR.setBusy = function (btn, busy) {
    if (!btn) return;
    if (busy) { btn.classList.add('is-busy'); btn.disabled = true; if (btn.dataset.originalHtml === undefined) btn.dataset.originalHtml = btn.innerHTML; btn.innerHTML = '<span class="spinner"></span>' + (btn.dataset.busyText || 'Working…'); }
    else { btn.classList.remove('is-busy'); btn.disabled = false; if (btn.dataset.originalHtml !== undefined) { btn.innerHTML = btn.dataset.originalHtml; delete btn.dataset.originalHtml; } }
  };
  HR.findProc = function (pid) {
    var s = HR.state.snapshot; if (!s || !s.processes) return null;
    for (var i = 0; i < s.processes.length; i++) if (s.processes[i].pid === pid) return s.processes[i];
    return null;
  };
  HR.findGame = function (id) {
    var s = HR.state.snapshot; if (!s || !s.games) return null;
    for (var i = 0; i < s.games.length; i++) if (s.games[i].id === id) return s.games[i];
    return null;
  };
  HR.selectedGame = function () {
    var s = HR.state.snapshot; if (!s) return null;
    return HR.findGame(s.selectedGameId) || null;
  };
  HR.planSelection = function () {
    var s = HR.state.snapshot; if (!s || !s.plan) return [];
    var out = [];
    s.plan.groups.forEach(function (g) { if (!HR.state.deselectedPlan.has(g.appKey)) out.push(g); });
    return out;
  };
})();

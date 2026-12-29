/* Headroom UI bootstrap, polling, navigation, and window chrome. */
(function () {
  'use strict';
  var HR = window.HR, icon = HR.icon;

  var inflight = null, pollWarned = false, pollTimer = null, hostHidden = false;
  var PAGES = ['overview', 'processes', 'performance', 'startup', 'scanner', 'games'];

  HR.refreshSnapshot = function () {
    if (inflight) return inflight;
    var p = HR.api('app.getSnapshot', {}).then(function (snap) {
      HR.applySnapshot(snap);
      return snap;
    });
    inflight = p;
    p.then(function () { if (inflight === p) inflight = null; }, function () { if (inflight === p) inflight = null; });
    return p;
  };

  function finishBoot() {
    var app = document.getElementById('app'), boot = document.getElementById('boot');
    if (!app) return;
    app.classList.remove('is-loading');
    if (boot) { boot.classList.add('done'); setTimeout(function () { if (boot && boot.parentNode) boot.parentNode.removeChild(boot); }, 560); }
  }

  function bootError(err) {
    var boot = document.getElementById('boot'), msg = document.getElementById('boot-msg');
    if (!boot) return;
    if (msg) msg.textContent = 'Headroom could not read your system. ' + ((err && err.message) || 'Try again.');
    if (!document.getElementById('boot-retry')) {
      var b = document.createElement('button');
      b.id = 'boot-retry'; b.type = 'button'; b.className = 'btn btn-ghost boot-retry';
      b.innerHTML = icon('refresh') + 'Try again';
      b.addEventListener('click', function () {
        b.disabled = true; if (msg) msg.textContent = 'Reading your system…';
        HR.refreshSnapshot().then(function () { if (b.parentNode) b.parentNode.removeChild(b); }).catch(function (e) { b.disabled = false; bootError(e); });
      });
      boot.appendChild(b);
    }
  }

  HR.applySnapshot = function (snap) {
    if (!snap) return;
    HR.state.snapshot = snap;
    var first = HR.state.firstLoad;
    HR.updateOverview(snap);
    if (HR.updatePerformance) HR.updatePerformance(snap);
    if (HR.state.page === 'processes') HR.updateProcesses(snap, false);
    if (HR.updateStartup) HR.updateStartup(snap, false);
    HR.onSnapshotForDrawer(snap);
    HR.updateGames(snap);
    HR.updateScannerHistory(snap);
    if (first) {
      HR.state.firstLoad = false;
      HR.afterNextPaint(finishBoot);
    }
  };

  HR.navigate = function (page) {
    if (PAGES.indexOf(page) < 0) page = 'overview';
    if (HR.state.drawer.open) HR.closeDrawer();
    HR.state.page = page;
    var pages = document.querySelectorAll('.page');
    for (var i = 0; i < pages.length; i++) pages[i].classList.toggle('active', pages[i].dataset.page === page);
    var navs = document.querySelectorAll('.nav-item[data-page]');
    for (var j = 0; j < navs.length; j++) {
      var on = navs[j].dataset.page === page;
      navs[j].classList.toggle('active', on);
      if (on) navs[j].setAttribute('aria-current', 'page'); else navs[j].removeAttribute('aria-current');
    }
    var titles = { overview: 'Overview', processes: 'Processes', performance: 'Performance', startup: 'Startup & security', scanner: 'File Scanner', games: 'Games' };
    document.title = 'Headroom · ' + titles[page];
    var pg = document.getElementById('page-' + page);
    if (pg) pg.scrollTop = 0;
    if (page === 'processes' && HR.state.snapshot) HR.updateProcesses(HR.state.snapshot, true);
    if (page === 'performance' && HR.onPerformanceShown) HR.onPerformanceShown();
    if (page === 'startup' && HR.state.snapshot && HR.updateStartup) HR.updateStartup(HR.state.snapshot, true);
  };

  HR.onUiCommand = function (data) {
    if (!data) return;
    if (data.command === 'hostHidden') { hostHidden = true; return; }
    if (data.command === 'hostShown') { hostHidden = false; poll(); return; }
    if (data.command === 'profileChanged') {
      HR.state.tempScan = null;
      HR.state.tempNote = null;
      HR.refreshSnapshot().then(function () {
        var p = HR.state.snapshot && HR.state.snapshot.profile;
        HR.toast('Switched to ' + (p ? p.name : 'new') + ' profile.', 'good', 2800);
        if (HR.state.page === 'performance' && HR.loadTempScan) HR.loadTempScan(true);
      }).catch(function () { });
      return;
    }
    if (data.command === 'restoreSession') {
      if (HR.state.snapshot && HR.state.snapshot.session) HR.restoreSession();
      else HR.toast('There are no parked apps to restore.', 'info');
    }
  };

  /* ---------------- window chrome ---------------- */
  function setMaxIcon(maxed) {
    HR.state.windowMax = !!maxed;
    var b = document.getElementById('win-max'); if (!b) return;
    b.innerHTML = icon(maxed ? 'restore' : 'maximize');
    b.setAttribute('aria-label', maxed ? 'Restore window' : 'Maximize window');
    b.title = maxed ? 'Restore' : 'Maximize';
    document.getElementById('app').classList.toggle('is-maximized', !!maxed);
  }
  function toggleMax() { HR.api('window.toggleMaximize', {}).then(function (r) { setMaxIcon(r && r.maximized); }).catch(function () { }); }

  function bindWindow() {
    var min = document.getElementById('win-min'), max = document.getElementById('win-max'), close = document.getElementById('win-close');
    min.title = 'Minimize'; close.title = 'Close';
    setMaxIcon(false);
    min.addEventListener('click', function () { HR.api('window.minimize', {}).catch(function () { }); });
    max.addEventListener('click', toggleMax);
    close.addEventListener('click', function () { HR.api('window.close', {}).catch(function () { }); });
    HR.api('window.state', {}).then(function (r) { if (r) setMaxIcon(r.maximized); }).catch(function () { });

    var drag = document.getElementById('title-drag');
    drag.addEventListener('mousedown', function (e) { if (e.button === 0) HR.api('window.beginDrag', {}).catch(function () { }); });
    document.getElementById('titlebar').addEventListener('dblclick', function (e) {
      if (e.target.closest('button, .win-controls')) return;
      toggleMax();
    });
    var handles = document.querySelectorAll('.resize-handle[data-edge]');
    for (var i = 0; i < handles.length; i++) {
      (function (h) {
        h.addEventListener('mousedown', function (e) { if (e.button === 0) { e.preventDefault(); HR.api('window.beginResize', { edge: h.dataset.edge }).catch(function () { }); } });
      })(handles[i]);
    }
  }

  /* ---------------- static chrome + keys ---------------- */
  function bindChrome() {
    var navs = document.querySelectorAll('.nav-item[data-page]');
    for (var i = 0; i < navs.length; i++) {
      (function (n) { n.addEventListener('click', function () { HR.navigate(n.dataset.page); }); })(navs[i]);
    }
    document.getElementById('nav-settings').addEventListener('click', HR.openSettings);

    document.addEventListener('keydown', function (e) {
      if (e.key === 'Escape') {
        if (document.querySelector('.modal-backdrop')) { e.preventDefault(); HR.closeTopModal(); }
        return;
      }
      if ((e.ctrlKey || e.metaKey) && !e.shiftKey && !e.altKey) {
        var n = Number(e.key);
        if (n >= 1 && n <= PAGES.length && String(e.key).length === 1) {
          var tag = (document.activeElement && document.activeElement.tagName || '').toLowerCase();
          if (tag === 'input' || tag === 'textarea') return;
          e.preventDefault(); HR.navigate(PAGES[n - 1]);
        }
      }
    });
    document.addEventListener('visibilitychange', function () { if (!document.hidden && !hostHidden) poll(); });
    window.addEventListener('focus', function () { if (!hostHidden && !document.hidden) poll(); });
  }

  function poll() {
    if (HR.state.applyBusy) return;
    // No background snapshots while hidden in the tray or minimized. They cost CPU during play.
    if (hostHidden || document.hidden) return;
    HR.refreshSnapshot().then(function () {
      if (pollWarned) { pollWarned = false; HR.toast('Headroom is connected again.', 'good', 2400); }
    }).catch(function () {
      if (!pollWarned && HR.state.snapshot) { pollWarned = true; HR.toast('Headroom lost contact with its local service. Retrying…', 'bad', 4200); }
    });
  }

  function init() {
    HR.bridge.init();
    HR.bindOverview();
    if (HR.bindPerformance) HR.bindPerformance();
    HR.bindProcesses();
    if (HR.bindStartup) HR.bindStartup();
    HR.bindDrawer();
    HR.bindScanner();
    HR.bindGames();
    bindChrome();
    bindWindow();
    HR.renderScannerMain();
    HR.refreshSnapshot().then(function () {
      pollTimer = setInterval(poll, 2200);
    }).catch(bootError);
  }

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', init);
  else init();
})();

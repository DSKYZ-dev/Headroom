/* Processes page. */
(function () {
  'use strict';
  var HR = window.HR, fmt = HR.fmt, esc = HR.esc, icon = HR.icon;

  var TABS = [
    { key: 'all', label: 'All' }, { key: 'park', label: 'Can park' }, { key: 'review', label: 'Needs review' },
    { key: 'apps', label: 'Apps' }, { key: 'background', label: 'Background' }, { key: 'protected', label: 'Protected' }
  ];

  function matchesFilter(p, f) {
    if (f === 'park') return p.recommendation === 'park';
    if (f === 'review') return p.isSuspicious;
    if (f === 'apps') return p.category === 'app';
    if (f === 'background') return p.category === 'background' || p.category === 'unknown';
    if (f === 'protected') return p.category === 'protected' || p.category === 'game';
    return true;
  }
  function countFor(snap, f) {
    var n = 0; snap.processes.forEach(function (p) { if (matchesFilter(p, f)) n++; }); return n;
  }

  function trustClass(p) {
    var s = p.signatureState;
    if (s === 'valid' || s === 'signed' || s === 'system') return 'good';
    if (s === 'invalid') return 'bad';
    return 'muted';
  }
  function trustIcon(p) {
    var s = p.signatureState;
    if (s === 'invalid') return 'shield-alert';
    if (s === 'valid' || s === 'signed' || s === 'system') return 'shield-check';
    return 'shield';
  }
  function subLine(p) {
    var extra = p.signer || p.company;
    if (!extra) extra = p.path ? (p.category === 'suspicious' ? 'No verified publisher' : 'Publisher unknown') : 'System process';
    return p.name + ' · ' + extra;
  }
  function actionFor(p) {
    if (p.recommendation === 'park') return '<button class="row-park" type="button" data-park="' + esc(p.appKey) + '" title="Park all running ' + esc(p.appName) + ' processes">' + icon('pause', 'fill') + 'Park</button>';
    if (p.recommendation === 'review') return '<button class="row-review" type="button" data-review="1">Review</button>';
    if (p.alwaysKeep) return '<span class="row-kept">' + icon('lock') + 'Always kept</span>';
    if (p.isProtected) return '<span class="row-kept">' + icon('lock') + 'Kept</span>';
    return '<span class="row-dash">—</span>';
  }

  HR.updateProcesses = function (snap, resetScroll) {
    if (!snap) return;
    var st = HR.state.proc, sum = snap.summary;
    var parkableBytes = snap.plan.groups.reduce(function (a, g) { return a + g.memoryBytes; }, 0);
    document.getElementById('proc-stats').innerHTML =
      '<div class="stat-card"><div class="stat-ic">' + icon('processes') + '</div><div class="stat-info"><div class="stat-value">' + sum.total + '</div><div class="stat-label">Processes running</div></div></div>' +
      '<div class="stat-card"><div class="stat-ic lime">' + icon('pause', 'fill') + '</div><div class="stat-info"><div class="stat-value">' + sum.parkableProcesses + '<small>' + fmt.short(parkableBytes) + ' safe to park</small></div><div class="stat-label">Can be parked</div></div></div>' +
      '<div class="stat-card"><div class="stat-ic amber">' + icon('eye') + '</div><div class="stat-info"><div class="stat-value">' + sum.review + '<small>' + (sum.review === 1 ? 'needs review' : 'need review') + '</small></div><div class="stat-label">Unusual traits</div></div></div>' +
      '<div class="stat-card"><div class="stat-ic grey">' + icon('lock') + '</div><div class="stat-info"><div class="stat-value">' + (sum.protected + sum.games) + '<small>always kept</small></div><div class="stat-label">Protected processes</div></div></div>';

    document.getElementById('proc-tabs').innerHTML = TABS.map(function (t) {
      return '<button class="filter-tab' + (st.filter === t.key ? ' active' : '') + '" type="button" role="tab" data-filter="' + t.key + '">' + t.label + ' <em>' + countFor(snap, t.key) + '</em></button>';
    }).join('');

    var cols = [
      { key: 'name', label: 'Process', cls: '' }, { key: 'memory', label: 'Memory', cls: 'right' }, { key: 'cpu', label: 'CPU', cls: 'right' },
      { key: 'type', label: 'Type', cls: '', nosort: true }, { key: 'trust', label: 'Signature', cls: '', nosort: true }, { key: 'action', label: 'Action', cls: 'right', nosort: true }
    ];
    document.getElementById('proc-head').innerHTML = cols.map(function (c) {
      var sorted = st.sortKey === c.key;
      var inv = 'ph ' + c.cls + (c.nosort ? '' : ' sortable') + (sorted ? ' sorted' : '');
      if (c.nosort) return '<span class="' + inv + '">' + c.label + '</span>';
      return '<button class="' + inv + '" type="button" data-sort="' + c.key + '">' + c.label + (sorted ? '<span class="sort-ind">' + (st.sortDir === 'desc' ? '▼' : '▲') + '</span>' : '') + '</button>';
    }).join('');
    // Column count changes at narrow widths; mark columns so CSS can hide the matching cells.
    var head = document.getElementById('proc-head').children;
    if (head[4]) head[4].classList.add('trust');

    var q = (st.search || '').trim().toLowerCase();
    var list = snap.processes.filter(function (p) {
      if (!matchesFilter(p, st.filter)) return false;
      if (!q) return true;
      return (p.displayName + ' ' + p.name + ' ' + p.path + ' ' + p.signer + ' ' + p.company + ' ' + p.reason + ' ' + p.categoryLabel).toLowerCase().indexOf(q) >= 0;
    });
    var dir = st.sortDir === 'asc' ? 1 : -1;
    list.sort(function (a, b) {
      if (st.sortKey === 'name') return a.displayName.localeCompare(b.displayName) * dir;
      if (st.sortKey === 'cpu') return ((a.cpuPercent || 0) - (b.cpuPercent || 0)) * dir || ((b.memoryBytes || 0) - (a.memoryBytes || 0));
      return ((a.memoryBytes || 0) - (b.memoryBytes || 0)) * dir;
    });

    var scroll = document.getElementById('proc-scroll');
    var oldTop = resetScroll ? 0 : scroll.scrollTop;
    var rowsEl = document.getElementById('proc-rows');
    if (!list.length) {
      rowsEl.innerHTML = '<div class="table-empty"><div class="te-ic">' + icon('search') + '</div><strong>No processes match</strong><p>Try another search or clear the filters.</p><button class="btn btn-ghost btn-sm" type="button" data-proc-reset="1">Clear filters</button></div>';
    } else {
      rowsEl.innerHTML = list.map(function (p) {
        var tc = trustClass(p), cpu = Number(p.cpuPercent) || 0;
        return '<div class="proc-row" role="button" tabindex="0" data-pid="' + p.pid + '" data-start="' + (p.startTicks || 0) + '" aria-label="' + esc(p.displayName + ', ' + p.categoryLabel) + '">' +
          '<div class="proc-cell-name">' + HR.appIcon(p, 'md') + '<div class="proc-name-wrap"><div class="proc-name">' + esc(p.displayName) + (p.startsWithWindows ? '<span class="tag-win">Startup</span>' : '') + '</div><div class="proc-sub">' + esc(subLine(p)) + '</div></div></div>' +
          '<div class="proc-mem">' + fmt.bytes(p.memoryBytes, 1) + '</div>' +
          '<div class="proc-cpu' + (cpu >= 15 ? ' hot' : '') + '">' + (cpu >= 10 ? Math.round(cpu) : cpu.toFixed(1)) + '%</div>' +
          '<div class="proc-type"><span class="badge ' + esc(p.category === 'suspicious' ? 'suspicious' : p.category) + '"><i class="bdot"></i>' + esc(p.categoryLabel) + '</span></div>' +
          '<div class="proc-trust ' + tc + '">' + icon(trustIcon(p)) + '<span>' + esc(p.trustLabel) + '</span></div>' +
          '<div class="proc-action">' + actionFor(p) + '</div></div>';
      }).join('');
    }
    scroll.scrollTop = oldTop;
    var scanEv = (snap.activity || []).find(function (e) { return e.type === 'scan'; });
    document.getElementById('proc-stamp').textContent = scanEv ? 'Last scan ' + fmt.rel(scanEv.timestampMs).toLowerCase() : '';
  };

  HR.parkApp = function (appKey, btn) {
    if (HR.state.applyBusy) return;
    HR.state.applyBusy = true;
    if (btn) HR.setBusy(btn, true);
    HR.api('session.park', { appKeys: [appKey], gameId: HR.state.snapshot ? HR.state.snapshot.selectedGameId : '' }).then(function (res) {
      var names = '';
      if (res.session && res.session.parked) names = res.session.parked.map(function (a) { return a.name; }).join(', ');
      if (res.failed && res.failed.length) HR.toast('Parked ' + (names || 'the app') + ', but some processes stayed open. ' + res.failed.join(' '), 'warn', 7000);
      else HR.toast('Parked ' + (names || 'the app') + '. Freed about ' + fmt.bytes(res.freedBytes, 1) + '. Restore from Overview when you finish.', 'good');
      return HR.refreshSnapshot(true);
    }).catch(function (e) { HR.fail(e); if (btn) HR.setBusy(btn, false); }).then(function () { HR.state.applyBusy = false; });
  };

  HR.runSafetyScan = function (btn) {
    if (HR.state.applyBusy) return;
    HR.state.applyBusy = true;
    btn = btn || document.getElementById('btn-rescan');
    HR.setBusy(btn, true); btn.dataset.busyText = 'Scanning…';
    HR.api('scan.run', {}).then(function (snap) {
      HR.state.deselectedPlan = new Set(); HR.state.showAllPlan = false;
      HR.applySnapshot(snap);
      var sm = snap.summary, r = sm.review + (sm.startupReview || 0);
      HR.toast('Safety scan complete. ' + sm.total + ' processes, ' + (sm.startupCount || 0) + ' startup items, and ' + (sm.taskCount || 0) + ' scheduled tasks checked. ' + (r > 0 ? (r === 1 ? '1 needs review.' : r + ' need review.') : 'No red flags.'), r > 0 ? 'warn' : 'good', 5200);
    }).catch(HR.fail).then(function () { HR.state.applyBusy = false; HR.setBusy(btn, false); });
  };

  function resetFilters() {
    HR.state.proc.filter = 'all'; HR.state.proc.search = ''; HR.state.proc.sortKey = 'memory'; HR.state.proc.sortDir = 'desc';
    document.getElementById('proc-search').value = '';
    HR.updateProcesses(HR.state.snapshot, true);
  }

  HR.bindProcesses = function () {
    var root = document.getElementById('page-processes');
    root.addEventListener('click', function (e) {
      var reset = e.target.closest('[data-proc-reset]');
      if (reset) { resetFilters(); return; }
      var tab = e.target.closest('.filter-tab');
      if (tab) { HR.state.proc.filter = tab.dataset.filter; HR.updateProcesses(HR.state.snapshot, true); return; }
      var sort = e.target.closest('[data-sort]');
      if (sort) {
        var k = sort.dataset.sort, st = HR.state.proc;
        if (st.sortKey === k) st.sortDir = st.sortDir === 'desc' ? 'asc' : 'desc'; else { st.sortKey = k; st.sortDir = k === 'name' ? 'asc' : 'desc'; }
        HR.updateProcesses(HR.state.snapshot, true); return;
      }
      var park = e.target.closest('[data-park]');
      if (park) { e.stopPropagation(); HR.parkApp(park.dataset.park, park); return; }
      var row = e.target.closest('.proc-row');
      if (row) { HR.openDrawer(Number(row.dataset.pid), Number(row.dataset.start || 0)); }
    });
    root.addEventListener('keydown', function (e) {
      if (e.key !== 'Enter' && e.key !== ' ') return;
      if (e.target.closest('button, input')) return;
      var row = e.target.closest('.proc-row');
      if (row) { e.preventDefault(); HR.openDrawer(Number(row.dataset.pid), Number(row.dataset.start || 0)); }
    });
    var search = document.getElementById('proc-search');
    search.addEventListener('input', function () { HR.state.proc.search = search.value; HR.updateProcesses(HR.state.snapshot, true); });
    search.addEventListener('keydown', function (e) { if (e.key === 'Escape') { search.value = ''; HR.state.proc.search = ''; HR.updateProcesses(HR.state.snapshot, true); search.blur(); } });
    document.getElementById('btn-rescan').addEventListener('click', function () { HR.runSafetyScan(this); });
    document.addEventListener('keydown', function (e) {
      if (e.key !== '/' || e.ctrlKey || e.metaKey || e.altKey) return;
      var tag = (document.activeElement && document.activeElement.tagName || '').toLowerCase();
      if (tag === 'input' || tag === 'textarea' || tag === 'select') return;
      if (document.querySelector('.modal-backdrop') || document.querySelector('.drawer.open')) return;
      if (HR.state.page === 'startup') { var ss = document.getElementById('startup-search'); if (ss) { e.preventDefault(); ss.focus(); ss.select(); } return; }
      if (HR.state.page !== 'processes') HR.navigate('processes');
      e.preventDefault(); setTimeout(function () { search.focus(); search.select(); }, 30);
    });
  };
})();

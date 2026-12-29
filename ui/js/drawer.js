/* Process details drawer. */
(function () {
  'use strict';
  var HR = window.HR, fmt = HR.fmt, esc = HR.esc, icon = HR.icon;

  function d() { return HR.state.drawer; }

  function badges(p) {
    var catCls = p.category === 'suspicious' ? 'warn' : p.category;
    var h = '<span class="badge ' + esc(catCls) + '"><i class="bdot"></i>' + esc(p.categoryLabel) + '</span>';
    var ts = p.signatureState;
    var trustCls = ts === 'invalid' ? 'bad' : (ts === 'valid' || ts === 'signed' || ts === 'system' ? 'good' : 'neutral');
    h += '<span class="badge ' + trustCls + '">' + icon(trustCls === 'bad' ? 'shield-alert' : (trustCls === 'good' ? 'shield-check' : 'shield')) + esc(p.trustLabel || 'Unknown') + '</span>';
    if (p.alwaysKeep) h += '<span class="badge neutral">' + icon('lock') + 'Always kept</span>';
    if (p.startsWithWindows) h += '<span class="badge info" style="background:rgba(132,174,255,.09);color:#a9c6ff;border-color:rgba(132,174,255,.18)">' + icon('power') + 'Starts with Windows</span>';
    return h;
  }

  function callout(p) {
    var tone, title, ic, list;
    if (p.category === 'optional') { tone = 'lime'; title = p.alwaysKeep ? 'Kept by your rule' : 'Safe to park'; ic = 'shield-check'; }
    else if (p.isSuspicious) { tone = 'warn'; title = 'Why Headroom flagged it'; ic = 'alert-triangle'; }
    else if (p.category === 'game') { tone = 'lime'; title = 'Active game'; ic = 'gamepad'; }
    else if (p.isProtected) { tone = 'neutral'; title = 'Protected process'; ic = 'lock'; }
    else { tone = 'neutral'; title = 'About this process'; ic = 'info'; }
    list = [];
    if (p.isSuspicious) { (p.signals || []).forEach(function (s) { list.push(s); }); list.push('These traits can have normal causes too. This is not proof of a virus. Scan the file before you remove it.'); }
    else {
      (p.protectedReasons || []).forEach(function (s) { list.push(s); });
      (p.reasons || []).forEach(function (s) { list.push(s); });
      if (!list.length && p.reason) list.push(p.reason);
    }
    return '<div class="callout tone-' + tone + '"><div class="callout-title">' + icon(ic) + esc(title) + '</div>' +
      '<div style="font-size:12px;color:#dbe3df;line-height:1.5;margin-top:5px">' + esc(p.reason || '') + '</div>' +
      (list.length ? '<ul class="callout-list' + (p.isSuspicious ? ' warn' : '') + '">' + list.map(function (s) { return '<li>' + esc(s) + '</li>'; }).join('') + '</ul>' : '') + '</div>';
  }

  function detailValue(det, key) { return det && det[key] !== undefined && det[key] !== null ? det[key] : ''; }

  function detailsHtml(p) {
    var st = d(), det = st.details;
    var verifying = st.loading && !det;
    var sigMsg = det ? det.signatureMessage : (verifying ? 'Checking the signature…' : (p.trustLabel || 'Unknown'));
    var sigState = det ? det.signatureState : p.signatureState;
    var sigCls = sigState === 'invalid' ? 'bad' : ((sigState === 'valid' || sigState === 'signed' || sigState === 'system') ? 'good' : (sigState === 'unknown' ? 'muted' : 'warn'));
    var path = p.path || '';
    var pathHtml = path
      ? '<div class="path-inline"><span>' + esc(path) + '</span><button class="mini-link" type="button" data-drawer-action="copy-path" title="Copy path">' + icon('copy') + '</button><button class="mini-link" type="button" data-drawer-action="open-location" title="Show in File Explorer">' + icon('folder') + '</button></div>'
      : '<span class="kv-val muted">Windows does not let Headroom read this path.</span>';
    var cmd = verifying ? 'Loading command line…' : (det ? (det.commandLine || 'Not available. Windows limits access to this process.') : (p.commandLine || 'Not available.'));
    var started = det && det.startTimeMs ? fmt.dateTime(det.startTimeMs) : (p.startKnown && p.startTicks ? fmt.dateTime(new Date((p.startTicks - 621355968000000000) / 10000).getTime()) : '—');
    var publisher = det && (det.signer || det.company) ? (det.signer || det.company) : (p.signer || p.company || 'No verified publisher');
    return '<div class="drawer-section-label">Details</div>' +
      '<div class="kv-list">' +
      '<div class="kv-row"><div class="kv-key">Publisher</div><div class="kv-val">' + esc(publisher) + '</div></div>' +
      '<div class="kv-row"><div class="kv-key">Signature</div><div class="kv-val ' + sigCls + '">' + esc(sigMsg) + '</div></div>' +
      '<div class="kv-row"><div class="kv-key">File</div><div class="kv-val">' + pathHtml + '</div></div>' +
      '<div class="kv-row"><div class="kv-key">Started</div><div class="kv-val">' + esc(started) + '</div></div>' +
      (detailValue(det, 'fileVersion') ? '<div class="kv-row"><div class="kv-key">Version</div><div class="kv-val mono">' + esc(det.fileVersion) + '</div></div>' : '') +
      '<div class="kv-row"><div class="kv-key">Process ID</div><div class="kv-val mono">' + p.pid + (p.parentName ? ' · parent: ' + esc(p.parentName) : '') + '</div></div>' +
      '</div>' +
      '<div class="drawer-section-label" style="margin-top:13px">Command line</div>' +
      '<div class="cmdline">' + esc(cmd) + '</div>';
  }

  function footerHtml(p) {
    var st = d(), det = st.details, path = p.path || '', canFolder = !!path;
    if (p.category === 'optional') {
      var keep = !!p.alwaysKeep;
      var h = '<div class="drawer-keep-row"><div><span>Always keep ' + esc(p.displayName) + '</span><small>Never suggest parking this app.</small></div><label class="switch"><input type="checkbox" data-drawer-keep="' + esc(p.name) + '"' + (keep ? ' checked' : '') + '><span></span></label></div><div class="drawer-actions">';
      if (!keep) h += '<button class="btn btn-primary" type="button" data-drawer-action="park">' + icon('pause', 'fill') + 'Park until later</button>';
      if (canFolder) h += '<button class="btn btn-ghost btn-icon-only" type="button" data-drawer-action="open-location" title="Show in File Explorer">' + icon('folder') + '</button>';
      h += '</div>';
      if (keep) h += '<div class="drawer-note protected">' + icon('lock') + '<span>This app stays open in your plans. Turn this off to park it again.</span></div>';
      return h;
    }
    if (p.isSuspicious) {
      return '<div class="drawer-actions">' +
        '<button class="btn btn-soft" type="button" data-drawer-action="scan"' + (path ? '' : ' disabled title="Path unavailable"') + '>' + icon('shield') + 'Scan this file</button>' +
        (canFolder ? '<button class="btn btn-ghost btn-icon-only" type="button" data-drawer-action="open-location" title="Show in File Explorer">' + icon('folder') + '</button>' : '') +
        '<button class="btn btn-danger" type="button" data-drawer-action="end">' + icon('stop', 'fill') + 'End task</button></div>' +
        '<div class="drawer-note">' + icon('info') + '<span>Ending a task stops the process now. It does not delete the file. Scan it first if you are unsure.</span></div>';
    }
    if (p.isProtected || p.category === 'game') {
      var note = p.category === 'game' ? 'This is part of your active game. Headroom will not close it.' : 'Headroom will not close this process. ' + (p.reason || 'Windows needs it.');
      return '<div class="drawer-note protected">' + icon('lock') + '<span>' + esc(note) + '</span></div><div class="drawer-actions">' +
        (path ? '<button class="btn btn-ghost" type="button" data-drawer-action="scan">' + icon('shield') + 'Scan file</button>' : '') +
        (canFolder ? '<button class="btn btn-ghost btn-icon-only" type="button" data-drawer-action="open-location" title="Show in File Explorer">' + icon('folder') + '</button>' : '') + '</div>';
    }
    var acts = '<div class="drawer-actions">' +
      (path ? '<button class="btn btn-ghost" type="button" data-drawer-action="scan">' + icon('shield') + 'Scan file</button>' : '') +
      (canFolder ? '<button class="btn btn-ghost btn-icon-only" type="button" data-drawer-action="open-location" title="Show in File Explorer">' + icon('folder') + '</button>' : '') +
      (p.canEnd ? '<button class="btn btn-danger" type="button" data-drawer-action="end">' + icon('stop', 'fill') + 'End task</button>' : '') + '</div>';
    if (p.canEnd) acts += '<div class="drawer-note">' + icon('info') + '<span>Ending a task closes the app now and can lose unsaved work.</span></div>';
    return acts;
  }

  function drawerHtml() {
    var st = d(), p = st.summary;
    if (!p) return '';
    if (st.ended) {
      return '<div class="drawer-head"><div class="drawer-head-info"><div class="drawer-title">Process ended</div><div class="drawer-sub">PID ' + st.pid + '</div></div><button class="icon-btn drawer-close" type="button" data-drawer-close="1" aria-label="Close">' + icon('x') + '</button></div>' +
        '<div class="drawer-ended">' + icon('check') + '<strong>This process is no longer running</strong><p>It may have closed on its own or been ended. Pick another process to inspect.</p></div>';
    }
    var cpu = Number(p.cpuPercent) || 0;
    return '<div class="drawer-head">' + HR.appIcon(p, 'lg') +
      '<div class="drawer-head-info"><div class="drawer-title">' + esc(p.displayName) + '</div><div class="drawer-sub"><span class="mono">' + esc(p.name) + '</span><span>·</span><span>PID ' + p.pid + '</span></div></div>' +
      '<button class="icon-btn drawer-close" type="button" data-drawer-close="1" aria-label="Close">' + icon('x') + '</button></div>' +
      '<div class="drawer-body"><div class="drawer-badges">' + badges(p) + '</div>' + callout(p) +
      '<div class="stat-grid"><div class="stat-box"><span>Memory</span><strong>' + fmt.bytes(p.memoryBytes, 1) + '</strong></div><div class="stat-box"><span>CPU</span><strong>' + (cpu >= 10 ? Math.round(cpu) : cpu.toFixed(1)) + '%</strong></div><div class="stat-box"><span>Parent</span><strong>' + esc(p.parentName || '—') + '</strong></div></div>' +
      detailsHtml(p) +
      (st.loading && !st.details ? '<div class="detail-loading"><span class="spinner"></span>Reading file signature and command line…</div>' : '') +
      '</div><div class="drawer-foot">' + footerHtml(p) + '</div>';
  }

  function renderDrawer() {
    var aside = document.getElementById('proc-drawer'); if (!aside) return;
    aside.innerHTML = drawerHtml();
  }

  HR.closeDrawer = function () {
    var root = document.getElementById('drawer-root');
    var back = root.querySelector('.drawer-backdrop'), aside = root.querySelector('.drawer');
    d().open = false;
    if (back) back.classList.remove('open'); if (aside) aside.classList.remove('open');
    setTimeout(function () { if (!d().open) root.innerHTML = ''; }, 280);
  };

  HR.openDrawer = function (pid, startTicks) {
    var snap = HR.state.snapshot; if (!snap) return;
    var p = snap.processes.find(function (x) { return x.pid === pid; });
    if (!p) { HR.toast('That process already ended.', 'warn'); return; }
    var st = d();
    st.pid = pid; st.startTicks = startTicks || p.startTicks || 0; st.summary = p; st.details = null; st.loading = true; st.ended = false;
    var root = document.getElementById('drawer-root');
    var wasOpen = st.open;
    st.open = true;
    if (!wasOpen || !root.querySelector('.drawer')) root.innerHTML = '<div class="drawer-backdrop" data-drawer-close="1"></div><aside class="drawer" id="proc-drawer" role="dialog" aria-modal="true" aria-label="Process details"></aside>';
    renderDrawer();
    if (!wasOpen) requestAnimationFrame(function () { requestAnimationFrame(function () { var b = root.querySelector('.drawer-backdrop'), a = root.querySelector('.drawer'); if (b) b.classList.add('open'); if (a) a.classList.add('open'); }); });
    HR.api('process.details', { pid: pid, startTicks: st.startTicks }).then(function (det) {
      if (!d().open || d().pid !== pid || d().startTicks !== st.startTicks) return;
      if (!det || !det.found) { d().ended = true; d().loading = false; renderDrawer(); return; }
      d().details = det; d().loading = false;
      // Merge freshly checked signature info into the summary so the footer/badges agree.
      d().summary = Object.assign({}, d().summary, { signatureState: det.signatureState, trustLabel: det.trustLabel, signer: det.signer, signatureValid: det.signatureValid, signatureInvalid: det.signatureInvalid, fileVersion: det.fileVersion, commandLine: det.commandLine });
      renderDrawer();
    }).catch(function (e) {
      if (!d().open || d().pid !== pid) return;
      d().loading = false; d().details = null; renderDrawer(); HR.fail(e);
    });
  };

  HR.onSnapshotForDrawer = function (snap) {
    var st = d(); if (!st.open || st.ended || !snap) return;
    var p = snap.processes.find(function (x) { return x.pid === st.pid; });
    var same = p && (!st.startTicks || !p.startKnown || Math.abs(p.startTicks - st.startTicks) < 20000000);
    if (!same) { st.ended = true; renderDrawer(); return; }
    // Keep summary fresh, but leave the open details panel untouched unless its identity changed.
    st.summary = Object.assign({}, p, st.details ? { signatureState: st.summary.signatureState, trustLabel: st.summary.trustLabel, signer: st.summary.signer } : {});
  };

  function bind() {
    var root = document.getElementById('drawer-root');
    root.addEventListener('click', function (e) {
      if (e.target.closest('[data-drawer-close]') && !e.target.closest('[data-drawer-action]')) { HR.closeDrawer(); return; }
      var btn = e.target.closest('[data-drawer-action]'); if (!btn) return;
      var st = d(), p = st.summary; if (!p) return;
      var action = btn.dataset.drawerAction;
      if (action === 'copy-path') { HR.copy(p.path, 'Path copied'); }
      else if (action === 'open-location') { HR.api('process.openLocation', { path: p.path }).catch(HR.fail); }
      else if (action === 'park') { HR.closeDrawer(); HR.parkApp(p.appKey, null); }
      else if (action === 'scan') { if (p.path) { HR.closeDrawer(); HR.startFileScan(p.path); } }
      else if (action === 'end') {
        var work = p.hasWindow || p.category === 'app';
        var opts = {
          title: 'End ' + p.displayName + '?', subtitle: 'PID ' + p.pid + (p.isSuspicious ? ' · flagged for review' : ''),
          tone: p.isSuspicious ? 'warn' : 'bad', icon: p.isSuspicious ? 'alert-triangle' : 'stop', confirmLabel: 'End task', cancelLabel: 'Keep running',
          bodyHtml: '<p>' + (p.isSuspicious ? 'This process has unusual traits. Ending it stops it now, but it does not remove the file from your PC.' : 'Headroom will close this process now. ' + (work ? 'Unsaved work in this app will be lost.' : 'The app or service may stop working until you restart it.')) + '</p>',
          points: [{ icon: 'x', text: 'It will not reopen automatically when your session ends.' }, { icon: 'info', text: 'Estimated memory freed: about ' + fmt.bytes(p.memoryBytes, 1) + '.' }]
        };
        HR.confirm(opts).then(function (ok) {
          if (!ok) return;
          HR.api('process.end', { pid: p.pid, name: p.name, startTicks: st.startTicks || p.startTicks || 0 }).then(function (res) {
            HR.toast(res.message + ' Freed about ' + fmt.bytes(res.freedBytes, 1) + '.', 'good');
            HR.closeDrawer(); return HR.refreshSnapshot(true);
          }).catch(function (err) { HR.fail(err); HR.refreshSnapshot(true); });
        });
      }
    });
    root.addEventListener('change', function (e) {
      var t = e.target.closest('[data-drawer-keep]'); if (!t) return;
      var name = t.dataset.drawerKeep, keep = t.checked, st = d(), p = st.summary; if (!p) return;
      t.disabled = true;
      HR.api('process.setAlwaysKeep', { name: name, keep: keep }).then(function (snap) {
        HR.applySnapshot(snap);
        var np = snap.processes.find(function (x) { return x.pid === st.pid; });
        if (np) { st.summary = Object.assign({}, np, st.details ? { signatureState: st.summary.signatureState, trustLabel: st.summary.trustLabel, signer: st.summary.signer } : {}); renderDrawer(); }
        var def = snap.settings.ignoredApps.find(function (x) { return x.name === name; });
        HR.toast(keep ? 'Always keep ' + p.displayName + '. Headroom will not suggest parking it.' : p.displayName + ' can be parked again.', 'good');
      }).catch(function (err) { t.checked = !keep; t.disabled = false; HR.fail(err); });
    });
    document.addEventListener('keydown', function (e) {
      if (e.key !== 'Escape') return;
      if (document.querySelector('.modal-backdrop')) return;
      if (d().open) { e.preventDefault(); HR.closeDrawer(); }
    });
  }
  HR.bindDrawer = bind;
})();

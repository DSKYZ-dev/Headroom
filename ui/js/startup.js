/* Startup & security page: startup apps, scheduled tasks, and antivirus health. */
(function () {
  'use strict';
  var HR = window.HR, fmt = HR.fmt, esc = HR.esc, icon = HR.icon;

  HR.state.startup = HR.state.startup || { filter: 'all', search: '' };

  var TABS = [
    { key: 'all', label: 'All' },
    { key: 'startup', label: 'Startup apps' },
    { key: 'task', label: 'Scheduled tasks' },
    { key: 'review', label: 'Needs review' },
    { key: 'disabled', label: 'Disabled' }
  ];

  function S() { return HR.state.snapshot; }
  function secOf(snap) { return snap && snap.security ? snap.security : null; }
  function entryById(id) {
    var s = secOf(S()); if (!s) return null;
    for (var i = 0; i < s.entries.length; i++) if (s.entries[i].id === id) return s.entries[i];
    return null;
  }
  function setHtml(el, html) {
    if (!el) return;
    if (el.__hrHtml === html) return;
    el.__hrHtml = html;
    el.innerHTML = html;
  }

  function matchesFilter(e, f) {
    if (f === 'startup') return e.kind === 'startup';
    if (f === 'task') return e.kind === 'task';
    if (f === 'review') return e.isSuspicious;
    if (f === 'disabled') return !e.enabled;
    return true;
  }
  function countFor(s, f) {
    var n = 0;
    (s.entries || []).forEach(function (e) { if (matchesFilter(e, f)) n++; });
    return n;
  }

  function joinNames(list) {
    if (!list.length) return '';
    if (list.length === 1) return list[0];
    if (list.length === 2) return list[0] + ' and ' + list[1];
    return list.slice(0, -1).join(', ') + ', and ' + list[list.length - 1];
  }

  /* ---------------- antivirus health ---------------- */

  function healthInfo(s) {
    var d = s.defender || {};
    var products = s.antivirusProducts || [];
    var active = products.filter(function (p) { return p.realTimeOn; });
    var defenderOn = !!(d.available && d.realTimeProtectionEnabled);
    if (!active.length && defenderOn) {
      active = [{ name: 'Windows Defender', realTimeOn: true, definitionsUpToDate: (d.signatureAgeDays >= 0 && d.signatureAgeDays <= 3), isWindows: true }];
    }
    var thirdParty = active.filter(function (p) { return !p.isWindows; });
    var age = d.available ? Number(d.signatureAgeDays) : -1;
    var defsOld = d.available && age > 3;
    var info = {
      tone: 'neutral', chip: 'Unknown', title: 'Security status is unknown',
      detail: 'Windows did not report antivirus health. Open Windows Security to check.',
      active: active, thirdParty: thirdParty, defenderOn: defenderOn, age: age, defsOld: defsOld
    };
    if (!d.available && !products.length) return info;
    if (!active.length) {
      info.tone = 'bad'; info.chip = 'Off'; info.title = 'Real-time protection is off';
      info.detail = (d.available && d.antivirusEnabled === false)
        ? 'Windows Defender is turned off and Windows reports no other active antivirus. Turn protection on in Windows Security.'
        : 'Windows reports no antivirus with real-time protection on. Open Windows Security and turn it on.';
      return info;
    }
    if (thirdParty.length) {
      var outdated = thirdParty.filter(function (p) { return p.definitionsUpToDate === false; });
      if (outdated.length) {
        info.tone = 'warn'; info.chip = 'Check'; info.title = 'Definitions may be out of date';
        info.detail = joinNames(outdated.map(function (p) { return p.name; })) + ' reports outdated definitions. Open that app to update it.';
      } else {
        info.tone = 'good'; info.chip = 'Protected'; info.title = 'Protected by ' + joinNames(thirdParty.map(function (p) { return p.name; }));
        info.detail = joinNames(thirdParty.map(function (p) { return p.name; })) + ' real-time protection is on.' +
          (defenderOn ? ' Windows Defender is also on' + (d.runningMode ? ' (' + d.runningMode.toLowerCase() + ' mode)' : '') + '.' : ' Windows Defender is not the active real-time scanner.');
      }
      return info;
    }
    if (defsOld) {
      info.tone = 'warn'; info.chip = 'Check'; info.title = 'Defender definitions are ' + age + ' days old';
      info.detail = 'Real-time protection is on, but the virus definitions need an update. Open Windows Security to update them.';
    } else {
      info.tone = 'good'; info.chip = 'Protected'; info.title = 'Your PC is protected';
      info.detail = 'Microsoft Defender real-time protection is on' +
        (age >= 0 ? ' and its definitions are ' + (age === 0 ? 'up to date' : age === 1 ? '1 day old' : age + ' days old') : '') + '.';
    }
    return info;
  }

  function metric(label, ic, value, cls, small, title) {
    return '<div class="sec-metric"><div class="sec-metric-label">' + icon(ic) + esc(label) + '</div>' +
      '<strong class="' + cls + '" title="' + esc(value) + '">' + esc(value) + '</strong>' +
      '<small title="' + esc(title || small) + '">' + esc(small) + '</small></div>';
  }

  function healthHtml(snap) {
    var s = secOf(snap);
    if (!s) return '';
    var info = healthInfo(s), d = s.defender || {}, products = s.antivirusProducts || [];
    var toneIcon = info.tone === 'good' ? 'shield-check' : (info.tone === 'bad' ? 'shield-alert' : (info.tone === 'warn' ? 'shield-alert' : 'shield'));
    var chipCls = info.tone === 'good' ? 'good' : (info.tone === 'bad' ? 'bad' : (info.tone === 'warn' ? 'warn' : 'subtle'));

    var activeNames = info.active.map(function (p) { return p.name; });
    var activeVal, activeCls, activeSmall;
    if (activeNames.length) {
      activeVal = joinNames(activeNames);
      activeCls = 'ok';
      activeSmall = 'Windows Security Center';
    } else if (products.length) {
      activeVal = 'None active';
      activeCls = 'bad';
      activeSmall = 'Installed: ' + joinNames(products.map(function (p) { return p.name; }));
    } else {
      activeVal = 'None reported';
      activeCls = 'muted';
      activeSmall = 'Windows Security Center reported no antivirus';
    }

    var rtVal, rtCls, rtSmall;
    if (d.available) {
      rtVal = d.realTimeProtectionEnabled ? 'On' : 'Off';
      rtCls = d.realTimeProtectionEnabled ? 'ok' : 'bad';
      rtSmall = 'Microsoft Defender' + (d.runningMode ? ' · ' + d.runningMode + ' mode' : '');
    } else {
      rtVal = 'Unavailable'; rtCls = 'muted'; rtSmall = 'Windows Defender status not reported';
    }

    var ageVal, ageCls, ageSmall, ageTitle;
    if (d.available && info.age >= 0) {
      ageVal = info.age === 0 ? '0 days old' : (info.age === 1 ? '1 day old' : info.age + ' days old');
      ageCls = info.age <= 3 ? 'ok' : 'warn';
      var ageState = info.age === 0 ? 'Up to date' : (info.age <= 3 ? 'Recent' : 'Needs update');
      var lastDate = '';
      if (d.signatureLastUpdatedMs) {
        try { lastDate = new Date(d.signatureLastUpdatedMs).toLocaleDateString('en-US', { month: 'short', day: 'numeric' }); } catch (e) { lastDate = ''; }
      }
      ageSmall = ageState + (lastDate ? ' · ' + lastDate : '');
      ageTitle = ageState + (d.signatureLastUpdatedMs ? ' · updated ' + fmt.dateTime(d.signatureLastUpdatedMs) : '') + (d.signatureVersion ? ' · v' + d.signatureVersion : '');
    } else {
      ageVal = 'Unavailable'; ageCls = 'muted'; ageSmall = 'Definition age not reported'; ageTitle = ageSmall;
    }

    var tamperVal, tamperCls, tamperSmall;
    if (d.available && d.tamperKnown !== false) {
      tamperVal = d.tamperProtected ? 'On' : 'Off';
      tamperCls = d.tamperProtected ? 'ok' : 'warn';
      tamperSmall = d.tamperProtected ? 'Stops changes to Defender settings' : 'Windows can change Defender settings';
    } else {
      tamperVal = 'Unavailable'; tamperCls = 'muted'; tamperSmall = 'Windows Defender did not report this setting';
    }

    var metrics =
      metric('Active antivirus', 'shield', activeVal, activeCls, activeSmall) +
      metric('Defender real-time', 'zap', rtVal, rtCls, rtSmall) +
      metric('Virus definition age', 'database', ageVal, ageCls, ageSmall, ageTitle) +
      metric('Tamper protection', 'lock', tamperVal, tamperCls, tamperSmall);

    return '<div class="card sec-card">' +
      '<div class="sec-overview tone-' + info.tone + '">' +
        '<div class="sec-badge-ic">' + icon(toneIcon) + '</div>' +
        '<div class="sec-overview-text"><div class="eyebrow">Antivirus health</div><div class="sec-title">' + esc(info.title) + '</div><p>' + esc(info.detail) + '</p></div>' +
        '<span class="chip ' + chipCls + '">' + esc(info.chip) + '</span>' +
      '</div>' +
      '<div class="sec-metrics">' + metrics + '</div>' +
    '</div>';
  }

  /* ---------------- table ---------------- */

  function trustInfo(e) {
    var s = e.signatureState;
    if (s === 'valid' || s === 'signed' || s === 'system') return { cls: 'good', icon: s === 'system' ? 'shield' : 'shield-check' };
    if (s === 'invalid') return { cls: 'bad', icon: 'shield-alert' };
    if (s === 'missing') return { cls: 'warn', icon: 'alert-triangle' };
    if (s === 'unsigned') return { cls: 'warn', icon: 'shield-alert' };
    return { cls: 'muted', icon: 'shield' };
  }

  function tagsHtml(e) {
    var h = '';
    if (e.isMicrosoft) h += '<span class="tag-win">Windows</span>';
    if (e.hidden) h += '<span class="tag-amber">Hidden</span>';
    if (e.highestPrivileges) h += '<span class="tag-win">Admin</span>';
    if (!e.enabled) h += '<span class="tag-off">Disabled</span>';
    return h;
  }

  function subLine(e) {
    var bits = [];
    if (e.publisher || e.signer) bits.push(e.publisher || e.signer);
    if (e.exeName) bits.push(e.exeName);
    else if (e.kind === 'task') bits.push(e.trigger || 'Scheduled task');
    else bits.push('No program file');
    return bits.join(' · ');
  }

  function rowHtml(e) {
    var trust = trustInfo(e), cls = trust.cls;
    if (e.isSuspicious && cls === 'muted') cls = 'warn';
    return '<div class="st-row' + (e.isSuspicious ? ' flagged' : '') + '" role="button" tabindex="0" data-entry="' + esc(e.id) + '" aria-label="' + esc(e.name + ', ' + e.stateLabel + ', ' + (e.trustLabel || 'signature unknown')) + '">' +
      '<div class="st-cell-name">' + HR.appIcon({ appKey: e.exeName || e.name, displayName: e.name, category: e.isSuspicious ? 'suspicious' : 'background' }, 'md') +
        '<div class="proc-name-wrap"><div class="proc-name">' + esc(e.name) + tagsHtml(e) + '</div><div class="proc-sub">' + esc(subLine(e)) + '</div></div></div>' +
      '<div class="st-source"><strong>' + esc(e.kind === 'task' ? 'Scheduled task' : e.sourceLabel) + '</strong><small title="' + esc(e.sourceDetail) + '">' + esc(e.sourceDetail || '—') + '</small></div>' +
      '<div class="st-trigger"><strong title="' + esc(e.trigger) + '">' + esc(e.trigger || '—') + '</strong><small>' + esc(e.stateLabel) + '</small></div>' +
      '<div class="proc-trust st-trust ' + cls + '">' + icon(trust.icon) + '<span>' + esc(e.trustLabel || 'Unknown') + '</span></div>' +
      '<div class="st-action"><button class="st-details-btn" type="button" data-st-details="' + esc(e.id) + '">Details</button></div></div>';
  }

  HR.updateStartup = function (snap, resetScroll) {
    if (!snap) return;
    var s = secOf(snap), root = document.getElementById('page-startup');
    if (!root) return;
    var badge = document.getElementById('nav-startup-badge');
    if (badge) {
      var flagged = s && s.summary ? s.summary.flagged : 0;
      badge.hidden = !(flagged > 0);
      badge.textContent = flagged;
    }
    if (!s) return;

    setHtml(document.getElementById('security-health'), healthHtml(snap));

    var notice = document.getElementById('startup-notice');
    if (notice) {
      var showNotice = s.tasksAvailable === false;
      notice.hidden = !showNotice;
      notice.title = showNotice ? (s.tasksError || '') : '';
      setHtml(notice, showNotice
        ? '<div class="st-notice-inner">' + icon('alert-triangle') + '<span><strong>Scheduled tasks are not shown.</strong> Windows did not allow Headroom to read the task list. Startup apps and Defender health still work. Try running Headroom as administrator.</span></div>'
        : '');
    }

    var st = HR.state.startup;
    setHtml(document.getElementById('startup-tabs'), TABS.map(function (t) {
      return '<button class="filter-tab' + (st.filter === t.key ? ' active' : '') + '" type="button" role="tab" data-st-filter="' + t.key + '">' + t.label + ' <em>' + countFor(s, t.key) + '</em></button>';
    }).join(''));

    var q = (st.search || '').trim().toLowerCase();
    var list = (s.entries || []).filter(function (e) {
      if (!matchesFilter(e, st.filter)) return false;
      if (!q) return true;
      return (e.name + ' ' + e.exePath + ' ' + e.command + ' ' + e.publisher + ' ' + e.signer + ' ' + e.sourceLabel + ' ' + e.sourceDetail + ' ' + e.trigger + ' ' + e.reason + ' ' + e.location).toLowerCase().indexOf(q) >= 0;
    });

    var scroll = document.getElementById('startup-scroll');
    var oldTop = resetScroll ? 0 : (scroll ? scroll.scrollTop : 0);
    var rowsEl = document.getElementById('startup-rows');
    var emptyHtml;
    if (!list.length) {
      var tasksMissing = s.tasksAvailable === false && (st.filter === 'task' || st.filter === 'all') && !q;
      var title = tasksMissing ? 'Windows did not allow Headroom to read scheduled tasks' : 'No items match';
      var msg = tasksMissing
        ? 'Startup apps and Defender health are still shown. Try running Headroom as administrator to read the task list.'
        : 'Try another search or clear the filters.';
      emptyHtml = '<div class="table-empty"><div class="te-ic">' + icon('search') + '</div><strong>' + esc(title) + '</strong><p>' + esc(msg) + '</p>' +
        (tasksMissing ? '' : '<button class="btn btn-ghost btn-sm" type="button" data-st-reset="1">Clear filters</button>') + '</div>';
    } else {
      emptyHtml = '';
    }
    if (rowsEl) {
      if (!list.length) setHtml(rowsEl, emptyHtml);
      else setHtml(rowsEl, list.map(rowHtml).join(''));
    }
    if (scroll) scroll.scrollTop = oldTop;

    var stamp = document.getElementById('startup-stamp');
    if (stamp) stamp.textContent = s.generatedAtMs ? 'Checked ' + fmt.rel(s.generatedAtMs).toLowerCase() : '';
  };

  /* ---------------- details modal ---------------- */

  HR.openStartupDetail = function (id) {
    var e = entryById(id);
    if (!e) { HR.toast('That item is no longer in the list.', 'warn'); return; }
    var s = secOf(S());
    var tone = e.isSuspicious ? 'warn' : (e.enabled ? (e.signatureState === 'valid' || e.signatureState === 'system' || e.signatureState === 'signed' ? 'lime' : 'neutral') : 'neutral');
    var calloutTitle, calloutIcon, points = [];
    if (e.isSuspicious) {
      calloutTitle = 'Why Headroom flagged it'; calloutIcon = 'alert-triangle';
      (e.signals || []).forEach(function (x) { points.push(x); });
      (e.reasons || []).forEach(function (x) { points.push(x); });
    } else {
      calloutTitle = e.enabled ? 'About this item' : 'Disabled item'; calloutIcon = e.enabled ? 'info' : 'eye';
      if (e.reason) points.push(e.reason);
      if (!e.enabled) points.push('Windows will not run this item while it is disabled.');
    }

    var badges = '<div class="sec-detail-badges">' +
      '<span class="badge ' + (e.kind === 'task' ? 'background' : 'optional') + '"><i class="bdot"></i>' + esc(e.kind === 'task' ? 'Scheduled task' : 'Startup app') + '</span>' +
      '<span class="badge ' + (e.enabled ? 'good' : 'neutral') + '">' + esc(e.stateLabel) + '</span>' +
      (e.isMicrosoft ? '<span class="badge neutral">Windows task</span>' : '') +
      (e.hidden ? '<span class="badge warn">Hidden</span>' : '') +
      (e.highestPrivileges ? '<span class="badge neutral">' + icon('lock') + 'Highest privileges</span>' : '') +
      (!e.enabled ? '<span class="badge neutral">Disabled</span>' : '') +
      (e.isSuspicious ? '<span class="badge warn">' + icon('alert-triangle') + 'Needs review</span>' : '') +
      '</div>';

    var callout = '<div class="callout tone-' + tone + '"><div class="callout-title">' + icon(calloutIcon) + esc(calloutTitle) + '</div>' +
      (points.length ? '<ul class="callout-list' + (e.isSuspicious ? ' warn' : '') + '">' + points.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') + '</ul>' : '') + '</div>';

    function kv(key, value, mono, cls) {
      if (!value) return '';
      return '<div class="kv-row"><div class="kv-key">' + esc(key) + '</div><div class="kv-val' + (mono ? ' mono' : '') + (cls ? ' ' + cls : '') + '">' + esc(value) + '</div></div>';
    }
    var publisher = e.publisher || e.signer || 'No verified publisher';
    var cause = e.kind === 'task' ? 'Task Scheduler' : (e.kind === 'startup' && e.sourceLabel === 'Registry' ? 'Windows registry' : 'Startup folder');
    var kvHtml = '<div class="drawer-section-label">Details</div><div class="kv-list">' +
      kv('Publisher', publisher) +
      kv('Signature', e.trustLabel || 'Unknown', false, e.signatureState === 'invalid' || e.signatureState === 'unsigned' ? 'bad' : (e.signatureState === 'valid' || e.signatureState === 'system' ? 'good' : '')) +
      kv('When it runs', (e.trigger || 'Unknown') + ' · ' + e.stateLabel) +
      (e.author ? kv('Author', e.author) : '') +
      kv('Source', e.sourceDetail || e.sourceLabel) +
      kv('Location', e.location, true) +
      kv('Program', e.exePath || (e.kind === 'task' ? 'No program file (COM handler or other action)' : 'No program file'), true) +
      '</div>' +
      '<div class="drawer-section-label" style="margin-top:13px">' + (e.kind === 'task' ? 'Action' : 'Command') + '</div>' +
      '<div class="cmdline">' + esc(e.command || 'Not available.') + '</div>' +
      (e.description ? '<div class="drawer-section-label" style="margin-top:13px">Description</div><div class="sec-desc-text">' + esc(e.description) + '</div>' : '');

    var canFile = !!e.exePath && !e.fileMissing;
    var html = '<div class="modal sec-modal" role="dialog" aria-modal="true" aria-label="' + esc(e.name) + '">' +
      '<div class="modal-head"><div class="modal-head-icon ' + (e.isSuspicious ? 'warn' : 'info') + '">' + icon(e.kind === 'task' ? 'clock' : 'power') + '</div>' +
      '<div class="modal-title-wrap"><h2 class="modal-title">' + esc(e.name) + '</h2><p class="modal-sub">' + esc(e.kind === 'task' ? 'Scheduled task · ' + (e.trigger || 'Task Scheduler') : e.sourceLabel + ' · ' + e.sourceDetail) + '</p></div>' +
      '<button class="icon-btn modal-close" type="button" data-sec-close="1" aria-label="Close">' + icon('x') + '</button></div>' +
      '<div class="modal-body sec-detail-body">' + badges + callout + kvHtml + '</div>' +
      '<div class="modal-foot">' +
        (canFile ? '<button class="btn btn-ghost" type="button" data-sec-folder="1">' + icon('folder') + 'Show in folder</button>' : '') +
        (canFile ? '<button class="btn btn-primary" type="button" data-sec-scan="1">' + icon('shield') + 'Scan file</button>' : '<button class="btn btn-primary" type="button" data-sec-close="1">Close</button>') +
        (canFile ? '<button class="btn btn-ghost" type="button" data-sec-close="1">Close</button>' : '') +
      '</div></div>';

    var modal = HR.openModal(html, { dismissable: true });
    modal.el.addEventListener('click', function (ev) {
      if (ev.target.closest('[data-sec-close]')) { modal.close(); return; }
      if (ev.target.closest('[data-sec-scan]')) { modal.close(); HR.startFileScan(e.exePath); return; }
      if (ev.target.closest('[data-sec-folder]')) { HR.api('process.openLocation', { path: e.exePath }).catch(HR.fail); }
    });
  };

  /* ---------------- actions ---------------- */

  HR.runSecurityRefresh = function (btn) {
    if (HR.state.applyBusy) return;
    HR.state.applyBusy = true;
    btn = btn || document.getElementById('btn-security-refresh');
    if (btn) btn.dataset.busyText = 'Checking…';
    HR.setBusy(btn, true);
    HR.api('security.refresh', {}).then(function (snap) {
      HR.applySnapshot(snap);
      var s = secOf(snap), sum = s ? s.summary : null;
      if (s && s.tasksAvailable === false) {
        HR.toast('Checked startup apps and Defender. Windows did not allow Headroom to read scheduled tasks.', 'warn', 6200);
      } else if (sum) {
        HR.toast('Checked ' + sum.startupCount + ' startup items, ' + sum.taskCount + ' scheduled tasks, and Defender. ' +
          (sum.flagged > 0 ? (sum.flagged === 1 ? '1 needs review.' : sum.flagged + ' need review.') : 'No red flags.'),
          sum.flagged > 0 ? 'warn' : 'good', 5200);
      }
    }).catch(HR.fail).then(function () { HR.state.applyBusy = false; HR.setBusy(btn, false); });
  };

  function resetFilters() {
    HR.state.startup.filter = 'all'; HR.state.startup.search = '';
    var input = document.getElementById('startup-search');
    if (input) input.value = '';
    HR.updateStartup(HR.state.snapshot, true);
  }

  HR.bindStartup = function () {
    var root = document.getElementById('page-startup');
    if (!root) return;
    root.addEventListener('click', function (e) {
      if (e.target.closest('[data-st-reset]')) { resetFilters(); return; }
      var tab = e.target.closest('[data-st-filter]');
      if (tab) { HR.state.startup.filter = tab.dataset.stFilter; HR.updateStartup(HR.state.snapshot, true); return; }
      var det = e.target.closest('[data-st-details]');
      if (det) { e.stopPropagation(); HR.openStartupDetail(det.dataset.stDetails); return; }
      var row = e.target.closest('.st-row');
      if (row) HR.openStartupDetail(row.dataset.entry);
    });
    root.addEventListener('keydown', function (e) {
      if (e.key !== 'Enter' && e.key !== ' ') return;
      if (e.target.closest('button, input')) return;
      var row = e.target.closest('.st-row');
      if (row) { e.preventDefault(); HR.openStartupDetail(row.dataset.entry); }
    });
    var search = document.getElementById('startup-search');
    if (search) {
      search.addEventListener('input', function () { HR.state.startup.search = search.value; HR.updateStartup(HR.state.snapshot, true); });
      search.addEventListener('keydown', function (e) {
        if (e.key === 'Escape') { search.value = ''; HR.state.startup.search = ''; HR.updateStartup(HR.state.snapshot, true); search.blur(); }
      });
    }
    var refresh = document.getElementById('btn-security-refresh');
    if (refresh) refresh.addEventListener('click', function () { HR.runSecurityRefresh(this); });
  };
})();

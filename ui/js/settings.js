/* Settings modal. */
(function () {
  'use strict';
  var HR = window.HR, fmt = HR.fmt, esc = HR.esc, icon = HR.icon;

  var modal = null;
  var errorText = '';
  var goalChoices = [2, 4, 6, 8, 12, 16, 24, 32];

  function snap() { return HR.state.snapshot; }

  function bodyHtml() {
    var s = snap(); if (!s) return '';
    var set = s.settings, totalGb = Math.floor((s.system.totalBytes || 0) / 1073741824);
    var mode = set.freeGoalMode || 'auto';
    var goals = '<button class="goal-option' + (mode === 'auto' ? ' active' : '') + '" type="button" data-goal="auto">Auto <small>25% of RAM · ' + fmt.short(set.goalBytes) + '</small></button>';
    goalChoices.forEach(function (gb) {
      if (gb > totalGb) return;
      goals += '<button class="goal-option' + (mode === String(gb) ? ' active' : '') + '" type="button" data-goal="' + gb + '">' + gb + ' GB</button>';
    });
    if (totalGb >= 1 && goalChoices.indexOf(totalGb) < 0 && totalGb <= 128) goals += '<button class="goal-option' + (mode === String(totalGb) ? ' active' : '') + '" type="button" data-goal="' + totalGb + '">' + totalGb + ' GB</button>';

    var chips = '';
    if (set.ignoredApps && set.ignoredApps.length) {
      chips = set.ignoredApps.map(function (a) {
        return '<span class="ignored-chip">' + esc(a.label) + '<button type="button" data-unkeep="' + esc(a.name) + '" title="Remove from Always keep" aria-label="Remove ' + esc(a.label) + ' from Always keep">' + icon('x') + '</button></span>';
      }).join('');
    } else {
      chips = '<div class="ignored-empty">No apps are always kept yet. Open an optional app\'s details in Processes and turn on "Always keep" to protect it from parking.</div>';
    }

    var keyBlock;
    if (set.hasKey) {
      keyBlock = '<div class="key-status">' + icon('shield-check') + '<div>Key saved <code>' + esc(set.keyHint || '••••••••') + '</code></div><button class="btn btn-ghost" type="button" data-set-action="clear-key">' + icon('trash') + 'Remove key</button></div>';
    } else {
      keyBlock = '<div class="key-row"><input id="vt-key" class="text-input" type="password" maxlength="64" placeholder="Paste your 64-character API key" autocomplete="off" spellcheck="false" aria-label="VirusTotal API key" value="' + esc(errorText ? lastKey : '') + '"><button class="btn btn-primary" type="button" data-set-action="save-key">' + icon('check') + 'Save key</button></div>' +
        '<div id="vt-key-error">' + (errorText ? '<div class="form-error">' + icon('alert-circle') + '<span>' + esc(errorText) + '</span></div>' : '') + '</div>';
    }

    return '<div class="set-section"><div class="set-title">' + icon('zap') + 'Memory goal</div>' +
      '<p class="set-desc">Headroom marks your plan as ready when this much memory is free. Auto keeps about a quarter of your total RAM free. Your goal is currently <strong>' + fmt.bytes(set.goalBytes, 1) + '</strong>.</p>' +
      '<div class="goal-grid">' + goals + '</div></div>' +
      '<div class="set-section"><div class="set-title">' + icon('monitor') + 'After you press Play</div>' +
      '<div class="set-row"><div class="set-row-text"><strong>Hide Headroom to the tray</strong><span>Headroom leaves the screen when your game starts, so it does not take focus. Click the tray icon to bring it back.</span></div>' +
      '<label class="switch"><input type="checkbox" data-set-toggle="hideToTray"' + (set.hideToTray ? ' checked' : '') + '><span></span></label></div></div>' +
      '<div class="set-section"><div class="set-title">' + icon('lock') + 'Always keep</div>' +
      '<p class="set-desc">These apps stay open in your plans. Remove one to let Headroom park it again.</p>' + chips + '</div>' +
      '<div class="set-section"><div class="set-title">' + icon('cloud') + 'VirusTotal cloud checks</div>' +
      '<p class="set-desc">Add a free VirusTotal API key to check file fingerprints against many security engines. Fingerprint lookups never upload a file. An upload happens only after you confirm it.</p>' +
      keyBlock + '<div class="key-note">' + icon('lock') + '<span>The key is encrypted for your Windows account and stored only on this PC. ' + (set.hasKey ? '' : '<button class="link-btn" type="button" data-set-action="vt-link">Get a free API key ' + icon('external') + '</button>') + '</span></div></div>' +
      '<div class="set-section"><div class="set-title">' + icon('info') + 'About Headroom</div>' +
      '<p class="set-desc">Headroom frees memory for your games and checks files for threats. It does not collect telemetry, and it never changes game files.</p>' +
      '<div class="about-brand"><img src="assets/dafe-mark.svg" alt="DAFE Productions logo"><div><strong>DAFE Productions</strong><span>Designed and built by DAFE Productions.</span></div></div>' +
      '<div class="about-grid"><div class="about-cell"><span>VERSION</span><strong>1.0.0 · Windows</strong></div>' +
      '<div class="about-cell"><span>CLOUD CHECKS</span><strong>' + (set.hasKey ? 'On · VirusTotal' : 'Off · local only') + '</strong></div>' +
      '<div class="about-cell"><span>DATA FOLDER</span><strong class="mono" title="' + esc(set.dataDir) + '">' + esc(set.dataDir) + '</strong></div></div></div>';
  }

  var lastKey = '';

  function renderBody(keepFocus) {
    var el = document.getElementById('settings-body'); if (!el) return;
    var active = document.activeElement, id = active && active.id;
    el.innerHTML = bodyHtml();
    if (keepFocus || id === 'vt-key') { var inp = document.getElementById('vt-key'); if (inp) { inp.focus(); inp.select(); } }
  }

  function showKeyError(msg) {
    errorText = msg || '';
    var box = document.getElementById('vt-key-error');
    if (!box) return;
    box.innerHTML = errorText ? '<div class="form-error">' + icon('alert-circle') + '<span>' + esc(errorText) + '</span></div>' : '';
    if (errorText) { try { box.scrollIntoView({ block: 'nearest', behavior: 'smooth' }); } catch (e) { box.scrollIntoView(false); } }
  }

  function close() { if (modal) { var m = modal; modal = null; m.close(); } }

  HR.openSettings = function () {
    if (modal) { return; }
    errorText = ''; lastKey = '';
    var html = '<div class="modal settings-modal" role="dialog" aria-modal="true" aria-label="Settings">' +
      '<div class="modal-head"><div class="modal-head-icon">' + icon('settings') + '</div><div class="modal-title-wrap"><h2 class="modal-title">Settings</h2><p class="modal-sub">Tune how Headroom makes room for games. Changes save automatically.</p></div><button class="icon-btn modal-close" type="button" data-set-close="1" aria-label="Close">' + icon('x') + '</button></div>' +
      '<div class="modal-body settings-body" id="settings-body">' + bodyHtml() + '</div>' +
      '<div class="modal-foot"><span style="margin-right:auto;font-size:11px;color:var(--text4)">Saved on this PC · no account needed</span><button class="btn btn-primary" type="button" data-set-close="1">Done</button></div></div>';
    modal = HR.openModal(html, { dismissable: true, onClose: function () { modal = null; } });
    var el = modal.el;

    el.addEventListener('click', function (e) {
      if (e.target.closest('[data-set-close]')) { close(); return; }
      var goal = e.target.closest('[data-goal]');
      if (goal) {
        var mode = goal.dataset.goal;
        HR.api('settings.update', { freeGoalMode: mode }).then(function (s) {
          HR.applySnapshot(s);
          errorText = ''; renderBody();
          HR.toast(mode === 'auto' ? 'Memory goal set to Auto · ' + fmt.bytes(s.settings.goalBytes, 1) + ' free.' : 'Memory goal set to ' + mode + ' GB free.', 'good');
        }).catch(HR.fail);
        return;
      }
      var unkeep = e.target.closest('[data-unkeep]');
      if (unkeep) {
        var name = unkeep.dataset.unkeep;
        HR.api('process.setAlwaysKeep', { name: name, keep: false }).then(function (s) {
          HR.applySnapshot(s); renderBody();
          HR.toast('Removed from Always keep. Headroom can park it again.', 'good');
        }).catch(HR.fail);
        return;
      }
      var act = e.target.closest('[data-set-action]'); if (!act) return;
      var a = act.dataset.setAction;
      if (a === 'vt-link') HR.api('app.openExternal', { url: 'https://www.virustotal.com/gui/my/apikey' }).catch(HR.fail);
      else if (a === 'clear-key') {
        HR.confirm({
          title: 'Remove your VirusTotal API key?', tone: 'warn', icon: 'trash', confirmLabel: 'Remove key', cancelLabel: 'Keep key',
          bodyHtml: '<p>Cloud reputation checks turn off. File scans will use only local checks until you add a key again.</p>'
        }).then(function (ok) {
          if (!ok) return;
          HR.api('settings.clearKey', {}).then(function (s) {
            HR.applySnapshot(s); errorText = ''; lastKey = ''; renderBody();
            HR.toast('VirusTotal key removed. Cloud checks are off.', 'info');
          }).catch(HR.fail);
        });
      } else if (a === 'save-key') {
        var inp = document.getElementById('vt-key'); if (!inp) return;
        var key = inp.value.trim(); lastKey = key;
        if (!/^[a-fA-F0-9]{64}$/.test(key)) { showKeyError('That does not look like a VirusTotal API key. A key has 64 letters and numbers (0–9, a–f).'); inp.focus(); return; }
        errorText = '';
        HR.setBusy(act, true); act.dataset.busyText = 'Saving…';
        HR.api('settings.saveKey', { apiKey: key }).then(function (s) {
          HR.applySnapshot(s); lastKey = ''; renderBody();
          HR.toast('VirusTotal key saved. Cloud checks are on.', 'good');
        }).catch(function (err) { HR.setBusy(act, false); lastKey = key; showKeyError(err.message || 'The key could not be saved.'); }).then(function () { if (document.body.contains(act)) HR.setBusy(act, false); });
      }
    });
    el.addEventListener('change', function (e) {
      var t = e.target.closest('[data-set-toggle="hideToTray"]'); if (!t) return;
      var hide = t.checked; t.disabled = true;
      HR.api('settings.update', { hideToTray: hide }).then(function (s) {
        HR.applySnapshot(s); renderBody();
        HR.toast(hide ? 'Headroom will hide to the tray when your game starts.' : 'Headroom will stay on screen when your game starts.', 'good');
      }).catch(function (err) { t.checked = !hide; t.disabled = false; HR.fail(err); });
    });
    el.addEventListener('input', function (e) {
      if (e.target && e.target.id === 'vt-key') { lastKey = e.target.value; if (errorText) { errorText = ''; showKeyError(''); } }
    });
    el.addEventListener('keydown', function (e) {
      if (e.key === 'Enter' && e.target && e.target.id === 'vt-key') { e.preventDefault(); var b = el.querySelector('[data-set-action="save-key"]'); if (b) b.click(); }
    });
  };
})();

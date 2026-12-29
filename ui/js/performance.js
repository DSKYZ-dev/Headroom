/* Performance page: profiles, hardware, GPU routing, and temp cleaner. */
(function () {
  'use strict';
  var HR = window.HR, fmt = HR.fmt, esc = HR.esc, icon = HR.icon;

  HR.state.tempScan = null;
  HR.state.tempScanAt = 0;
  HR.state.tempLoading = false;
  HR.state.tempBusy = false;
  HR.state.tempScanWant = false;
  HR.state.tempNote = null;
  HR.state.perfBusy = false;
  HR.state.perfWanted = null;
  HR.state.gpuBusy = false;

  var lastTopSig = '';
  var lastTempSig = '';

  function snap() { return HR.state.snapshot; }
  function ageText(h) {
    h = Number(h) || 72;
    if (h === 1) return '1 hour';
    if (h === 24) return '1 day';
    if (h % 24 === 0) return (h / 24) + ' days';
    return h + ' hours';
  }
  function vramText(g) {
    if (!g) return 'Unknown memory';
    if (g.kind === 'integrated') return 'Shares system RAM';
    return g.vramBytes ? fmt.bytes(g.vramBytes, 1) + ' VRAM' : 'Dedicated VRAM';
  }
  function vendorClass(v) { return v === 'nvidia' ? 'nvidia' : (v === 'amd' ? 'amd' : (v === 'intel' ? 'intel' : '')); }

  /* ---------------- profile cards ---------------- */
  function profileSpecs(p) {
    var rows = [];
    rows.push(['activity', '<b>Memory goal</b> · ' + p.goalPercent + '% of RAM free' + (p.id === 'gaming' ? ' for the game' : (p.goalPercent === 25 ? ' (Auto)' : ''))]);
    rows.push(['layers', p.keepWorkApps ? '<b>Plan</b> · Keeps browsers and chat open' : '<b>Plan</b> · Parks optional apps when you play']);
    rows.push(['monitor', p.gpuHighPerf ? '<b>Graphics</b> · High-performance GPU for your game' : '<b>Graphics</b> · Windows chooses the GPU']);
    rows.push(['gamepad', p.gameMode ? '<b>Game Mode</b> · Turns on Windows Game Mode' : '<b>Game Mode</b> · Leaves it as it is']);
    rows.push(['zap', p.boostGame ? '<b>Priority</b> · High while your game runs' : '<b>Priority</b> · Normal']);
    rows.push(['trash', '<b>Temp clean</b> · ' + esc(p.tempCleanLabel) + (p.autoCleanBeforePlay ? ' · auto before play' : '')]);
    return rows;
  }

  function renderProfiles(snap) {
    var grid = document.getElementById('profile-grid'); if (!grid) return;
    var profiles = (snap.performance && snap.performance.profiles) || [];
    var active = snap.profile ? snap.profile.id : '';
    grid.innerHTML = profiles.map(function (p) {
      var on = p.id === active;
      var specs = profileSpecs(p).map(function (r) {
        return '<li>' + icon(r[0]) + '<span>' + r[1] + '</span></li>';
      }).join('');
      return '<div class="profile-card' + (on ? ' active' : '') + '" role="button" tabindex="0" data-profile="' + esc(p.id) + '" aria-pressed="' + (on ? 'true' : 'false') + '" aria-label="' + esc(p.name + ' profile' + (on ? ', active' : '')) + '">' +
        '<div class="profile-top"><span class="profile-icon">' + icon(p.icon || 'monitor') + '</span>' +
        '<span class="profile-titles"><span class="profile-name">' + esc(p.name) + '</span></span>' +
        '<span class="profile-state">' + (on ? icon('check') + 'Active' : 'Use') + '</span></div>' +
        '<p class="profile-desc">' + esc(p.tagline) + '</p>' +
        '<ul class="profile-specs">' + specs + '</ul>' +
        (on ? '' : '<span class="profile-hint">' + icon('arrow-right') + 'Switch to ' + esc(p.name) + '</span>') +
        '</div>';
    }).join('');
  }

  /* ---------------- hardware card ---------------- */
  function renderHardware(snap) {
    var el = document.getElementById('hw-card'); if (!el) return;
    var hw = (snap.performance && snap.performance.hardware) || {};
    var gpus = hw.gpus || [];
    var rows = '<div class="hw-row"><span class="hw-ic cpu">' + icon('cpu') + '</span><div class="hw-info"><strong>' + esc(hw.cpuName || 'Processor') + '</strong><span>' + (hw.cores || 0) + ' threads · ' + fmt.bytes(hw.totalBytes, 1) + ' RAM</span></div></div>';
    rows += '<div class="hw-row"><span class="hw-ic ram">' + icon('layers') + '</span><div class="hw-info"><strong>' + fmt.bytes(hw.totalBytes, 1) + ' system memory</strong><span>' + fmt.bytes(hw.availableBytes, 1) + ' available right now</span></div></div>';
    gpus.forEach(function (g) {
      var discrete = g.kind === 'discrete';
      var badge = discrete
        ? '<span class="badge gpu">' + icon('zap') + 'Game GPU</span>'
        : '<span class="badge igpu">' + icon('monitor') + 'Power saver</span>';
      rows += '<div class="hw-row"><span class="hw-ic ' + vendorClass(g.vendor) + '">' + icon('monitor') + '</span><div class="hw-info"><strong>' + esc(g.name) + '</strong><span>' + esc(g.kindLabel) + ' · ' + esc(vramText(g)) + (g.driverVersion ? ' · driver ' + esc(g.driverVersion) : '') + '</span></div>' + badge + '</div>';
    });
    if (!gpus.length) {
      rows += '<div class="hw-row"><span class="hw-ic">' + icon('monitor') + '</span><div class="hw-info"><strong>No graphics adapter found</strong><span>Headroom could not read the display adapters on this PC.</span></div></div>';
    }
    var note = '';
    if (hw.hybrid && gpus.length > 1) {
      note = '<b>Hybrid graphics.</b> Windows uses both cards: ' + esc(hw.gameGpuName) + ' renders games while ' + esc(hw.powerGpuName) + ' handles light desktop work and saves power. Two different cards cannot be pooled into one faster card, so Headroom tells Windows to pick ' + esc(hw.gameGpuName) + ' when your game starts.';
    } else if (gpus.length === 1) {
      note = gpus[0].kind === 'discrete'
        ? '<b>Dedicated graphics.</b> Your games render on ' + esc(gpus[0].name) + '. Headroom keeps its preference on High performance.'
        : '<b>Integrated graphics.</b> Video memory is shared with system RAM, so parking apps also gives your games more headroom.';
    } else if (gpus.length > 1) {
      note = '<b>Multiple GPUs.</b> Windows picks a card for each app. Use Graphics routing to pin your game to the faster card.';
    }
    el.innerHTML = '<div class="card-head"><div class="eyebrow">' + icon('cpu') + 'Your hardware</div><span class="chip subtle">' + icon('check') + 'Auto-detected</span></div>' +
      '<div class="hw-list">' + rows + '</div>' +
      (note ? '<div class="hw-note">' + icon('info') + '<span>' + note + '</span></div>' : '');
  }

  /* ---------------- graphics routing card ---------------- */
  function renderGpu(snap) {
    var el = document.getElementById('gpu-card'); if (!el) return;
    var perf = snap.performance || {}, pref = perf.gpuPref || {}, hw = perf.hardware || {};
    var game = HR.findGame(pref.gameId) || HR.selectedGame();
    var gpuName = hw.gameGpuName || 'the high-performance GPU';
    if (!game) {
      el.innerHTML = '<div class="card-head"><div class="eyebrow">' + icon('monitor') + 'Graphics routing</div><span class="chip subtle">No game selected</span></div>' +
        '<div class="gpu-empty"><strong>Choose a game first</strong><span>Headroom sets your selected game to use ' + esc(gpuName) + ' in Windows Graphics Settings.</span></div>' +
        '<button class="link-btn" type="button" data-perf-action="goto-games">Open Games ' + icon('arrow-right') + '</button>';
      return;
    }
    var supported = !!pref.supported;
    var high = pref.state === 'high';
    var chip = high
      ? '<span class="chip">' + icon('zap') + 'High performance</span>'
      : '<span class="chip subtle">' + (supported ? 'Windows decides' : 'Launcher link') + '</span>';
    var exe = pref.exePath || '';
    var toggle;
    if (supported) {
      toggle = '<div class="gpu-toggle-row"><div class="gpu-toggle-text"><strong>Use ' + esc(gpuName) + ' for ' + esc(game.name) + '</strong><span>' +
        (high ? 'Saved in Windows Graphics Settings. Windows sends this game to ' + esc(gpuName) + ' when it starts.'
              : 'Off means Windows decides. Turn it on to always use ' + esc(gpuName) + ' for this game.') + '</span></div>' +
        '<label class="switch"><input type="checkbox" data-perf-gpu' + (high ? ' checked' : '') + (HR.state.gpuBusy ? ' disabled' : '') + ' aria-label="Use ' + esc(gpuName) + ' for ' + esc(game.name) + '"><span></span></label></div>';
    } else {
      toggle = '<div class="gpu-toggle-row disabled"><div class="gpu-toggle-text"><strong>' + esc(game.name) + ' starts from a launcher link</strong><span>Windows cannot pin a launcher link to a GPU. Set the game in the launcher, or add a game whose .exe is known.</span></div></div>';
    }
    var gm = perf.gameMode || {};
    var profile = snap.profile || {};
    el.innerHTML = '<div class="card-head"><div class="eyebrow">' + icon('monitor') + 'Graphics routing</div>' + chip + '</div>' +
      '<div class="gpu-game">' + HR.gameCover(game, 'sm') + '<div class="gpu-game-info"><div class="gpu-game-name">' + esc(game.name) + '</div><div class="gpu-game-path" title="' + esc(exe) + '">' + esc(exe || game.sourceLabel) + '</div></div></div>' +
      toggle +
      '<div class="gpu-facts"><div><span>Windows Game Mode</span><strong>' + (gm.on ? 'On' : 'Off') + '</strong></div>' +
      '<div><span>Game priority</span><strong>' + (profile.boostGame ? 'High in ' + esc(profile.name) : 'Normal') + '</strong></div></div>';
  }

  /* ---------------- temp cleaner card ---------------- */
  function renderTemp(snap) {
    var el = document.getElementById('temp-card'); if (!el) return;
    if (HR.state.tempBusy) return;
    var profile = snap.profile || {};
    var age = profile.tempAgeHours || 72;
    var t = HR.state.tempScan;
    var fresh = !!(t && t.ageHours === age);
    var loading = HR.state.tempLoading && !fresh;
    var sig = JSON.stringify([t, HR.state.tempLoading, age, HR.state.tempNote, profile.tempCleanLabel]);
    if (sig === lastTempSig) return;
    lastTempSig = sig;

    var total = fresh ? (t.totalBytes || 0) : 0;
    var num, sub;
    if (loading) {
      num = '<div class="temp-num zero">—</div>';
      sub = 'Scanning temp folders…';
    } else if (!fresh) {
      num = '<div class="temp-num zero">—</div>';
      sub = 'Temp folders have not been scanned yet.';
    } else if (total > 0) {
      num = '<div class="temp-num">' + fmt.bytes(total, 1) + '</div>';
      sub = (t.files || 0).toLocaleString('en-US') + (t.files === 1 ? ' file' : ' files') + ' older than ' + ageText(age) + ' can be removed';
    } else {
      num = '<div class="temp-num zero">0 B</div>';
      sub = 'No temp files are older than ' + ageText(age);
    }
    if (fresh && t.partial) sub += ' · scan reached its time limit';

    var locs = '';
    if (fresh && t.locations && t.locations.length) {
      locs = t.locations.map(function (l) {
        return '<div class="temp-loc" title="' + esc(l.path) + '"><span>' + esc(l.label) + '</span><strong>' + fmt.bytes(l.bytes, 1) + '</strong><small>' +
          (l.files || 0).toLocaleString('en-US') + (l.files === 1 ? ' file' : ' files') + '</small></div>';
      }).join('');
    } else {
      ['User temp', 'Windows temp', 'Crash dumps'].forEach(function (label) {
        locs += '<div class="temp-loc"><span>' + label + '</span><strong>' + (loading ? '…' : '—') + '</strong><small>' + (loading ? 'Checking' : 'Not scanned') + '</small></div>';
      });
    }

    var canClean = fresh && total > 0 && !loading;
    var noteHtml = '';
    if (HR.state.tempNote && HR.state.tempNote.text) {
      noteHtml = '<div class="temp-msg ' + (HR.state.tempNote.tone === 'warn' ? 'warn' : '') + '">' + icon(HR.state.tempNote.tone === 'warn' ? 'alert-triangle' : 'check') + '<span>' + esc(HR.state.tempNote.text) + '</span></div>';
    }

    el.innerHTML = '<div class="card-head"><div class="eyebrow">' + icon('hard-drive') + 'Temp files</div><span class="chip subtle">' + esc(profile.tempCleanLabel || 'Safe clean') + '</span></div>' +
      '<div class="temp-body"><div class="temp-hero">' + num + '<div class="temp-sub">' + esc(sub) + '</div></div>' +
      '<div class="temp-locs">' + locs + '</div>' +
      '<div class="temp-side"><button class="btn btn-ghost" type="button" data-perf-action="clean-temp"' + (canClean ? '' : ' disabled') + '>' + icon('trash') + (loading ? 'Scanning…' : 'Clean temp files') + '</button>' +
      '<small>Only files older than ' + esc(ageText(age)) + ' are removed. Files in use are skipped.</small></div></div>' + noteHtml;
  }

  /* ---------------- snapshot refresh ---------------- */
  HR.updatePerformance = function (snap) {
    if (!snap || !snap.performance) return;
    var perf = snap.performance, p = snap.profile || {};
    var topSig = [
      p.id, p.goalPercent, p.gpuHighPerf, p.gameMode, p.boostGame, p.keepWorkApps, p.tempAgeHours, p.autoCleanBeforePlay,
      snap.selectedGameId, perf.gpuPref && perf.gpuPref.state, perf.gpuPref && perf.gpuPref.supported,
      perf.gameMode && perf.gameMode.on ? '1' : '0',
      JSON.stringify(perf.hardware || {}),
      (perf.profiles || []).map(function (x) { return x.id + '|' + x.goalPercent + '|' + x.gpuHighPerf + '|' + x.keepWorkApps + '|' + x.tempAgeHours + '|' + x.autoCleanBeforePlay + '|' + x.tagline; }).join('~'),
      HR.state.gpuBusy ? 'gb' : 'g-'
    ].join('|');
    if (topSig !== lastTopSig) {
      lastTopSig = topSig;
      renderProfiles(snap);
      renderHardware(snap);
      renderGpu(snap);
      var chip = document.getElementById('perf-profile-chip-text');
      if (chip) chip.textContent = (p.name || 'Standard') + ' profile';
    }
    renderTemp(snap);
  };

  HR.loadTempScan = function (force) {
    var s = snap(); if (!s) return;
    var age = (s.profile && s.profile.tempAgeHours) || 72;
    var t = HR.state.tempScan;
    if (!force && t && t.ageHours === age && Date.now() - HR.state.tempScanAt < 30000) { renderTemp(s); return; }
    if (HR.state.tempLoading) { HR.state.tempScanWant = true; return; }
    HR.state.tempScanWant = false;
    HR.state.tempLoading = true;
    // Keep the last clean/optimize note visible while the folders are scanned again.
    renderTemp(s);
    HR.api('perf.tempScan', {}).then(function (res) {
      HR.state.tempLoading = false;
      HR.state.tempScan = res || null;
      HR.state.tempScanAt = Date.now();
      var cur = snap();
      var wantAge = (cur && cur.profile && cur.profile.tempAgeHours) || 72;
      // The profile changed while this scan was running: scan again for the new age limit.
      if (HR.state.tempScanWant || !res || res.ageHours !== wantAge) { HR.loadTempScan(true); return; }
      if (cur) renderTemp(cur);
    }).catch(function (err) {
      HR.state.tempLoading = false;
      HR.state.tempScan = null;
      HR.state.tempScanWant = false;
      HR.state.tempNote = { tone: 'warn', text: (err && err.message) || 'Temp folders could not be scanned.' };
      if (HR.state.snapshot) renderTemp(HR.state.snapshot);
    });
  };

  HR.onPerformanceShown = function () { HR.loadTempScan(false); };

  /* ---------------- actions ---------------- */
  HR.setProfile = function (id) {
    if (!id) return;
    if (HR.state.perfBusy) { HR.state.perfWanted = id; return; }
    var s = snap();
    if (s && s.profile && s.profile.id === id) { HR.state.perfWanted = null; return; }
    HR.state.perfBusy = true;
    HR.state.perfWanted = null;
    HR.api('profile.set', { profileId: id }).then(function (snap2) {
      HR.state.perfBusy = false;
      HR.state.tempScan = null;
      HR.state.tempNote = null;
      HR.applySnapshot(snap2);
      var p = snap2.profile || {};
      var wanted = HR.state.perfWanted;
      HR.state.perfWanted = null;
      if (wanted && wanted !== p.id) { HR.setProfile(wanted); return; }
      HR.toast('Switched to ' + (p.name || id) + ' profile. ' + (p.tagline || ''), 'good', 3600);
      if (HR.state.page === 'performance') HR.loadTempScan(true);
    }).catch(function (e) { HR.state.perfBusy = false; HR.state.perfWanted = null; HR.fail(e); });
  };

  function optimizeNow(btn) {
    if (HR.state.perfBusy) return;
    var s = snap(); if (!s) return;
    HR.state.perfBusy = true;
    if (btn) { btn.dataset.busyText = 'Optimizing…'; HR.setBusy(btn, true); }
    HR.api('perf.optimize', {}).then(function (res) {
      HR.state.perfBusy = false;
      if (res.snapshot) HR.applySnapshot(res.snapshot);
      var p = (res.snapshot && res.snapshot.profile) || s.profile || {};
      var sum = res.summary || {};
      HR.state.tempScan = null;
      HR.state.tempNote = { tone: 'good', text: sum.summary || 'Profile optimizations applied.' };
      HR.toast((p.name || 'Profile') + ' optimizations applied. ' + (sum.summary || ''), 'good', 4400);
      if (btn) HR.setBusy(btn, false);
      var wanted = HR.state.perfWanted;
      HR.state.perfWanted = null;
      if (wanted && (!HR.state.snapshot || !HR.state.snapshot.profile || HR.state.snapshot.profile.id !== wanted)) { HR.setProfile(wanted); return; }
      HR.loadTempScan(true);
    }).catch(function (e) {
      HR.state.perfBusy = false; if (btn) HR.setBusy(btn, false); HR.fail(e);
      var wanted = HR.state.perfWanted;
      HR.state.perfWanted = null;
      if (wanted) HR.setProfile(wanted);
    });
  }

  function cleanTemp(btn) {
    if (HR.state.tempBusy) return;
    var s = snap(); if (!s) return;
    var profile = s.profile || {};
    var age = profile.tempAgeHours || 72;
    var t = HR.state.tempScan;
    var amount = (t && t.ageHours === age && t.totalBytes > 0) ? ' About ' + fmt.bytes(t.totalBytes, 1) + ' will be removed.' : '';
    HR.confirm({
      title: 'Clean temp files?', tone: 'info', icon: 'trash', confirmLabel: 'Clean temp files', cancelLabel: 'Cancel',
      bodyHtml: '<p>Headroom will delete temp files older than <strong>' + esc(ageText(age)) + '</strong> from your user temp folder, the Windows temp folder, and the crash dump folder.' + esc(amount) + '</p>',
      points: [
        { icon: 'lock', text: 'Files that are open or in use are skipped. Nothing else on your PC is touched.' },
        { icon: 'clock', text: 'This matches the ' + (profile.name || 'active') + ' profile. Switch profiles to change how old a file must be.' }
      ]
    }).then(function (ok) {
      if (!ok) return;
      HR.state.tempBusy = true;
      if (btn) { btn.dataset.busyText = 'Cleaning…'; HR.setBusy(btn, true); }
      HR.api('perf.cleanTemp', {}).then(function (res) {
        HR.state.tempBusy = false;
        if (res.snapshot) HR.applySnapshot(res.snapshot);
        var sum = res.summary || {};
        HR.state.tempScan = null;
        HR.state.tempNote = { tone: sum.freedBytes > 0 ? 'good' : 'warn', text: sum.detail || '' };
        HR.toast(sum.freedBytes > 0 ? 'Freed ' + fmt.bytes(sum.freedBytes, 1) + ' of temp files.' : (sum.detail || 'Nothing to clean.'), sum.freedBytes > 0 ? 'good' : 'info');
        lastTempSig = '';
        renderTemp(HR.state.snapshot);
        HR.loadTempScan(true);
      }).catch(function (e) {
        HR.state.tempBusy = false;
        if (btn) HR.setBusy(btn, false);
        HR.fail(e);
      });
    });
  }

  function setGpu(high, input) {
    if (HR.state.gpuBusy) return;
    HR.state.gpuBusy = true;
    if (input) input.disabled = true;
    HR.api('perf.setGpuPref', { high: !!high }).then(function (snap2) {
      HR.state.gpuBusy = false;
      HR.applySnapshot(snap2);
      var perf = snap2.performance || {};
      var pref = perf.gpuPref || {};
      var hw = perf.hardware || {};
      var gpuName = hw.gameGpuName || 'the high-performance GPU';
      HR.toast(high ? (pref.gameName || 'Your game') + ' will use ' + gpuName + '.' : (pref.gameName || 'Your game') + ' will use the Windows default GPU.', 'good', 3400);
    }).catch(function (e) {
      HR.state.gpuBusy = false;
      if (input) input.disabled = false;
      HR.fail(e);
      if (HR.state.snapshot) HR.applySnapshot(HR.state.snapshot);
    });
  }

  /* ---------------- binding ---------------- */
  function bind() {
    var root = document.getElementById('page-performance');
    if (!root) return;
    root.addEventListener('click', function (e) {
      var card = e.target.closest('[data-profile]');
      if (card) { HR.setProfile(card.dataset.profile); return; }
      var act = e.target.closest('[data-perf-action]'); if (!act) return;
      var a = act.dataset.perfAction;
      if (a === 'goto-games') HR.navigate('games');
      else if (a === 'clean-temp') cleanTemp(act);
    });
    root.addEventListener('keydown', function (e) {
      if (e.key !== 'Enter' && e.key !== ' ') return;
      var card = e.target.closest('.profile-card'); if (!card) return;
      e.preventDefault();
      HR.setProfile(card.dataset.profile);
    });
    root.addEventListener('change', function (e) {
      var t = e.target.closest('[data-perf-gpu]'); if (!t) return;
      setGpu(!!t.checked, t);
    });
    var opt = document.getElementById('btn-optimize');
    if (opt) opt.addEventListener('click', function () { optimizeNow(this); });
  }
  HR.bindPerformance = bind;
})();

/* Overview page + shared chrome (rail, badges). */
(function () {
  'use strict';
  var HR = window.HR, fmt = HR.fmt, esc = HR.esc, icon = HR.icon;

  HR.updateChrome = function (snap) {
    var sys = snap.system, plan = snap.plan, total = sys.totalBytes || 1;
    var sum = plan.groups.reduce(function (a, g) { return a + g.memoryBytes; }, 0);
    var avail = sys.availableBytes, used = sys.usedBytes, added = Math.min(sum, used);
    var rp = fmt.smart(avail);
    document.getElementById('rail-avail').textContent = rp.value;
    document.getElementById('rail-unit').textContent = rp.unit;
    document.getElementById('rail-bar-now').style.width = (avail / total * 100).toFixed(2) + '%';
    document.getElementById('rail-bar-plan').style.left = (avail / total * 100).toFixed(2) + '%';
    document.getElementById('rail-bar-plan').style.width = (added / total * 100).toFixed(2) + '%';
    document.getElementById('rail-bar-goal').style.left = Math.min(100, plan.goalBytes / total * 100).toFixed(2) + '%';
    document.getElementById('rail-caption').textContent = 'of ' + fmt.bytes(total, 1) + ' total';
    document.getElementById('rail-goal').textContent = 'Goal ' + fmt.bytes(plan.goalBytes, 1);

    var badge = document.getElementById('nav-proc-badge');
    if (snap.summary.review > 0) { badge.hidden = false; badge.textContent = snap.summary.review; } else badge.hidden = true;
    var gc = document.getElementById('nav-games-count');
    if (snap.games.length > 0) { gc.hidden = false; gc.textContent = snap.games.length; } else gc.hidden = true;

    document.getElementById('host-chip-text').textContent = sys.osName + ' · ' + sys.hostname;
    document.getElementById('host-chip').title = sys.cpuName + ' · ' + sys.cores + ' threads · ' + fmt.bytes(sys.totalBytes, 1) + ' RAM';

    var kt = document.getElementById('scanner-key-text');
    kt.textContent = snap.settings.hasKey ? 'VirusTotal on' : 'Cloud checks off';
    document.getElementById('scanner-key-chip').classList.toggle('has-key', !!snap.settings.hasKey);
    var tl = document.getElementById('title-local');
    if (tl) {
      if (snap.settings.hasKey) { tl.innerHTML = icon('cloud') + 'Cloud checks on'; tl.title = 'Headroom sends file fingerprints to VirusTotal. Files upload only after you confirm.'; tl.style.color = '#a9c6ff'; }
      else { tl.innerHTML = icon('lock') + 'Local only'; tl.title = 'Files and process data stay on this PC.'; tl.style.color = ''; }
    }
  };

  function updateMemory(snap) {
    var sys = snap.system, plan = snap.plan, total = sys.totalBytes || 1;
    var avail = sys.availableBytes, used = sys.usedBytes, goal = plan.goalBytes;
    var sum = plan.groups.reduce(function (a, g) { return a + g.memoryBytes; }, 0);
    var added = Math.min(sum, used);
    var projected = Math.min(total, avail + added);
    var meets = projected >= goal, shortfall = Math.max(0, goal - projected);
    var p = fmt.smart(avail);
    document.getElementById('mem-avail-num').textContent = p.value;
    document.getElementById('mem-unit').textContent = p.unit;
    document.getElementById('mem-sub').innerHTML = '<i class="dot lime"></i><span>of ' + fmt.bytes(total, 1) + ' total · ' + fmt.bytes(used, 1) + ' in use</span>';
    document.getElementById('mem-goal-chip').textContent = 'Goal ' + fmt.bytes(goal, 1);
    document.getElementById('mem-seg-used').style.width = Math.max(0, (used - added) / total * 100).toFixed(2) + '%';
    document.getElementById('mem-seg-now').style.width = (avail / total * 100).toFixed(2) + '%';
    document.getElementById('mem-seg-plan').style.width = (added / total * 100).toFixed(2) + '%';
    document.getElementById('mem-goal-mark').style.left = Math.min(100, goal / total * 100).toFixed(2) + '%';

    var r = 90, C = 2 * Math.PI * r, nowLen = Math.max(0, Math.min(C, avail / total * C)), planLen = Math.max(0, Math.min(C - nowLen, added / total * C));
    var rn = document.getElementById('ring-now'), rpl = document.getElementById('ring-plan');
    rn.style.strokeDasharray = nowLen.toFixed(2) + ' ' + (C - nowLen).toFixed(2);
    rpl.style.strokeDasharray = planLen.toFixed(2) + ' ' + (C - planLen).toFixed(2);
    rpl.style.strokeDashoffset = (-nowLen).toFixed(2);
    rpl.style.opacity = planLen > 0.5 ? '1' : '0';
    document.getElementById('ring-goal').setAttribute('transform', 'rotate(' + (goal / total * 360).toFixed(2) + ' 120 120)');
    document.getElementById('ring-big').textContent = fmt.bytes(avail, 1);
    document.getElementById('ring-delta').textContent = added > 0 ? '+' + fmt.bytes(added, 1) + ' planned' : '';

    var rc = document.getElementById('ring-caption'), mi = document.getElementById('mem-insight');
    if (meets) {
      rc.className = 'ring-caption ok';
      rc.innerHTML = icon('check') + '<span>' + (sum > 0 ? 'Goal reached after parking' : 'You already meet your goal') + '</span>';
    } else {
      rc.className = 'ring-caption warn';
      rc.innerHTML = icon('alert-triangle') + '<span>' + fmt.bytes(shortfall, 1) + ' short of goal</span>';
    }
    if (sum <= 0) {
      mi.className = 'mem-insight neutral';
      mi.innerHTML = icon('info') + '<span>No optional apps are running. You already clear the goal, or you can review other processes.' + ' <button class="link-btn" type="button" data-oa="goto-processes">Open Processes ' + icon('arrow-right') + '</button></span>';
    } else if (meets) {
      mi.className = 'mem-insight ok';
      mi.innerHTML = icon('shield-check') + '<span>Your plan <b>clears the ' + fmt.bytes(goal, 1) + ' goal</b>. Parking adds about ' + fmt.bytes(sum, 1) + ' for a projected ' + fmt.bytes(projected, 1) + ' available.</span>';
    } else {
      mi.className = 'mem-insight warn';
      mi.innerHTML = icon('alert-triangle') + '<span>Plan is <b>' + fmt.bytes(shortfall, 1) + ' short</b> of your ' + fmt.bytes(goal, 1) + ' goal. Close more apps in Processes. <button class="link-btn" type="button" data-oa="goto-processes">Open Processes ' + icon('arrow-right') + '</button></span>';
    }
  }

  var lastGameSig = '';
  function updateGameSelect(snap) {
    var sel = document.getElementById('game-select');
    var sig = snap.games.map(function (g) { return g.id + '|' + g.name; }).join('~') + '#' + snap.selectedGameId;
    if (sel.dataset.sig !== sig) {
      sel.innerHTML = snap.games.map(function (g) {
        return '<option value="' + esc(g.id) + '"' + (g.id === snap.selectedGameId ? ' selected' : '') + '>' + esc(g.name) + '</option>';
      }).join('');
      sel.dataset.sig = sig; lastGameSig = sig;
    }
    if (document.activeElement !== sel && sel.value !== snap.selectedGameId) sel.value = snap.selectedGameId;
    sel.disabled = !!snap.session;
    sel.style.display = snap.games.length ? '' : 'none';
  }

  function planRows(snap, groups, selectedKeys) {
    if (!groups.length) return '<div class="plan-row-empty">' + icon('shield-check') + '<strong>Nothing safe to park</strong><span>No optional apps are running right now.</span></div>';
    var show = HR.state.showAllPlan ? groups : groups.slice(0, 3);
    var html = show.map(function (g) {
      var on = selectedKeys.has(g.appKey);
      return '<div class="plan-row">' + HR.appIcon({ appKey: g.appKey, displayName: g.name, category: 'optional' }, 'md') +
        '<div class="plan-row-info"><div class="plan-row-name">' + esc(g.name) + '</div><div class="plan-row-meta">' + g.processCount + (g.processCount === 1 ? ' process' : ' processes') + ' · reopens later</div></div>' +
        '<div class="plan-row-mem">' + fmt.short(g.memoryBytes) + '</div>' +
        '<label class="switch" title="' + (on ? 'Include in this plan' : 'Leave this app open') + '"><input type="checkbox" data-plan-toggle="' + esc(g.appKey) + '"' + (on ? ' checked' : '') + '><span></span></label></div>';
    }).join('');
    if (groups.length > 3) html += '<button class="plan-more" type="button" data-oa="toggle-more">' + (HR.state.showAllPlan ? 'Show fewer apps' : '+ ' + (groups.length - 3) + ' more ' + (groups.length - 3 === 1 ? 'app' : 'apps')) + '</button>';
    return html;
  }

  function renderPlan(snap) {
    var card = document.getElementById('plan-card'), eb = document.getElementById('plan-eyebrow'), content = document.getElementById('plan-content');
    updateGameSelect(snap);
    if (snap.session) {
      card.classList.add('in-session');
      eb.innerHTML = '<span class="live-dot"></span>Session live';
      content.innerHTML = renderSession(snap, snap.session);
      return;
    }
    card.classList.remove('in-session');
    eb.innerHTML = icon('sparkles') + 'Game plan';
    var game = HR.selectedGame();
    if (!game) {
      content.innerHTML = '<div class="plan-empty"><div class="pe-icon">' + icon('gamepad') + '</div><h3>' + (snap.games.length ? 'Choose a game' : 'Add your first game') + '</h3>' +
        '<p>Headroom protects your game and shows which background apps are safe to park before you play. Steam, Epic, and Battle.net games are found for you.</p>' +
        '<button class="btn btn-soft" type="button" data-oa="add-game">' + icon('plus') + 'Add a game</button></div>';
      return;
    }
    var plan = snap.plan, groups = plan.groups, total = snap.system.totalBytes || 1;
    var selectedKeys = new Set(); groups.forEach(function (g) { if (!HR.state.deselectedPlan.has(g.appKey)) selectedKeys.add(g.appKey); });
    var selGroups = groups.filter(function (g) { return selectedKeys.has(g.appKey); });
    var sum = selGroups.reduce(function (a, g) { return a + g.memoryBytes; }, 0);
    var avail = snap.system.availableBytes, used = snap.system.usedBytes;
    var added = Math.min(sum, used);
    var projected = Math.min(total, avail + added);
    var meets = projected >= plan.goalBytes, shortfall = Math.max(0, plan.goalBytes - projected);
    var n = selGroups.length, running = !!game.running;
    var src = game.sourceLabel + ' · ' + (running ? 'Running now' : 'Ready to play');

    var primaryLabel, primaryAction, primaryDisabled = false, secondary = '';
    if (running) {
      primaryLabel = n > 0 ? 'Park ' + n + (n === 1 ? ' app' : ' apps') + ' now' : 'Nothing to park';
      primaryAction = 'park-now'; primaryDisabled = n === 0;
    } else {
      primaryLabel = n > 0 ? 'Park ' + n + (n === 1 ? ' app' : ' apps') + ' &amp; play' : 'Start game';
      primaryAction = 'park-play';
      secondary = '<button class="btn btn-ghost" type="button" data-oa="park-only"' + (n === 0 ? ' disabled' : '') + '>' + icon('pause', 'fill') + 'Park only</button>';
    }
    var html = '<div class="game-hero">' + HR.gameCover(game, 'sm') + '<div class="game-hero-info"><div class="game-hero-name">' + esc(game.name) + '</div><div class="game-hero-meta">' + esc(src) + '</div></div>' +
      (running ? '<span class="status-pill live"><span class="live-dot small"></span>Running</span>' : '') + '</div>' +
      '<div class="plan-projection"><div><span class="proj-label">' + (n > 0 ? 'Estimated after parking' : 'Available now') + '</span><div class="proj-value"><span class="plus">+' + fmt.bytes(added, 1) + '</span><span class="proj-sep">→</span><span class="after">' + fmt.bytes(projected, 1) + ' available</span></div></div>' +
      '<span class="goal-note ' + (meets ? 'ok' : 'warn') + '">' + icon(meets ? 'check' : 'alert-triangle') + (meets ? 'Clears goal' : fmt.bytes(shortfall, 1) + ' short') + '</span></div>' +
      '<div class="plan-list">' + planRows(snap, groups, selectedKeys) + '</div>' +
      '<div class="plan-footer"><button class="btn btn-primary" type="button" data-oa="' + primaryAction + '"' + (primaryDisabled ? ' disabled' : '') + '>' + icon(running ? 'pause' : 'play', 'fill') + primaryLabel + '</button>' + secondary + '</div>' +
      '<div class="micro-note">' + (running ? 'Your game is already running. Only the selected apps will be parked.' : (groups.length ? (n > 0 ? 'Selected apps will reopen when you finish. Estimates only.' : 'No apps selected. The game will start with the RAM you have now.') : 'No apps will be closed. Your RAM is already clear.')) + '</div>';
    content.innerHTML = html;
  }

  function renderSession(snap, s) {
    var game = HR.findGame(s.gameId) || (!s.gameId ? HR.selectedGame() : null);
    var name = s.gameName || (game && game.name) || 'Quick session';
    var src = game ? game.sourceLabel : 'Apps parked for later';
    var status = '';
    if (game) {
      if (s.gameRunning) status = '<span class="status-pill live"><span class="live-dot small"></span>Running</span>';
      else if (s.launched) status = '<span class="status-pill">Launched</span>';
      else status = '<span class="status-pill">Waiting</span>';
    }
    var parked = s.parked || [];
    var list = parked.length ? parked.map(function (a) {
      return '<div class="session-parked-row">' + HR.appIcon({ appKey: a.appKey, displayName: a.name, category: 'optional' }, 'sm') + '<span>' + esc(a.name) + '</span><em>+' + fmt.short(a.memoryBytes) + '</em></div>';
    }).join('') : '<div class="plan-row-empty">' + icon('shield-check') + '<strong>No apps parked</strong><span>' + (s.launched ? 'Your game has the RAM it needs.' : 'Start a park plan when you are ready.') + '</span></div>';
    var note = '';
    if (game && s.launched && !s.gameRunning) note = '<div class="plan-session-note">' + icon('info') + '<span>Game not detected right now. If you closed it, restore your apps to finish.</span></div>';
    else if (!s.launched) note = '<div class="plan-session-note">' + icon('info') + '<span>' + (parked.length ? 'Your apps are parked. Launch when ready, or restore them now.' : 'Nothing is parked yet. Launch the game when you are ready.') + '</span></div>';
    var primary = parked.length ? 'Restore apps &amp; finish' : 'Finish session';
    var secondary = '';
    if (!s.launched) {
      var launchGame = game || HR.selectedGame();
      if (launchGame) secondary = '<button class="btn btn-ghost" type="button" data-oa="launch-session"' + (HR.state.applyBusy ? ' disabled' : '') + '>' + icon('play', 'fill') + 'Launch game</button>';
    }
    return '<div class="game-hero">' + (game ? HR.gameCover(game, 'sm') : '<div class="game-cover sm" style="--g1:#3d4b57;--g2:#141a1f"><span class="mono">' + esc(HR.initials(name)) + '</span></div>') +
      '<div class="game-hero-info"><div class="game-hero-name">' + esc(name) + '</div><div class="game-hero-meta">' + esc(src) + (game && game.running ? ' · Playing now' : '') + '</div></div>' + status + '</div>' +
      '<div class="session-freed"><div><span>Estimated RAM parked</span><strong>+' + fmt.bytes(s.freedBytes, 1) + '</strong></div><small>' + (parked.length ? parked.length + (parked.length === 1 ? ' app will reopen' : ' apps will reopen') + ' when you finish' : 'No apps waiting to reopen') + '</small></div>' +
      '<div class="session-parked">' + list + '</div>' + note +
      '<div class="session-actions"><button class="btn btn-primary" type="button" data-oa="restore-session">' + icon('play', 'fill') + primary + '</button>' + secondary + '</div>' +
      '<button class="session-end" type="button" data-oa="end-session">End session without reopening apps</button>';
  }

  function updatePulse(snap) {
    var sys = snap.system;
    document.getElementById('pulse-cpu').textContent = Math.round(sys.cpuPercent) + '%';
    document.getElementById('pulse-cores').textContent = sys.cores + ' threads';
    var hist = sys.history || [], W = 260, H = 72;
    var pts = hist.map(function (h, i) {
      var x = hist.length === 1 ? 0 : (i / (hist.length - 1)) * W;
      var v = Math.max(0, Math.min(100, Number(h.cpu) || 0));
      return [x, H - 6 - (v / 100) * (H - 14)];
    });
    if (!pts.length) pts = [[0, H - 6]];
    if (pts.length === 1) pts.push([W, pts[0][1]]);
    else pts[pts.length - 1][0] = W;
    var d = pts.map(function (p, i) { return (i ? 'L' : 'M') + p[0].toFixed(1) + ' ' + p[1].toFixed(1); }).join(' ');
    document.getElementById('spark-line').setAttribute('d', d);
    document.getElementById('spark-area').setAttribute('d', d + ' L' + W + ' ' + H + ' L0 ' + H + ' Z');
    document.getElementById('pulse-procs').textContent = sys.processCount;
    document.getElementById('pulse-memory').textContent = Math.round(sys.usedPercent) + '%';
    document.getElementById('pulse-uptime').textContent = fmt.uptime(sys.uptimeSeconds);
  }

  var EVENT_ICONS = { scan: 'scan', park: 'pause', restore: 'play', end: 'stop', file: 'shield', game: 'gamepad', launch: 'play', settings: 'settings', info: 'info', profile: 'zap', optimize: 'zap', clean: 'trash', gpu: 'monitor' };
  HR.eventIcon = function (type) { return EVENT_ICONS[type] || 'activity'; };

  function updateReview(snap) {
    var body = document.getElementById('review-body'), chip = document.getElementById('review-chip');
    var procList = snap.review || [];
    var sec = snap.security || null;
    var secList = sec && sec.entries ? sec.entries.filter(function (e) { return e.isSuspicious; }) : [];
    var items = [];
    procList.forEach(function (p) { items.push({ type: 'proc', risk: p.riskScore || 0, p: p }); });
    secList.forEach(function (e) { items.push({ type: 'entry', risk: e.riskScore || 0, e: e }); });
    items.sort(function (a, b) { return b.risk - a.risk; });
    var total = items.length;
    if (total) {
      chip.hidden = false; chip.className = 'chip warn'; chip.textContent = total + ' flagged';
      var rows = items.slice(0, 2).map(function (it) {
        if (it.type === 'proc') {
          var p = it.p;
          return '<button class="review-item" type="button" data-oa="open-proc" data-pid="' + p.pid + '" data-start="' + (p.startTicks || 0) + '">' + HR.appIcon(p, 'sm') +
            '<div class="review-item-info"><div class="review-item-name">' + esc(p.displayName) + '</div><div class="review-item-why">' + esc(p.reason) + '</div></div>' + icon('chevron-right', 'chev') + '</button>';
        }
        var e = it.e;
        return '<button class="review-item" type="button" data-oa="open-startup" data-entry="' + esc(e.id) + '">' + HR.appIcon({ appKey: e.exeName || e.name, displayName: e.name, category: 'suspicious' }, 'sm') +
          '<div class="review-item-info"><div class="review-item-name">' + esc(e.name) + '</div><div class="review-item-why">' + esc(e.reason) + '</div></div>' + icon('chevron-right', 'chev') + '</button>';
      }).join('');
      var bits = [];
      if (procList.length) bits.push(procList.length + (procList.length === 1 ? ' process' : ' processes'));
      if (secList.length) bits.push(secList.length + (secList.length === 1 ? ' startup item or task' : ' startup items or tasks'));
      var links = '';
      if (procList.length) links += '<button class="link-btn" type="button" data-oa="goto-review">Open Processes ' + icon('arrow-right') + '</button>';
      if (secList.length) links += '<button class="link-btn" type="button" data-oa="goto-startup-review">Open Startup &amp; security ' + icon('arrow-right') + '</button>';
      body.innerHTML = '<div class="review-summary"><span class="review-count">' + total + '</span><p>' + esc(bits.join(' and ')) + (total === 1 ? ' needs review.' : ' need review.') + ' Unusual traits are not proof of malware.</p></div>' + rows +
        '<div class="review-links">' + links + '</div>';
    } else {
      chip.hidden = true;
      var checked = snap.summary.total + ' processes';
      if (sec && sec.summary) {
        checked += ', ' + sec.summary.startupCount + ' startup items, and ' + sec.summary.taskCount + ' scheduled tasks';
        if (sec.tasksAvailable === false) checked += ' (Windows did not allow Headroom to read scheduled tasks)';
      }
      body.innerHTML = '<div class="review-empty"><div class="review-shield">' + icon('shield-check') + '</div><strong>No red flags</strong><p>No process, startup item, or scheduled task shows strong malware traits. Headroom checked ' + checked + '.</p><button class="link-btn" type="button" data-oa="rescan">Run a fresh scan ' + icon('refresh') + '</button></div>';
    }
  }

  function updateActivity(snap) {
    var body = document.getElementById('activity-body');
    var list = (snap.activity || []).slice(0, 4);
    if (!list.length) { body.innerHTML = '<div class="empty">' + icon('activity') + '<strong>No activity yet</strong><p>Parked apps, scans, and file checks will show here.</p></div>'; return; }
    body.innerHTML = list.map(function (e) {
      return '<div class="activity-item"><div class="activity-ic ' + esc(e.tone || 'info') + '">' + icon(HR.eventIcon(e.type)) + '</div><div class="activity-text"><div class="activity-title">' + esc(e.title) + '</div><div class="activity-detail">' + esc(e.detail) + '</div></div><span class="activity-time">' + esc(fmt.rel(e.timestampMs)) + '</span></div>';
    }).join('');
  }

  HR.updateOverview = function (snap) {
    updateMemory(snap);
    renderPlan(snap);
    updatePulse(snap);
    updateReview(snap);
    updateActivity(snap);
    HR.updateChrome(snap);
  };

  HR.selectGame = function (gameId) {
    if (!gameId) return;
    HR.api('games.select', { gameId: gameId }).then(function (snap) {
      HR.state.deselectedPlan = new Set(); HR.state.showAllPlan = false;
      HR.applySnapshot(snap);
    }).catch(function (e) { HR.fail(e); HR.applySnapshot(HR.state.snapshot); });
  };

  function bind() {
    var root = document.getElementById('page-overview');
    root.addEventListener('click', function (e) {
      var t = e.target.closest('[data-oa]'); if (!t) return;
      var a = t.dataset.oa;
      if (a === 'goto-processes') { HR.navigate('processes'); HR.state.proc.filter = 'all'; HR.updateProcesses(HR.state.snapshot); }
      else if (a === 'goto-review') { HR.navigate('processes'); HR.state.proc.filter = 'review'; HR.updateProcesses(HR.state.snapshot); }
      else if (a === 'goto-startup-review') { HR.navigate('startup'); HR.state.startup.filter = 'review'; HR.updateStartup(HR.state.snapshot, true); }
      else if (a === 'open-startup') HR.openStartupDetail(t.dataset.entry);
      else if (a === 'open-proc') HR.openDrawer(Number(t.dataset.pid), Number(t.dataset.start || 0));
      else if (a === 'rescan') HR.runSafetyScan(null);
      else if (a === 'toggle-more') { HR.state.showAllPlan = !HR.state.showAllPlan; renderPlan(HR.state.snapshot); }
      else if (a === 'add-game') HR.addGame();
      else if (a === 'park-play') HR.applyPlan(true);
      else if (a === 'park-only') HR.applyPlan(false);
      else if (a === 'park-now') HR.applyPlan(false);
      else if (a === 'restore-session') HR.restoreSession();
      else if (a === 'end-session') HR.endSessionNoRestore();
      else if (a === 'launch-session') HR.launchSessionGame();
    });
    root.addEventListener('change', function (e) {
      var t = e.target.closest('[data-plan-toggle]'); if (!t) return;
      var key = t.dataset.planToggle;
      if (t.checked) HR.state.deselectedPlan.delete(key); else HR.state.deselectedPlan.add(key);
      if (HR.state.snapshot) renderPlan(HR.state.snapshot);
    });
    document.getElementById('game-select').addEventListener('change', function (e) { HR.selectGame(e.target.value); });
  }
  HR.bindOverview = bind;
})();

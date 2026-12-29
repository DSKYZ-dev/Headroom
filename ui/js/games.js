/* Games page + session actions (park, play, restore). */
(function () {
  'use strict';
  var HR = window.HR, fmt = HR.fmt, esc = HR.esc, icon = HR.icon;

  function S() { return HR.state.snapshot; }

  /* ---------------- games grid ---------------- */
  HR.updateGames = function (snap) {
    if (!snap) return;
    var alertEl = document.getElementById('games-alert'), grid = document.getElementById('games-grid');
    var s = snap.session;
    if (s) {
      alertEl.innerHTML = '<div class="banner">' + icon('pause', 'fill') + '<span>Session live' + (s.gameName ? ' for ' + esc(s.gameName) : '') + '. ' + (s.parkedCount ? s.parkedCount + (s.parkedCount === 1 ? ' app is' : ' apps are') + ' parked.' : 'No apps are parked.') + ' Finish it before you start another game.</span><button class="btn btn-ghost" type="button" data-games-action="goto-session">Open session ' + icon('arrow-right') + '</button></div>';
    } else alertEl.innerHTML = '';

    if (!snap.games.length) {
      grid.innerHTML = '<div class="games-empty"><div class="ge-art"><span class="ga ga1">' + icon('gamepad') + '</span><span class="ga ga2">' + icon('monitor') + '</span><span class="ga ga3">' + icon('play', 'fill') + '</span></div>' +
        '<h2>No games in your library yet</h2><p>Headroom finds games from Steam, Epic, and Battle.net for you. Add a game from any other launcher by choosing its .exe file. Then Headroom protects it and plans what to park.</p>' +
        '<div class="empty-actions"><button class="btn btn-primary" type="button" data-games-action="add">' + icon('plus') + 'Add a game</button><button class="btn btn-ghost" type="button" data-games-action="detect">' + icon('refresh') + 'Scan for games</button></div>' +
        '<div class="empty-note">' + icon('lock') + 'Headroom only reads game folders. It never changes game files.</div></div>';
      return;
    }

    grid.innerHTML = snap.games.map(function (g) {
      var selected = g.id === snap.selectedGameId;
      var path = g.exePath || g.installDir || 'Game folder';
      var playBtn;
      if (s) {
        if (s.gameId === g.id && !s.launched) playBtn = '<button class="btn btn-primary btn-play" type="button" data-games-action="launch-current">' + icon('play', 'fill') + 'Launch now</button>';
        else playBtn = '<button class="btn btn-ghost btn-play" type="button" disabled title="Finish the current session first">' + icon('lock') + 'Session live</button>';
      } else {
        playBtn = '<button class="btn btn-primary btn-play" type="button" data-games-action="play" data-id="' + esc(g.id) + '">' + icon('play', 'fill') + 'Play with Headroom</button>';
      }
      return '<div class="game-card' + (selected ? ' selected' : '') + '" role="button" tabindex="0" data-games-action="select" data-id="' + esc(g.id) + '" aria-label="' + esc(g.name + (selected ? ', selected' : '')) + '">' +
        '<div class="game-cover-wrap">' + HR.gameCover(g, 'lg') + '<span class="game-source">' + esc(g.sourceLabel) + '</span>' +
        (g.running ? '<span class="game-running"><i></i>Running</span>' : '') + (selected ? '<span class="game-selected-badge" title="Selected game">' + icon('check') + '</span>' : '') + '</div>' +
        '<div class="game-body"><div class="game-name">' + esc(g.name) + '</div><div class="game-path" title="' + esc(path) + '">' + esc(path) + '</div>' +
        '<div class="game-meta-row"><span>' + (selected ? icon('check') + 'Selected for your game plan' : icon('shield') + 'Protected when selected') + '</span></div></div>' +
        '<div class="game-foot">' + playBtn + (g.isCustom ? '<button class="btn btn-ghost btn-remove" type="button" data-games-action="remove" data-id="' + esc(g.id) + '" title="Remove from library" aria-label="Remove ' + esc(g.name) + '">' + icon('trash') + '</button>' : '') + '</div></div>';
    }).join('');
  };

  /* ---------------- library actions ---------------- */
  HR.addGame = function () {
    HR.api('app.pickExecutable', {}).then(function (r) {
      if (!r || !r.path) return;
      return HR.api('games.add', { path: r.path }).then(function (res) {
        if (res.snapshot) HR.applySnapshot(res.snapshot);
        HR.toast(res.message || 'Game added.', res.added ? 'good' : 'info');
      });
    }).catch(HR.fail);
  };

  HR.detectGames = function (btn) {
    if (HR.state.applyBusy) return;
    HR.state.applyBusy = true; HR.setBusy(btn, true); if (btn) btn.dataset.busyText = 'Scanning…';
    HR.api('games.detect', { force: true }).then(function (snap) {
      HR.applySnapshot(snap);
      HR.toast(snap.games.length ? 'Found ' + snap.games.length + (snap.games.length === 1 ? ' game' : ' games') + ' in Steam, Epic, Battle.net, and your library.' : 'No games found yet. Add a game with its .exe file.', snap.games.length ? 'good' : 'info');
    }).catch(HR.fail).then(function () { HR.state.applyBusy = false; HR.setBusy(btn, false); });
  };

  HR.removeGame = function (gameId, name) {
    HR.confirm({
      title: 'Remove ' + name + ' from your library?', tone: 'warn', icon: 'trash', confirmLabel: 'Remove game', cancelLabel: 'Keep it',
      bodyHtml: '<p>This only removes the card from Headroom. <strong>It does not uninstall the game or delete any files.</strong></p>'
    }).then(function (ok) {
      if (!ok) return;
      HR.api('games.remove', { gameId: gameId }).then(function (snap) { HR.applySnapshot(snap); HR.toast(name + ' was removed from your library.', 'info'); }).catch(HR.fail);
    });
  };

  /* ---------------- session actions ---------------- */
  function afterLaunchHide(launched) {
    if (!launched) return;
    var snap = S();
    if (snap && snap.settings && snap.settings.hideToTray) setTimeout(function () { HR.api('window.hideToTray', {}).catch(function () { }); }, 700);
  }

  function finishSessionCall(promise, btn, opts) {
    return promise.then(function (res) {
      var gname = (res.session && res.session.gameName) || 'Your game', failed = res.failed || [];
      var apps = res.parkedCount + (res.parkedCount === 1 ? ' app' : ' apps');
      if (res.launched) {
        if (res.launchError) HR.toast((res.parkedCount ? 'Parked ' + apps + ', but the game did not start. ' : 'The game did not start. ') + res.launchError, 'warn', 6500);
        else if (res.parkedCount > 0 && failed.length) HR.toast('Parked ' + apps + ' · about ' + fmt.bytes(res.freedBytes, 1) + ' freed. Some processes stayed open. ' + failed.join(' ') + ' ' + gname + ' is starting.', 'warn', 7500);
        else if (res.parkedCount > 0) HR.toast('Parked ' + apps + ' · about ' + fmt.bytes(res.freedBytes, 1) + ' freed. ' + gname + ' is starting.', 'good', 5000);
        else if (failed.length) HR.toast(gname + ' is starting, but nothing was parked. ' + failed.join(' '), 'warn', 7500);
        else HR.toast(gname + ' is starting. Nothing needed to be parked.', 'good', 5000);
      } else if (res.parkedCount > 0) {
        if (failed.length) HR.toast('Parked ' + apps + ' · about ' + fmt.bytes(res.freedBytes, 1) + ' freed. Some processes stayed open. ' + failed.join(' '), 'warn', 7500);
        else HR.toast('Parked ' + apps + '. About ' + fmt.bytes(res.freedBytes, 1) + ' freed. You can launch the game or restore apps from the session card.', 'good', 4800);
      } else if (failed.length) {
        HR.toast(failed.join(' '), 'warn', 7000);
      }
      return HR.refreshSnapshot(true).then(function (snap) {
        HR.navigate('overview');
        HR.state.applyBusy = false;
        if (btn) HR.setBusy(btn, false);
        afterLaunchHide(!!res.launched);
        return res;
      });
    }).catch(function (e) {
      HR.state.applyBusy = false; if (btn) HR.setBusy(btn, false);
      HR.fail(e); HR.refreshSnapshot(true);
    });
  }

  HR.applyPlan = function (launch) {
    if (HR.state.applyBusy) return;
    var snap = S(), game = HR.selectedGame();
    if (!game) { HR.toast('Choose a game first.', 'warn'); return; }
    var sel = HR.planSelection();
    if (!launch && sel.length === 0) { HR.toast('Choose at least one app to park.', 'warn'); return; }
    var keys = sel.map(function (g) { return g.appKey; });
    HR.state.applyBusy = true;
    var primary = document.querySelector('#plan-content [data-oa="park-play"], #plan-content [data-oa="park-now"]');
    if (primary) { primary.dataset.busyText = launch ? 'Preparing…' : 'Parking…'; HR.setBusy(primary, true); }
    var secondary = document.querySelector('#plan-content [data-oa="park-only"]'); if (secondary) secondary.disabled = true;
    finishSessionCall(HR.api('session.apply', { gameId: game.id, launch: !!launch, appKeys: keys }), primary, {});
  };

  HR.playGame = function (gameId, btn) {
    if (HR.state.applyBusy) return;
    var snap = S(); if (!snap) return;
    if (snap.session) { HR.toast('Finish the current session before you start another game.', 'warn'); return; }
    var game = HR.findGame(gameId); if (!game) return;
    var keys = HR.planSelection().map(function (g) { return g.appKey; });
    HR.state.applyBusy = true;
    if (btn) { btn.dataset.busyText = 'Preparing…'; HR.setBusy(btn, true); }
    finishSessionCall(HR.api('session.apply', { gameId: gameId, launch: true, appKeys: keys }), btn, {});
  };

  HR.launchSessionGame = function (btn) {
    if (HR.state.applyBusy) return;
    var snap = S(), s = snap && snap.session; if (!s) { HR.toast('Start a session first.', 'warn'); return; }
    var game = HR.findGame(s.gameId) || (!s.gameId ? HR.selectedGame() : null);
    if (!game) { HR.toast('Choose a game first.', 'warn'); return; }
    HR.state.applyBusy = true;
    if (btn) { btn.dataset.busyText = 'Launching…'; HR.setBusy(btn, true); }
    HR.api('session.launchGame', { gameId: game.id }).then(function (res) {
      if (res.launchError) HR.toast(res.launchError, 'bad', 6000);
      else HR.toast(game.name + ' is starting.', 'good');
      return HR.refreshSnapshot(true).then(function () {
        HR.state.applyBusy = false; if (btn) HR.setBusy(btn, false);
        afterLaunchHide(!!res.launched);
      });
    }).catch(function (e) { HR.state.applyBusy = false; if (btn) HR.setBusy(btn, false); HR.fail(e); });
  };

  HR.restoreSession = function () {
    if (HR.state.applyBusy) return;
    var snap = S(); if (!snap || !snap.session) { HR.toast('There is no active session to restore.', 'info'); return; }
    HR.state.applyBusy = true;
    var btn = document.querySelector('#plan-content [data-oa="restore-session"]');
    if (btn) { btn.dataset.busyText = 'Restoring…'; HR.setBusy(btn, true); }
    HR.api('session.end', { restore: true }).then(function (res) {
      return HR.refreshSnapshot(true).then(function () {
        HR.state.applyBusy = false; if (btn) HR.setBusy(btn, false);
        if (res.failed && res.failed.length) HR.toast('Restored ' + res.restored + '. Could not reopen: ' + res.failed.map(function (f) { return f.name + ' (' + f.reason + ')'; }).join('; ') + '. Open them from the Start menu.', 'warn', 6500);
        else if (res.restored > 0) HR.toast('Restored ' + res.restored + (res.restored === 1 ? ' app' : ' apps') + '. Session ended.', 'good');
        else if (res.skipped > 0) HR.toast('Your apps are already open. Session ended.', 'good');
        else HR.toast('Session ended.', 'good');
      });
    }).catch(function (e) { HR.state.applyBusy = false; if (btn) HR.setBusy(btn, false); HR.fail(e); });
  };

  HR.endSessionNoRestore = function () {
    if (HR.state.applyBusy) return;
    HR.confirm({
      title: 'End this session without reopening apps?', tone: 'warn', icon: 'stop', confirmLabel: 'End session', cancelLabel: 'Keep session',
      bodyHtml: '<p>Parked apps will stay closed. Use this if you already closed them, or you do not need them back right now.</p>'
    }).then(function (ok) {
      if (!ok) return;
      HR.state.applyBusy = true;
      HR.api('session.end', { restore: false }).then(function () {
        return HR.refreshSnapshot(true).then(function () { HR.state.applyBusy = false; HR.toast('Session ended. Parked apps will not reopen.', 'info'); });
      }).catch(function (e) { HR.state.applyBusy = false; HR.fail(e); });
    });
  };

  /* ---------------- binding ---------------- */
  HR.bindGames = function () {
    document.getElementById('btn-add-game').addEventListener('click', HR.addGame);
    document.getElementById('btn-detect-games').addEventListener('click', function () { HR.detectGames(this); });
    var alertEl = document.getElementById('games-alert');
    alertEl.addEventListener('click', function (e) {
      if (e.target.closest('[data-games-action="goto-session"]')) HR.navigate('overview');
    });
    var grid = document.getElementById('games-grid');
    grid.addEventListener('click', function (e) {
      var act = e.target.closest('[data-games-action]'); if (!act) return;
      var a = act.dataset.gamesAction;
      if (a === 'select') {
        var id = act.dataset.id;
        if (id && S() && id !== S().selectedGameId) HR.selectGame(id);
      } else if (a === 'play') { e.stopPropagation(); HR.playGame(act.dataset.id, act); }
      else if (a === 'launch-current') { e.stopPropagation(); HR.launchSessionGame(act); }
      else if (a === 'remove') { e.stopPropagation(); var g = HR.findGame(act.dataset.id); if (g) HR.removeGame(g.id, g.name); }
      else if (a === 'add') { e.stopPropagation(); HR.addGame(); }
      else if (a === 'detect') { e.stopPropagation(); HR.detectGames(document.getElementById('btn-detect-games')); }
    });
    grid.addEventListener('keydown', function (e) {
      if (e.key !== 'Enter' && e.key !== ' ') return;
      if (e.target.closest('button')) return;
      var card = e.target.closest('.game-card'); if (!card) return;
      e.preventDefault(); if (card.dataset.id && S() && card.dataset.id !== S().selectedGameId) HR.selectGame(card.dataset.id);
    });
  };
})();

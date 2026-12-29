/* File Scanner page. */
(function () {
  'use strict';
  var HR = window.HR, fmt = HR.fmt, esc = HR.esc, icon = HR.icon;

  function S() { return HR.state.scan; }
  function baseName(path) { var parts = String(path || '').split(/[\\/]/); return parts[parts.length - 1] || 'File'; }

  var HEADLINES = {
    clean: ['shield-check', 'This file looks clean'], likely_clean: ['shield-check', 'This file looks safe'],
    unknown: ['shield', 'Headroom cannot verify this file'], suspicious: ['alert-triangle', 'This file needs a closer look'],
    malicious: ['shield-alert', 'This file is dangerous']
  };
  var STEP_NAMES = ['Fingerprint', 'Signature', 'Defender', 'Xvirus', 'Cloud'];

  /* ---------- rendering ---------- */
  function idleHtml() {
    return '<div class="card drop-card"><button class="dropzone" type="button" data-scn="pick">' +
      '<div class="drop-icon">' + icon('shield') + '</div><h2>Choose a file to check it</h2>' +
      '<p>Pick an app, installer, archive, document, or script. Headroom shows what it knows, and tells you what it cannot verify.</p>' +
      '<span class="fake-btn">' + icon('folder') + 'Browse files</span><small>Free · No file leaves your PC without your confirmation</small></button>' +
      '<div class="checks-strip">' +
      '<div class="check-item"><span class="check-num">01</span><div><strong>Fingerprint</strong><span>SHA-256 hash</span></div></div>' +
      '<div class="check-item"><span class="check-num">02</span><div><strong>Signature</strong><span>Publisher and file type</span></div></div>' +
      '<div class="check-item"><span class="check-num">03</span><div><strong>Windows Defender</strong><span>Local antivirus scan</span></div></div>' +
      '<div class="check-item"><span class="check-num">04</span><div><strong>Xvirus</strong><span>Runs only when you scan</span></div></div>' +
      '<div class="check-item"><span class="check-num">05</span><div><strong>VirusTotal</strong><span>Cloud reputation</span></div></div>' +
      '</div></div>';
  }

  function fileCard(s) {
    var r = s.result, meta = '';
    if (r) {
      meta = '<span class="fm-pill">' + esc(r.fileType || 'File') + '</span><span class="fm-pill">' + fmt.bytes(r.sizeBytes, 1) + '</span><span>Changed ' + esc(fmt.dateTime(r.modifiedMs)) + '</span>';
    } else {
      meta = '<span class="fm-pill">' + (s.status === 'scanning' ? 'Scanning…' : 'Not scanned') + '</span>';
    }
    return '<div class="card scan-file-card"><div class="file-head"><div class="file-icon-xl">' + icon('file') + '</div>' +
      '<div class="file-info"><div class="file-name">' + esc(r ? r.name : (s.name || baseName(s.path))) + '</div><div class="file-path">' + esc(s.path || '') + '</div><div class="file-meta">' + meta + '</div></div>' +
      '<div class="file-actions"><button class="btn btn-quiet btn-sm" type="button" data-scn="reset">' + icon('x') + 'New file</button></div></div></div>';
  }

  function progressHtml(s) {
    var steps = STEP_NAMES.map(function (name, i) {
      var cls = 'step', inner = String(i + 1);
      if (i < s.stepIndex) { cls += ' done'; inner = icon('check'); }
      else if (i === s.stepIndex) { cls += ' active'; inner = '<span class="spinner"></span>'; }
      return '<div class="' + cls + '"><div class="step-dot">' + inner + '</div><div class="step-label">' + name + '</div></div>';
    }).join('');
    return '<div class="card scan-progress-card"><div class="stepper">' + steps + '</div><div class="progress-track"><div class="progress-fill" style="width:' + Math.max(4, Math.min(100, s.progress || 0)) + '%"></div></div>' +
      '<div class="scan-message"><span class="spinner"></span><span>' + esc(s.message || 'Working…') + '</span></div></div>';
  }

  function verdictHtml(r) {
    var hd = HEADLINES[r.verdict] || HEADLINES.unknown;
    return '<div class="verdict-card tone-' + esc(r.tone) + '"><div class="verdict-icon">' + icon(hd[0]) + '</div><div class="verdict-main">' +
      '<div class="verdict-top"><span class="verdict-label">' + esc(r.verdictLabel) + '</span><span class="verdict-conf">' + esc((r.confidence || 'low').replace(/^./, function (c) { return c.toUpperCase(); })) + ' confidence</span></div>' +
      '<h2>' + esc(hd[1]) + '</h2><p class="verdict-summary">' + esc(r.summary) + '</p>' +
      '<div class="verdict-advice">' + icon(r.tone === 'good' ? 'shield-check' : (r.tone === 'neutral' ? 'info' : 'alert-triangle')) + '<span>' + esc(r.advice) + '</span></div></div>' +
      '<div class="verdict-stamp">Scanned<strong>' + esc(fmt.rel(r.scannedAtMs)) + '</strong></div></div>';
  }

  function cloudCard(c, r) {
    var chipCls = 'badge neutral', chipIcon = 'cloud';
    if (c.status === 'checked') { chipCls = c.malicious >= 3 ? 'badge bad' : ((c.malicious + c.suspicious) > 0 ? 'badge warn' : 'badge good'); chipIcon = c.malicious + c.suspicious > 0 ? 'alert-triangle' : 'shield-check'; }
    else if (c.status === 'not_found') { chipCls = 'badge warn'; chipIcon = 'eye'; }
    else if (c.status === 'pending') { chipCls = 'badge warn'; chipIcon = 'clock'; }
    else if (c.status === 'error') { chipCls = 'badge bad'; chipIcon = 'alert-circle'; }
    else { chipCls = 'badge neutral'; chipIcon = 'cloud'; }
    var html = '<div class="signal-card span2"><div class="signal-head">' + icon('cloud') + '<span>VirusTotal reputation</span><span class="' + chipCls + '">' + icon(chipIcon) + esc(c.label) + '</span></div>';
    if (c.status === 'checked') {
      var total = Math.max(1, c.total || 1), clean = (c.harmless || 0) + (c.undetected || 0);
      html += '<div class="signal-title">' + esc(c.message) + '</div>' +
        '<div class="vote-bar"><span class="malicious" style="width:' + (c.malicious / total * 100).toFixed(2) + '%"></span><span class="suspicious" style="width:' + (c.suspicious / total * 100).toFixed(2) + '%"></span><span class="harmless" style="width:' + (clean / total * 100).toFixed(2) + '%"></span></div>' +
        '<div class="cloud-counts"><span class="mal">Malicious <b>' + c.malicious + '</b></span><span class="sus">Suspicious <b>' + c.suspicious + '</b></span><span>Undetected <b>' + c.undetected + '</b></span><span class="clean">Harmless <b>' + c.harmless + '</b></span></div>' +
        '<div class="signal-foot">' + (c.threatLabel ? '<span class="badge bad">' + esc(c.threatLabel) + '</span>' : '') +
        '<button class="link-btn" type="button" data-scn="vt-link" data-url="' + esc(c.link) + '">Open full report ' + icon('external') + '</button>' +
        (c.lastAnalysisMs ? '<span style="font-size:10.5px;color:var(--text4)">Last checked ' + esc(fmt.rel(c.lastAnalysisMs)) + '</span>' : '') + '</div>';
    } else if (c.status === 'not_found') {
      html += '<div class="signal-title">VirusTotal has not seen this file before.</div><p class="signal-text">Its fingerprint is not in the VirusTotal database yet. You can upload the file for a cloud check below.</p>';
    } else if (c.status === 'pending') {
      html += '<div class="signal-title">VirusTotal is still analyzing this file.</div><p class="signal-text">' + esc(c.message || 'Try again in a minute.') + '</p>';
    } else if (c.status === 'no_key') {
      html += '<div class="signal-title">Cloud reputation is off.</div><p class="signal-text">Add a free VirusTotal API key in Settings to check this file against many security engines. Hash lookups do not upload the file.</p><div class="signal-foot"><button class="link-btn" type="button" data-scn="settings">' + icon('settings') + 'Open Settings</button></div>';
    } else {
      html += '<div class="signal-title">The cloud check did not finish.</div><p class="signal-text">' + esc(c.message || 'Try again in a moment.') + '</p><div class="signal-foot"><button class="link-btn" type="button" data-scn="settings">' + icon('settings') + 'Check key in Settings</button></div>';
    }
    return html + '</div>';
  }

  function signalsHtml(r) {
    var sg = r.signature, df = r.defender, cl = r.cloud, xv = r.xvirus || { status: 'disabled' };
    var sigCls = sg.valid ? 'badge good' : (sg.invalid ? 'badge bad' : (sg.state === 'unknown' ? 'badge neutral' : 'badge warn'));
    var defCls = df.status === 'clean' ? 'badge good' : (df.status === 'threat' ? 'badge bad' : 'badge neutral');
    var xvCls = xv.status === 'clean' ? 'badge good' : (xv.status === 'threat' ? 'badge bad' : (xv.status === 'disabled' ? 'badge neutral' : 'badge warn'));
    var xvTitle = xv.status === 'clean' ? 'No threats found' : (xv.status === 'threat' ? (xv.name || 'Threat found') : (xv.status === 'disabled' ? 'Xvirus is off' : 'Xvirus did not run'));
    var xvText = xv.message || 'Xvirus runs only while you scan a file. It never runs in the background.';
    var html = '<div class="signal-grid">' + cloudCard(cl, r) +
      '<div class="signal-card"><div class="signal-head">' + icon('shield') + '<span>Windows Defender</span><span class="' + defCls + '">' + esc(df.label) + '</span></div>' +
      '<div class="signal-title">' + esc(df.status === 'clean' ? 'No threats found' : (df.status === 'threat' ? (df.threatName || 'Threat found') : 'Local antivirus check not available')) + '</div>' +
      '<p class="signal-text">' + esc(df.message || '') + '</p></div>' +
      '<div class="signal-card"><div class="signal-head">' + icon('scan') + '<span>Xvirus</span><span class="' + xvCls + '">' + esc(xv.label || 'Not available') + '</span></div>' +
      '<div class="signal-title">' + esc(xvTitle) + '</div>' +
      '<p class="signal-text">' + esc(xvText) + '</p></div>' +
      '<div class="signal-card span2"><div class="signal-head">' + icon('file') + '<span>Digital signature</span><span class="' + sigCls + '">' + esc(sg.label) + '</span></div>' +
      '<div class="signal-title">' + esc(sg.valid ? (sg.signer || 'Verified publisher') : (sg.invalid ? 'Signature is not valid' : 'No verified publisher')) + '</div>' +
      '<p class="signal-text">' + esc(sg.valid ? 'Windows verified the digital signature' + (sg.company ? ' for ' + sg.company : '') + (sg.fileVersion ? '. File version ' + sg.fileVersion + '.' : '.') : (sg.invalid ? 'The file may have been changed after it was signed.' : 'Headroom cannot confirm who made this file. Unsigned files are common, but they need extra care.')) + '</p></div>' +
      '<div class="signal-card span2"><div class="signal-head">' + icon('hash') + '<span>SHA-256 fingerprint</span></div>' +
      '<div class="hash-row"><code>' + esc(r.sha256) + '</code><button class="icon-btn" type="button" data-scn="copy-hash" title="Copy SHA-256" aria-label="Copy SHA-256">' + icon('copy') + '</button></div>' +
      '<p class="signal-text" style="margin-top:8px">A unique fingerprint of the file contents. Headroom uses it to ask VirusTotal about this exact file without uploading it.</p></div></div>';
    return html;
  }

  function ctaHtml(r, s) {
    var cl = r.cloud, h = '';
    if (s.uploadError) h += '<div class="error-banner">' + icon('alert-circle') + '<span>' + esc(s.uploadError) + '</span></div>';
    if (cl.status === 'not_found' && cl.canUpload) {
      h += '<div class="upload-cta"><div class="upload-cta-icon">' + icon('upload') + '</div><div class="upload-cta-text"><strong>Want a second opinion from many security engines?</strong><p>Upload this file to VirusTotal for a cloud analysis. It usually takes under a minute.</p><small>Uploads are shared with the security community. Do not upload private or personal files.</small></div><button class="btn btn-ghost" type="button" data-scn="upload">' + icon('upload') + 'Upload &amp; analyze</button></div>';
    } else if (cl.status === 'not_found' && !r.hasKey) {
      h += '<div class="upload-cta"><div class="upload-cta-icon">' + icon('cloud') + '</div><div class="upload-cta-text"><strong>VirusTotal has not seen this file</strong><p>Add a free VirusTotal API key in Settings to look up files in the cloud and upload unknown ones.</p></div><button class="btn btn-ghost" type="button" data-scn="settings">' + icon('settings') + 'Open Settings</button></div>';
    } else if (cl.status === 'pending') {
      h += '<div class="upload-cta"><div class="upload-cta-icon">' + icon('clock') + '</div><div class="upload-cta-text"><strong>Analysis still in progress</strong><p>VirusTotal is still checking this file. Scan it again in a minute to get the result.</p></div><button class="btn btn-ghost" type="button" data-scn="rescan">' + icon('refresh') + 'Check again</button></div>';
    } else if (cl.status === 'error' && r.hasKey) {
      h += '<div class="upload-cta"><div class="upload-cta-icon">' + icon('cloud') + '</div><div class="upload-cta-text"><strong>Cloud check did not finish</strong><p>' + esc(cl.message || 'Check your connection and the key in Settings, then scan again.') + '</p></div><button class="btn btn-ghost" type="button" data-scn="rescan">' + icon('refresh') + 'Try again</button></div>';
    }
    return h;
  }

  function noticesHtml(r) {
    if (!r.notices || !r.notices.length) return '';
    var map = { good: 'check', warn: 'alert-triangle', bad: 'alert-circle', info: 'info' };
    return '<div class="card notices-card"><div class="eyebrow">' + icon('layers') + 'What Headroom noticed</div><div class="notice-list">' + r.notices.map(function (n) {
      var sym = map[n.tone] || 'info';
      return '<div class="notice ' + esc(n.tone) + '"><span class="notice-ic">' + icon(sym) + '</span><span>' + esc(n.text) + '</span></div>';
    }).join('') + '</div></div>';
  }

  function actionsHtml(r) {
    return '<div class="scan-actions-row"><div class="left"><button class="btn btn-ghost btn-sm" type="button" data-scn="rescan">' + icon('refresh') + 'Scan again</button><button class="btn btn-quiet btn-sm" type="button" data-scn="pick">' + icon('plus') + 'Check another file</button></div>' +
      '<span class="scan-disclaimer">' + icon('lock') + 'A clean result lowers risk. It does not prove a file is safe.</span></div>';
  }

  function uploadingHtml(s) {
    var u = s.upload || { progress: 5, message: 'Starting upload…' };
    return '<div class="card uploading-card"><div class="uploading-ic"><span class="spinner"></span></div><div class="uploading-body"><strong>Checking the file with VirusTotal</strong><p>' + esc(u.message || 'Uploading…') + '</p>' +
      '<div class="progress-track"><div class="progress-fill" style="width:' + Math.max(4, Math.min(100, u.progress || 0)) + '%"></div></div><small>Only this file is sent. You can keep using Headroom while you wait.</small></div></div>';
  }

  HR.renderScannerMain = function () {
    var el = document.getElementById('scanner-main'); if (!el) return;
    var s = S();
    if (s.status === 'idle') { el.innerHTML = idleHtml(); return; }
    if (s.status === 'error' && !s.path) { el.innerHTML = idleHtml(); return; }
    if (s.status === 'uploading') {
      el.innerHTML = fileCard(s) + uploadingHtml(s) + (s.result ? verdictHtml(s.result) + signalsHtml(s.result) + noticesHtml(s.result) : '');
      return;
    }
    if (s.status === 'scanning') { el.innerHTML = fileCard(s) + progressHtml(s); return; }
    if (s.status === 'error') {
      el.innerHTML = '<div class="card drop-card"><div class="error-banner" style="margin-bottom:14px">' + icon('alert-circle') + '<span>' + esc(s.error || 'The scan failed.') + '</span></div>' +
        '<div class="scan-actions-row"><div class="left"><button class="btn btn-primary" type="button" data-scn="pick">' + icon('folder') + 'Choose a file</button></div></div></div>';
      return;
    }
    if (s.status === 'done' && s.result) {
      var r = s.result;
      el.innerHTML = fileCard(s) + verdictHtml(r) + signalsHtml(r) + ctaHtml(r, s) + noticesHtml(r) + actionsHtml(r);
      return;
    }
    el.innerHTML = idleHtml();
  };

  HR.updateScannerHistory = function (snap) {
    var el = document.getElementById('scan-history'); if (!el || !snap) return;
    var list = (snap.scanHistory || []).slice(0, 6);
    if (!list.length) { el.innerHTML = '<div class="empty" style="padding:10px 4px 6px">' + icon('clock') + '<strong>No scans yet</strong><p>Checked files will show here.</p></div>'; return; }
    el.innerHTML = list.map(function (h) {
      var tone = (h.verdict === 'clean' || h.verdict === 'likely_clean') ? 'good' : (h.verdict === 'malicious' ? 'bad' : (h.verdict === 'suspicious' ? 'warn' : ''));
      return '<button class="history-item" type="button" data-history-path="' + esc(h.path) + '"><span class="hi-icon ' + tone + '">' + icon(h.verdict === 'malicious' ? 'shield-alert' : (h.verdict === 'suspicious' ? 'alert-triangle' : 'shield-check')) + '</span>' +
        '<span class="hi-info"><strong>' + esc(h.name) + '</strong><span>' + esc(h.verdictLabel) + ' · ' + esc(fmt.rel(h.scannedAtMs)) + '</span></span>' + icon('chevron-right') + '</button>';
    }).join('');
  };

  /* ---------- scan lifecycle ---------- */
  HR.startFileScan = function (path) {
    if (!path) return;
    HR.navigate('scanner');
    var id = 'fs_' + Date.now().toString(36) + '_' + Math.random().toString(36).slice(2, 8);
    HR.state.scan = { id: id, path: path, name: baseName(path), status: 'scanning', stepIndex: 0, progress: 3, message: 'Starting scan…', result: null, upload: null, uploadError: null, error: null };
    HR.renderScannerMain();
    HR.api('file.scan', { path: path, scanId: id }).catch(function (e) {
      if (S().id !== id) return;
      S().status = 'error'; S().error = e.message || String(e); HR.renderScannerMain();
    });
  };

  HR.onFileScan = function (data) {
    var s = S(); if (!s.id || data.scanId !== s.id) return;
    if (data.status === 'running') {
      s.status = 'scanning'; s.stepIndex = data.stepIndex || 0; s.progress = data.progress || 0; s.message = data.message || 'Working…';
      HR.renderScannerMain();
    } else if (data.status === 'uploading') {
      s.status = 'uploading'; s.upload = { progress: data.progress || 0, message: data.message || 'Uploading…' };
      HR.renderScannerMain();
    } else if (data.status === 'done') {
      s.status = 'done'; s.result = data.result; s.upload = null; s.uploadError = null; s.error = null;
      HR.renderScannerMain();
      var tone = s.result.tone === 'good' ? 'good' : (s.result.tone === 'bad' ? 'bad' : (s.result.tone === 'warn' ? 'warn' : 'info'));
      HR.toast(s.result.name + ': ' + s.result.verdictLabel + '. ' + s.result.summary, tone, 3600);
      HR.refreshSnapshot(true);
    } else if (data.status === 'upload_error') {
      s.upload = null; s.uploadError = data.message || 'The upload did not finish.';
      if (s.result) s.status = 'done'; else { s.status = 'error'; s.error = s.uploadError; }
      HR.renderScannerMain(); HR.toast(s.uploadError, 'bad');
    } else if (data.status === 'error') {
      s.status = 'error'; s.error = data.message || 'The scan failed.'; HR.renderScannerMain(); HR.toast(s.error, 'bad');
    }
  };

  function pickFile() {
    HR.api('app.pickFile', {}).then(function (r) { if (r && r.path) HR.startFileScan(r.path); }).catch(HR.fail);
  }

  function askUpload() {
    var s = S(), r = s.result; if (!r || !r.cloud || !r.cloud.canUpload || s.status === 'uploading') return;
    HR.confirm({
      title: 'Upload this file to VirusTotal?', subtitle: 'A cloud check can find malware that local checks miss.', tone: 'info', icon: 'upload', confirmLabel: 'Upload & analyze', cancelLabel: 'Cancel',
      file: { name: r.name, meta: fmt.bytes(r.sizeBytes, 1) + ' · ' + r.fileType + ' · SHA-256 ' + r.sha256.slice(0, 12) + '…' },
      points: [
        { icon: 'users', text: 'VirusTotal shares uploaded files with security companies and researchers.' },
        { icon: 'lock', text: 'Do not upload private documents, passwords, or personal data.' },
        { icon: 'clock', text: 'The public API accepts files up to 650 MB. Analysis often takes under a minute.' }
      ],
      privacyHtml: 'Only <strong>' + esc(r.name) + '</strong> is sent. Headroom sends nothing else.'
    }).then(function (ok) {
      if (!ok) return;
      s.status = 'uploading'; s.upload = { progress: 4, message: 'Starting upload…' }; s.uploadError = null;
      HR.renderScannerMain();
      HR.api('file.upload', { scanId: s.id, path: s.path, sha256: r.sha256 }).catch(function (e) {
        s.status = s.result ? 'done' : 'error'; s.upload = null; s.uploadError = e.message || String(e); if (!s.result) s.error = s.uploadError;
        HR.renderScannerMain(); HR.fail(e);
      });
    });
  }

  function bind() {
    var main = document.getElementById('scanner-main');
    main.addEventListener('click', function (e) {
      var t = e.target.closest('[data-scn]'); if (!t) return;
      var a = t.dataset.scn, s = S();
      if (a === 'pick') pickFile();
      else if (a === 'reset') { HR.state.scan = { id: null, path: null, name: null, status: 'idle', stepIndex: 0, progress: 0, message: '', result: null, upload: null, uploadError: null, error: null }; HR.renderScannerMain(); }
      else if (a === 'rescan') { if (s.path) HR.startFileScan(s.path); }
      else if (a === 'settings') HR.openSettings();
      else if (a === 'copy-hash') { if (s.result) HR.copy(s.result.sha256, 'SHA-256 copied'); }
      else if (a === 'vt-link') { if (t.dataset.url) HR.api('app.openExternal', { url: t.dataset.url }).catch(HR.fail); }
      else if (a === 'upload') askUpload();
    });
    var hist = document.getElementById('scan-history');
    hist.addEventListener('click', function (e) {
      var t = e.target.closest('[data-history-path]'); if (!t) return;
      HR.startFileScan(t.dataset.historyPath);
    });
  }
  HR.bindScanner = bind;
})();

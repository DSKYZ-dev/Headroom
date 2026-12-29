using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Headroom
{
    internal sealed class MainWindow : Form
    {
        private readonly WebView2 _web;
        private readonly string _uiDir;
        private readonly HeadroomApp _app;
        private readonly bool _debug;
        private NotifyIcon _tray;
        private Icon _trayIcon;
        private Icon _windowIcon;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _overlayMenuItem;
        private OverlayForm _overlay;
        private System.Windows.Forms.Timer _trayTimer;
        private bool _webReady = false;
        private bool _pendingRestoreCommand = false;

        public MainWindow(string uiDir)
        {
            _uiDir = uiDir;
            _debug = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HEADROOM_DEBUG_PORT"));
            Text = "Headroom";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(10, 13, 15);
            MinimumSize = new Size(1040, 680);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int w = Math.Min(1440, Math.Max(1040, wa.Width - 48));
            int h = Math.Min(920, Math.Max(680, wa.Height - 48));
            Size = new Size(w, h);
            Location = new Point(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2);
            KeyPreview = false;

            _web = new WebView2();
            _web.Dock = DockStyle.Fill;
            _web.DefaultBackgroundColor = Color.FromArgb(10, 13, 15);
            Controls.Add(_web);

            _app = new HeadroomApp();
            _app.Emit = PostEvent;
            _app.ExtraHandler = HandleExtra;
            _app.RunOnUi = delegate(Action action)
            {
                try
                {
                    if (IsDisposed) return;
                    if (InvokeRequired) { BeginInvoke(action); return; }
                    action();
                }
                catch { }
            };

            BuildTray();
            Load += OnLoad;
            FormClosed += OnFormClosed;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int round = 2; // DWMWCP_ROUND
                SignatureInspector.DwmSetWindowAttribute(Handle, 33, ref round, 4);
                int dark = 1;
                SignatureInspector.DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            }
            catch { }
        }

        // ------------------------------------------------------------------ Startup

        private async void OnLoad(object sender, EventArgs e)
        {
            try
            {
                string dataDir = Path.Combine(_app.Store.DataDir, "WebView2");
                Directory.CreateDirectory(dataDir);
                string extra = "";
                string dbg = Environment.GetEnvironmentVariable("HEADROOM_DEBUG_PORT");
                if (!string.IsNullOrEmpty(dbg)) extra = "--remote-debugging-port=" + dbg;
                CoreWebView2EnvironmentOptions options = new CoreWebView2EnvironmentOptions(extra);
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, dataDir, options);
                await _web.EnsureCoreWebView2Async(env);
                CoreWebView2 core = _web.CoreWebView2;
                core.SetVirtualHostNameToFolderMapping("headroom.local", _uiDir, CoreWebView2HostResourceAccessKind.Allow);
                string artDir = Path.Combine(_app.Store.DataDir, "art");
                Directory.CreateDirectory(artDir);
                core.SetVirtualHostNameToFolderMapping("art.headroom.local", artDir, CoreWebView2HostResourceAccessKind.Allow);
                CoreWebView2Settings s = core.Settings;
                s.IsStatusBarEnabled = false;
                s.AreDefaultContextMenusEnabled = _debug;
                s.AreDevToolsEnabled = _debug;
                s.AreHostObjectsAllowed = false;
                s.IsZoomControlEnabled = false;
                s.IsPasswordAutosaveEnabled = false;
                s.IsGeneralAutofillEnabled = false;
                s.IsSwipeNavigationEnabled = false;
                s.IsPinchZoomEnabled = false;
                s.AreBrowserAcceleratorKeysEnabled = _debug;
                s.IsBuiltInErrorPageEnabled = false;
                core.WebMessageReceived += OnWebMessage;
                core.NavigationStarting += OnNavigationStarting;
                core.NewWindowRequested += OnNewWindowRequested;
                core.NavigationCompleted += delegate
                {
                    _webReady = true;
                    if (_pendingRestoreCommand)
                    {
                        _pendingRestoreCommand = false;
                        PostEvent(new JObj().Set("event", "ui.command").Set("data", new JObj().Set("command", "restoreSession")));
                    }
                };
                core.Navigate("https://headroom.local/index.html");
            }
            catch (Exception ex)
            {
                _app.Store.Log("WebView2 startup failed: " + ex);
                MessageBox.Show("Headroom could not start its interface.\n\n" + ex.Message + "\n\nHeadroom needs the Microsoft Edge WebView2 Runtime. It is already included in Windows 11 and most Windows 10 PCs.", "Headroom", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
            }
        }

        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (e.Uri == null || !e.Uri.StartsWith("https://headroom.local/", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                TryOpenExternal(e.Uri);
            }
        }

        private void OnNewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            TryOpenExternal(e.Uri);
        }

        // ------------------------------------------------------------------ Tray

        private static Icon LoadLogoIcon(Size size)
        {
            try
            {
                using (Stream s = typeof(MainWindow).Assembly.GetManifestResourceStream("Headroom.assets.headroom.ico"))
                {
                    if (s != null) return new Icon(s, size);
                }
            }
            catch { }
            try
            {
                Icon exeIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (exeIcon != null)
                {
                    try { return new Icon(exeIcon, size); }
                    finally { exeIcon.Dispose(); }
                }
            }
            catch { }
            return null;
        }

        private sealed class TrayColorTable : ProfessionalColorTable
        {
            private static readonly Color Bg = Color.FromArgb(15, 20, 23);
            private static readonly Color Line = Color.FromArgb(27, 36, 41);
            public override Color ToolStripDropDownBackground { get { return Bg; } }
            public override Color MenuBorder { get { return Color.FromArgb(48, 61, 68); } }
            public override Color MenuItemBorder { get { return Color.Transparent; } }
            public override Color MenuItemSelected { get { return Color.FromArgb(27, 39, 44); } }
            public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(27, 39, 44); } }
            public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(27, 39, 44); } }
            public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(34, 48, 54); } }
            public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(34, 48, 54); } }
            public override Color ImageMarginGradientBegin { get { return Bg; } }
            public override Color ImageMarginGradientMiddle { get { return Bg; } }
            public override Color ImageMarginGradientEnd { get { return Bg; } }
            public override Color SeparatorDark { get { return Line; } }
            public override Color SeparatorLight { get { return Line; } }
            public override Color ToolStripBorder { get { return Color.FromArgb(48, 61, 68); } }
        }

        private sealed class TrayMenuRenderer : ToolStripProfessionalRenderer
        {
            private static readonly Color Lime = Color.FromArgb(205, 245, 100);
            private static readonly Color Hover = Color.FromArgb(27, 39, 44);
            private static readonly Color Pressed = Color.FromArgb(34, 48, 54);
            private static readonly Color Border = Color.FromArgb(48, 61, 68);
            private static readonly Color Sep = Color.FromArgb(27, 36, 41);

            public TrayMenuRenderer() : base(new TrayColorTable()) { RoundedEdges = false; }

            public static GraphicsPath RoundRect(Rectangle r, int radius)
            {
                GraphicsPath path = new GraphicsPath();
                int d = radius * 2;
                if (d > r.Width) d = r.Width;
                if (d > r.Height) d = r.Height;
                if (d <= 0) { path.AddRectangle(r); return path; }
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                e.Graphics.Clear(Color.FromArgb(15, 20, 23));
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                Rectangle r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
                using (GraphicsPath path = RoundRect(r, 12))
                using (Pen pen = new Pen(Border, 1f))
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.DrawPath(pen, path);
                }
            }

            protected override void OnRenderLabelBackground(ToolStripItemRenderEventArgs e)
            {
                // The header label sits directly on the menu background.
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                ToolStripMenuItem item = e.Item as ToolStripMenuItem;
                if (item == null || !item.Enabled) return;
                Rectangle r = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
                using (GraphicsPath path = RoundRect(r, 8))
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    if (item.Pressed)
                    {
                        using (SolidBrush b = new SolidBrush(Pressed)) e.Graphics.FillPath(b, path);
                    }
                    else if (item.Selected)
                    {
                        using (SolidBrush b = new SolidBrush(Hover)) e.Graphics.FillPath(b, path);
                    }
                    if (item.Checked)
                    {
                        using (SolidBrush lb = new SolidBrush(Lime))
                            e.Graphics.FillRectangle(lb, 4, 7, 2, e.Item.Height - 14);
                    }
                }
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                Rectangle r = e.ImageRectangle;
                if (r.IsEmpty || r.Width < 4) r = new Rectangle(8, (e.Item.Height - 14) / 2, 14, 14);
                float x = r.Left + r.Width * 0.2f;
                float y = r.Top + r.Height * 0.52f;
                float w = r.Width * 0.62f;
                using (Pen pen = new Pen(Color.FromArgb(205, 245, 100), 2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.DrawLines(pen, new PointF[] {
                        new PointF(x, y),
                        new PointF(x + w * 0.34f, y + w * 0.34f),
                        new PointF(x + w, y - w * 0.36f)
                    });
                }
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                int w = e.Item.Width;
                using (Pen pen = new Pen(Sep, 1f))
                {
                    e.Graphics.DrawLine(pen, 12, y, Math.Max(12, w - 12), y);
                }
            }
        }

        private void UpdateTrayChecks()
        {
            if (_trayMenu == null) return;
            string active = Profiles.Normalize(_app.Store.Config.ActiveProfile);
            Color onColor = Color.FromArgb(230, 255, 171);
            Color offColor = Color.FromArgb(242, 245, 239);
            foreach (ToolStripItem item in _trayMenu.Items)
            {
                ToolStripMenuItem mi = item as ToolStripMenuItem;
                if (mi == null || mi.Tag == null) continue;
                bool on = Convert.ToString(mi.Tag) == active;
                mi.Checked = on;
                mi.ForeColor = on ? onColor : offColor;
            }
        }

        private void ApplyTrayRegion()
        {
            try
            {
                if (_trayMenu == null || _trayMenu.Width <= 0 || _trayMenu.Height <= 0) return;
                using (GraphicsPath path = TrayMenuRenderer.RoundRect(new Rectangle(0, 0, _trayMenu.Width, _trayMenu.Height), 12))
                {
                    Region old = _trayMenu.Region;
                    _trayMenu.Region = new Region(path);
                    if (old != null) old.Dispose();
                }
            }
            catch { }
        }

        private void UpdateTrayText()
        {
            if (_tray == null) return;
            try
            {
                ulong total, avail; int load;
                SignatureInspector.ReadSystemMemory(out total, out avail, out load);
                ProfileDef def = Profiles.Get(_app.Store.Config.ActiveProfile);
                string text;
                if (total == 0)
                {
                    text = "Headroom - more RAM for your game";
                }
                else
                {
                    int pct = (int)Math.Round(avail * 100.0 / total);
                    if (pct < 0) pct = 0;
                    if (pct > 100) pct = 100;
                    string gb = (avail / 1073741824.0).ToString("0.0");
                    text = "Headroom - " + def.Name + " - " + pct + "% RAM free (" + gb + " GB)";
                }
                if (text.Length > 63) text = text.Substring(0, 63);
                _tray.Text = text;
            }
            catch { }
        }

        private void SetProfileFromTray(string id)
        {
            try
            {
                Dictionary<string, object> p = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                p["profileId"] = id;
                _app.Handle("profile.set", p);
                ProfileDef def = Profiles.Get(id);
                UpdateTrayChecks();
                UpdateTrayText();
                if (_webReady) PostEvent(new JObj().Set("event", "ui.command").Set("data", new JObj().Set("command", "profileChanged").Set("profile", def.Id)));
                try { _tray.ShowBalloonTip(1800, def.Name + " profile on", def.Tagline, ToolTipIcon.None); } catch { }
            }
            catch (Exception ex) { try { _app.Store.Log("Tray profile switch failed: " + ex.Message); } catch { } }
        }

        private void BuildTray()
        {
            _windowIcon = LoadLogoIcon(SystemInformation.IconSize);
            if (_windowIcon != null) Icon = _windowIcon;
            _trayIcon = LoadLogoIcon(SystemInformation.SmallIconSize);
            if (_trayIcon == null) _trayIcon = _windowIcon;
            _tray = new NotifyIcon();
            if (_trayIcon != null) _tray.Icon = _trayIcon;
            _tray.Text = "Headroom - more RAM for your game";
            _tray.Visible = true;

            _trayMenu = new ContextMenuStrip();
            _trayMenu.Renderer = new TrayMenuRenderer();
            _trayMenu.BackColor = Color.FromArgb(15, 20, 23);
            _trayMenu.ForeColor = Color.FromArgb(242, 245, 239);
            try { _trayMenu.Font = new Font("Segoe UI", 9f, FontStyle.Regular); } catch { }
            _trayMenu.ShowImageMargin = false;
            _trayMenu.ShowCheckMargin = true;
            _trayMenu.ShowItemToolTips = true;
            _trayMenu.Padding = new Padding(4, 6, 4, 6);
            _trayMenu.DropShadowEnabled = true;

            ToolStripLabel header = new ToolStripLabel("OPTIMIZATION PROFILE");
            header.ForeColor = Color.FromArgb(116, 128, 135);
            try { header.Font = new Font("Segoe UI", 7.5f, FontStyle.Bold); } catch { }
            header.Margin = new Padding(10, 4, 0, 4);
            _trayMenu.Items.Add(header);

            foreach (ProfileDef def in Profiles.All)
            {
                ToolStripMenuItem item = new ToolStripMenuItem(def.Name);
                item.Tag = def.Id;
                item.ToolTipText = def.Tagline;
                item.Click += delegate(object s, EventArgs e)
                {
                    ToolStripMenuItem mi = s as ToolStripMenuItem;
                    if (mi != null) SetProfileFromTray(Convert.ToString(mi.Tag));
                };
                _trayMenu.Items.Add(item);
            }

            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add("Open Headroom", null, delegate { ShowFromTray(false); });
            _trayMenu.Items.Add("Restore parked apps and open", null, delegate { ShowFromTray(true); });
            _trayMenu.Items.Add(new ToolStripSeparator());
            _overlayMenuItem = new ToolStripMenuItem("In-game overlay");
            _overlayMenuItem.Checked = _app.Store.Config.OverlayEnabled;
            _overlayMenuItem.Click += delegate
            {
                bool on = !_app.Store.Config.OverlayEnabled;
                _app.Store.Config.OverlayEnabled = on;
                _app.Store.Save();
                if (_overlayMenuItem != null) _overlayMenuItem.Checked = on;
                RefreshOverlay();
            };
            _trayMenu.Items.Add(_overlayMenuItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add("Exit Headroom", null, delegate { Close(); });
            _trayMenu.Opening += delegate
            {
                UpdateTrayChecks();
                UpdateTrayText();
                if (_overlayMenuItem != null) _overlayMenuItem.Checked = _app.Store.Config.OverlayEnabled;
            };
            _trayMenu.Opened += delegate { ApplyTrayRegion(); };
            _tray.ContextMenuStrip = _trayMenu;
            _tray.DoubleClick += delegate { ShowFromTray(false); };

            UpdateTrayChecks();
            UpdateTrayText();
            _trayTimer = new System.Windows.Forms.Timer();
            _trayTimer.Interval = 4000;
            _trayTimer.Tick += delegate { UpdateTrayText(); };
            _trayTimer.Start();
        }

        private void HideToTray(bool notify)
        {
            if (_webReady) PostEvent(new JObj().Set("event", "ui.command").Set("data", new JObj().Set("command", "hostHidden")));
            ShowInTaskbar = false;
            Hide();
            if (notify && _tray != null)
            {
                try { _tray.ShowBalloonTip(2600, "Headroom is watching", "Your parked apps are ready to restore. Double-click the tray icon when you finish playing.", ToolTipIcon.None); } catch { }
            }
        }

        private void ShowFromTray(bool restoreCommand)
        {
            ShowInTaskbar = true;
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            if (_webReady) PostEvent(new JObj().Set("event", "ui.command").Set("data", new JObj().Set("command", "hostShown")));
            if (restoreCommand)
            {
                if (_webReady) PostEvent(new JObj().Set("event", "ui.command").Set("data", new JObj().Set("command", "restoreSession")));
                else _pendingRestoreCommand = true;
            }
        }

        private void OnFormClosed(object sender, FormClosedEventArgs e)
        {
            try { if (_overlay != null) { _overlay.Dispose(); _overlay = null; } } catch { }
            try { if (_trayTimer != null) { _trayTimer.Stop(); _trayTimer.Dispose(); } } catch { }
            try { if (_trayMenu != null) _trayMenu.Dispose(); } catch { }
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
            try { if (_trayIcon != null) _trayIcon.Dispose(); } catch { }
            try { if (_windowIcon != null && !object.ReferenceEquals(_windowIcon, _trayIcon)) _windowIcon.Dispose(); } catch { }
        }

        // ------------------------------------------------------------------ Bridge

        private void PostEvent(JObj ev)
        {
            if (ev == null) return;
            try
            {
                if (InvokeRequired) { BeginInvoke(new Action(delegate { PostEvent(ev); })); return; }
                if (_web != null && _web.CoreWebView2 != null)
                    _web.CoreWebView2.PostWebMessageAsJson(JsonUtil.Serialize(ev));
            }
            catch { }
        }

        private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string id = "";
            try
            {
                Dictionary<string, object> req = JsonUtil.DeserializeDict(e.WebMessageAsJson);
                id = JsonUtil.Str(req, "id", "");
                string method = JsonUtil.Str(req, "method", "");
                Dictionary<string, object> p = JsonUtil.Dict(req.ContainsKey("params") ? req["params"] : null);
                if (_app.TryHandleAsync(method, p,
                    delegate(JObj asyncResult) { RespondAsync(id, true, asyncResult, null); },
                    delegate(ApiException asyncError) { RespondAsync(id, false, null, new JObj().Set("code", asyncError.Code).Set("message", asyncError.Message)); }))
                    return;
                JObj result = _app.Handle(method, p);
                Respond(id, true, result, null);
                if (method.StartsWith("session.", StringComparison.Ordinal) || method == "settings.update") RefreshOverlay();
            }
            catch (ApiException ex)
            {
                Respond(id, false, null, new JObj().Set("code", ex.Code).Set("message", ex.Message));
            }
            catch (Exception ex)
            {
                _app.Store.Log("Bridge error: " + ex);
                Respond(id, false, null, new JObj().Set("code", "internal").Set("message", "Something went wrong: " + ex.Message));
            }
        }

        private void Respond(string id, bool ok, JObj result, JObj error)
        {
            try
            {
                JObj resp = new JObj().Set("id", id).Set("ok", ok).Set("result", result).Set("error", error);
                if (_web != null && _web.CoreWebView2 != null)
                    _web.CoreWebView2.PostWebMessageAsJson(JsonUtil.Serialize(resp));
            }
            catch { }
        }

        /// <summary>Replies to a request from any thread. WebView2 calls must run on the window thread.</summary>
        private void RespondAsync(string id, bool ok, JObj result, JObj error)
        {
            try
            {
                if (IsDisposed) return;
                if (InvokeRequired) { BeginInvoke(new Action(delegate { RespondAsync(id, ok, result, error); })); return; }
                Respond(id, ok, result, error);
            }
            catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // Start the overlay check at launch too, so a saved session that is still playing gets its panel after a restart.
            RefreshOverlay();
        }

        /// <summary>Asks the in-game overlay to re-check the session (it shows itself once the game process is running).</summary>
        private void RefreshOverlay()
        {
            try
            {
                if (_overlay == null || _overlay.IsDisposed) _overlay = new OverlayForm(_app);
                _overlay.RefreshSession();
            }
            catch { }
        }

        private JObj HandleExtra(string method, Dictionary<string, object> p)
        {
            switch (method)
            {
                case "window.minimize":
                    WindowState = FormWindowState.Minimized;
                    return new JObj().Set("ok", true);
                case "window.toggleMaximize":
                    ToggleMaximize();
                    return new JObj().Set("maximized", WindowState == FormWindowState.Maximized);
                case "window.close":
                    BeginInvoke(new Action(delegate { Close(); }));
                    return new JObj().Set("ok", true);
                case "window.beginDrag":
                    SignatureInspector.ReleaseCapture();
                    SignatureInspector.SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
                    return new JObj().Set("ok", true);
                case "window.beginResize":
                    BeginNativeResize(JsonUtil.Str(p, "edge", ""));
                    return new JObj().Set("ok", true);
                case "window.hideToTray":
                    BeginInvoke(new Action(delegate { HideToTray(true); }));
                    return new JObj().Set("ok", true);
                case "window.show":
                    ShowFromTray(false);
                    return new JObj().Set("ok", true);
                case "window.state":
                    return new JObj().Set("maximized", WindowState == FormWindowState.Maximized).Set("debug", _debug);
                case "app.pickFile":
                    return PickFile(false);
                case "app.pickExecutable":
                    return PickFile(true);
                case "app.openExternal":
                    return OpenExternal(JsonUtil.Str(p, "url", ""));
                default:
                    return null;
            }
        }

        private void ToggleMaximize()
        {
            if (WindowState == FormWindowState.Maximized)
            {
                WindowState = FormWindowState.Normal;
            }
            else
            {
                MaximizedBounds = Screen.FromControl(this).WorkingArea;
                WindowState = FormWindowState.Maximized;
            }
        }

        private void BeginNativeResize(string edge)
        {
            if (WindowState != FormWindowState.Normal) return;
            int code = 0;
            switch (edge)
            {
                case "left": code = 10; break;
                case "right": code = 11; break;
                case "top": code = 12; break;
                case "topleft": code = 13; break;
                case "topright": code = 14; break;
                case "bottom": code = 15; break;
                case "bottomleft": code = 16; break;
                case "bottomright": code = 17; break;
            }
            if (code == 0) return;
            SignatureInspector.ReleaseCapture();
            SignatureInspector.SendMessage(Handle, 0xA1, (IntPtr)code, IntPtr.Zero);
        }

        private JObj PickFile(bool executableOnly)
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = executableOnly ? "Choose a game program" : "Choose a file to scan";
                dlg.Filter = executableOnly ? "Game programs (*.exe)|*.exe" : "All files (*.*)|*.*";
                dlg.CheckFileExists = true;
                dlg.Multiselect = false;
                dlg.RestoreDirectory = true;
                if (executableOnly)
                {
                    try { dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); } catch { }
                }
                DialogResult r = dlg.ShowDialog(this);
                return new JObj().Set("path", r == DialogResult.OK ? dlg.FileName : "").Set("cancelled", r != DialogResult.OK);
            }
        }

        private static readonly string[] AllowedExternalHosts = new string[] {
            "www.virustotal.com", "virustotal.com", "docs.virustotal.com", "support.microsoft.com",
            "www.microsoft.com", "learn.microsoft.com", "go.microsoft.com"
        };

        private JObj OpenExternal(string url)
        {
            if (!TryOpenExternal(url)) throw new ApiException("blocked_link", "Headroom only opens trusted security and support links.");
            return new JObj().Set("opened", true);
        }

        private bool TryOpenExternal(string url)
        {
            try
            {
                Uri uri;
                if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out uri)) return false;
                if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return false;
                string host = uri.Host.ToLowerInvariant();
                bool ok = false;
                foreach (string h in AllowedExternalHosts) { if (host == h) { ok = true; break; } }
                if (!ok) return false;
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = uri.AbsoluteUri;
                psi.UseShellExecute = true;
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }
    }
}

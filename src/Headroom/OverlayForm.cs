using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Headroom
{
    /// <summary>
    /// Small click-through panel that shows RAM, CPU, and VRAM while a game started from Headroom is running.
    /// Metrics are sampled on a worker thread and the window only paints the latest sample, so the overlay never blocks the game or the main window.
    /// </summary>
    internal sealed class OverlayForm : Form
    {
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private const int W = 384;
        private const int H = 88;
        private readonly float _s = 1f;

        private sealed class Sample
        {
            public bool SessionActive = false;
            public bool GameRunning = false;
            public string GameName = "";
            public int RamPct = 0;
            public string RamSub = "";
            public double CpuPct = 0;
            public bool CpuReady = false;
            public string CpuSub = "";
            public string VramValue = "—";
            public string VramSub = "";
        }

        private readonly HeadroomApp _app;
        private readonly System.Threading.Timer _timer;
        private readonly bool _ownFonts;
        private readonly Font _fontHead;
        private readonly Font _fontGame;
        private readonly Font _fontLabel;
        private readonly Font _fontValue;
        private readonly Font _fontSub;
        private volatile Sample _sample = new Sample();
        private int _busy = 0;
        private int _missTicks = 0;
        private bool _disposed = false;

        // CPU sampling state (worker thread only).
        private ulong _prevIdle, _prevKernel, _prevUser;
        private bool _hasTimes = false;
        private double _lastCpu = 0;

        // VRAM counters (worker thread only). Only the adapter that matches the game GPU is read.
        private PerformanceCounter[] _vramCounters = null;
        private int _vramSetupAttempts = 0;
        private DateTime _vramNextSetup = DateTime.MinValue;
        private string _vramLuidPrefix = null;
        private DateTime _vramStamp = DateTime.MinValue;
        private long _vramUsed = -1;

        public OverlayForm(HeadroomApp app)
        {
            _app = app;
            Text = "Headroom overlay";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Opacity = 0.94;
            BackColor = Color.FromArgb(15, 20, 23);
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            // Scale the panel with the screen DPI so it stays readable on high-DPI displays; all drawing uses 384 x 88 base units.
            try
            {
                using (Graphics gg = Graphics.FromHwnd(IntPtr.Zero)) { if (gg.DpiX > 0) _s = Math.Max(1f, Math.Min(3f, gg.DpiX / 96f)); }
            }
            catch { _s = 1f; }
            Size = new Size((int)Math.Round(W * _s), (int)Math.Round(H * _s));
            using (GraphicsPath path = RoundRect(new RectangleF(0, 0, Width, Height), 14 * _s))
                Region = new Region(path);
            try
            {
                // Pixel-unit fonts: the paint transform scales them with the panel, so sizes are DPI independent.
                _fontHead = new Font("Segoe UI", 10f, FontStyle.Bold, GraphicsUnit.Pixel);
                _fontGame = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel);
                _fontLabel = new Font("Segoe UI", 9.5f, FontStyle.Bold, GraphicsUnit.Pixel);
                _fontValue = new Font("Segoe UI", 20.5f, FontStyle.Bold, GraphicsUnit.Pixel);
                _fontSub = new Font("Segoe UI", 10f, FontStyle.Regular, GraphicsUnit.Pixel);
                _ownFonts = true;
            }
            catch
            {
                _fontHead = SystemFonts.DefaultFont; _fontGame = SystemFonts.DefaultFont; _fontLabel = SystemFonts.DefaultFont;
                _fontValue = SystemFonts.DefaultFont; _fontSub = SystemFonts.DefaultFont;
                _ownFonts = false;
            }
            _timer = new System.Threading.Timer(Tick, null, 20, 1000);
        }

        /// <summary>Mouse clicks pass through the panel and it never takes focus from the game.</summary>
        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        /// <summary>Asks for a fresh sample right now (for example after a session starts or ends).</summary>
        public void RefreshSession()
        {
            if (_disposed) return;
            try { ThreadPool.QueueUserWorkItem(Tick); } catch { }
        }

        protected override void OnPaintBackground(PaintEventArgs e) { /* Painted in OnPaint. */ }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.ScaleTransform(_s, _s);
            Color text = Color.FromArgb(242, 245, 239);
            Color muted = Color.FromArgb(116, 128, 135);
            Color soft = Color.FromArgb(154, 166, 172);
            Color lime = Color.FromArgb(205, 245, 100);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(15, 20, 23))) g.FillRectangle(bg, 0, 0, W, H);
            using (GraphicsPath path = RoundRect(new RectangleF(0.5f, 0.5f, W - 1, H - 1), 14))
            using (Pen pen = new Pen(Color.FromArgb(48, 61, 68), 1f))
                g.DrawPath(pen, path);

            Sample s = _sample;
            using (SolidBrush dot = new SolidBrush(lime)) g.FillEllipse(dot, 16, 13, 7, 7);
            using (SolidBrush b = new SolidBrush(muted)) g.DrawString("HEADROOM", _fontHead, b, 28, 10.5f);
            float headW = g.MeasureString("HEADROOM", _fontHead).Width;
            if (!string.IsNullOrEmpty(s.GameName))
            {
                using (SolidBrush b = new SolidBrush(text)) g.DrawString("·  " + ShortGameName(s.GameName), _fontGame, b, 28 + headW, 9.5f);
            }
            else
            {
                using (SolidBrush b = new SolidBrush(muted)) g.DrawString("·  IN-GAME", _fontHead, b, 28 + headW, 10.5f);
            }
            using (Pen sep = new Pen(Color.FromArgb(27, 36, 41), 1f)) g.DrawLine(sep, 14, 28, W - 14, 28);

            DrawMetric(g, 16, "RAM", s.RamPct + "%", s.RamSub, lime, muted, soft);
            DrawMetric(g, 140, "CPU", s.CpuReady ? Math.Round(s.CpuPct).ToString("0") + "%" : "—", s.CpuSub, lime, muted, soft);
            DrawMetric(g, 258, "VRAM", s.VramValue, s.VramSub, lime, muted, soft);
        }

        private void DrawMetric(Graphics g, int x, string label, string value, string sub, Color lime, Color muted, Color soft)
        {
            using (SolidBrush lb = new SolidBrush(muted)) g.DrawString(label, _fontLabel, lb, x, 35);
            using (SolidBrush vb = new SolidBrush(lime)) g.DrawString(value, _fontValue, vb, x - 1, 45);
            if (!string.IsNullOrEmpty(sub))
            {
                using (SolidBrush sb = new SolidBrush(soft)) g.DrawString(sub, _fontSub, sb, x, 71);
            }
        }

        private static string ShortGameName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            name = name.Trim();
            if (name.Length <= 26) return name;
            return name.Substring(0, 25).TrimEnd() + "…";
        }

        // ------------------------------------------------------------------ Sampling (worker thread)

        private void Tick(object state)
        {
            if (_disposed) return;
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            try { BuildSample(); }
            catch { }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        private void BuildSample()
        {
            Sample s = new Sample();
            SessionState session = null;
            bool enabled = true;
            try
            {
                session = _app.Store.Config.Session;
                enabled = _app.Store.Config.OverlayEnabled;
            }
            catch { }
            GameInfo game = null;
            if (enabled && session != null && session.LaunchRequestedAtMs > 0 && !string.IsNullOrEmpty(session.GameId))
            {
                try { game = _app.Library.Find(session.GameId); } catch { }
            }
            if (game == null)
            {
                // Overlay is off or no launched session is active: skip every counter read and hide.
                _hasTimes = false;
                _sample = s;
                Action<Action> idle = _app.RunOnUi;
                if (idle != null)
                {
                    idle(delegate
                    {
                        if (_disposed || IsDisposed) return;
                        ApplyVisibility();
                    });
                }
                return;
            }
            s.SessionActive = true;
            s.GameName = game.Name;

            ulong total, avail; int load;
            SignatureInspector.ReadSystemMemory(out total, out avail, out load);
            if (total > 0)
            {
                int pct = (int)Math.Round((total > avail ? total - avail : 0) * 100.0 / total);
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                s.RamPct = pct;
                s.RamSub = FormatGb((long)avail) + " free";
            }
            else
            {
                s.RamSub = "RAM unavailable";
            }

            double cpu;
            bool cpuReady = SampleCpu(out cpu);
            s.CpuPct = cpu;
            s.CpuReady = cpuReady;
            HardwareInfo hw = null;
            try { hw = _app.Hardware; } catch { }
            s.CpuSub = hw != null && hw.Cores > 0 ? hw.Cores + " threads" : "";

            long used, vramTotal;
            ReadVram(out used, out vramTotal);
            if (used >= 0)
            {
                s.VramValue = FormatGb(used);
                s.VramSub = vramTotal > 0 ? "of " + FormatGb(vramTotal) : "used";
            }
            else
            {
                s.VramValue = "—";
                s.VramSub = vramTotal > 0 ? "of " + FormatGb(vramTotal) : "not available";
            }

            s.GameRunning = game != null && IsGameRunning(game);
            _sample = s;

            Action<Action> ui = _app.RunOnUi;
            if (ui != null)
            {
                ui(delegate
                {
                    if (_disposed || IsDisposed) return;
                    ApplyVisibility();
                    Invalidate();
                });
            }
        }

        private bool SampleCpu(out double percent)
        {
            percent = _lastCpu;
            ulong idle, kernel, user;
            if (!SignatureInspector.ReadSystemTimes(out idle, out kernel, out user)) return false;
            bool ready = false;
            if (_hasTimes)
            {
                ulong dIdle = idle - _prevIdle;
                ulong dKernel = kernel - _prevKernel;
                ulong dUser = user - _prevUser;
                ulong total = dKernel + dUser;
                if (total > 0 && dIdle <= total)
                {
                    double busy = (double)(total - dIdle);
                    _lastCpu = Math.Round(Math.Min(100.0, Math.Max(0.0, busy / total * 100.0)), 1);
                    ready = true;
                }
            }
            _prevIdle = idle; _prevKernel = kernel; _prevUser = user; _hasTimes = true;
            percent = _lastCpu;
            return ready;
        }

        private void ReadVram(out long usedBytes, out long totalBytes)
        {
            usedBytes = -1; totalBytes = 0;
            GpuInfo gameGpu = null;
            HardwareInfo hw = null;
            try { hw = _app.Hardware; } catch { }
            if (hw != null)
            {
                gameGpu = GameGpu(hw);
                if (gameGpu != null) totalBytes = gameGpu.VramBytes;
            }
            try
            {
                if (_vramCounters != null && (DateTime.UtcNow - _vramStamp).TotalMilliseconds < 950) { usedBytes = _vramUsed; return; }
                _vramStamp = DateTime.UtcNow;
                if (_vramCounters == null)
                {
                    if (DateTime.UtcNow < _vramNextSetup || _vramSetupAttempts >= 4) { _vramUsed = -1; usedBytes = -1; return; }
                    _vramSetupAttempts++;
                    _vramNextSetup = DateTime.UtcNow.AddSeconds(4);
                    SetupVramCounters(gameGpu);
                    if (_vramCounters == null) { _vramUsed = -1; usedBytes = -1; return; }
                }
                long sum = 0;
                foreach (PerformanceCounter pc in _vramCounters)
                {
                    try
                    {
                        float v = pc.NextValue();
                        if (v > 0) sum += (long)v;
                    }
                    catch { }
                }
                _vramUsed = sum;
                usedBytes = sum;
            }
            catch
            {
                _vramUsed = -1;
                usedBytes = -1;
            }
        }

        /// <summary>Binds the "GPU Adapter Memory" counters to the adapter that matches the game GPU (by LUID), with bounded retries.</summary>
        private void SetupVramCounters(GpuInfo gameGpu)
        {
            try
            {
                if (_vramLuidPrefix == null)
                {
                    string gpuName = gameGpu != null ? gameGpu.Name : "";
                    long gpuVram = gameGpu != null ? gameGpu.VramBytes : 0;
                    _vramLuidPrefix = GameGpuLuidPrefix(gpuName, gpuVram);
                }
                bool allAdapters = _vramLuidPrefix == "";
                string[] names = null;
                try { names = new PerformanceCounterCategory("GPU Adapter Memory").GetInstanceNames(); } catch { names = null; }
                if (names == null) return;
                List<PerformanceCounter> list = new List<PerformanceCounter>();
                foreach (string inst in names)
                {
                    if (!allAdapters && inst.IndexOf(_vramLuidPrefix, StringComparison.OrdinalIgnoreCase) != 0) continue;
                    try { list.Add(new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", inst, true)); } catch { }
                }
                if (list.Count > 0) _vramCounters = list.ToArray();
            }
            catch { }
        }

        private static GpuInfo GameGpu(HardwareInfo hw)
        {
            GpuInfo best = null;
            foreach (GpuInfo g in hw.Gpus)
            {
                if (g.VramBytes <= 0) continue;
                bool better = best == null
                    || (g.Kind == "discrete" && best.Kind != "discrete")
                    || (g.Kind == best.Kind && g.VramBytes > best.VramBytes);
                if (better) best = g;
            }
            return best;
        }

        // ------------------------------------------------------------------ DXGI adapter LUID lookup

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DxgiAdapterDesc1
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public uint VendorId;
            public uint DeviceId;
            public uint SubSysId;
            public uint Revision;
            public UIntPtr DedicatedVideoMemory;
            public UIntPtr DedicatedSystemMemory;
            public UIntPtr SharedSystemMemory;
            public uint LuidLow;
            public int LuidHigh;
            public uint Flags;
        }

        [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDxgiFactory1
        {
            void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
            void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
            [PreserveSig] int EnumAdapters1(uint adapter, out IDxgiAdapter1 ppAdapter);
            [PreserveSig] int IsCurrent();
        }

        [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDxgiAdapter1
        {
            void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
            void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
            [PreserveSig] int GetDesc1(out DxgiAdapterDesc1 desc);
        }

        [DllImport("dxgi.dll")]
        private static extern int CreateDXGIFactory1(ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IDxgiFactory1 factory);

        /// <summary>Instance-name prefix (luid_0xHIGH_0xLOW_) of the adapter that matches the game GPU, or "" when it cannot be matched.</summary>
        private static string GameGpuLuidPrefix(string gameGpuName, long gameVramBytes)
        {
            try
            {
                Guid iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
                IDxgiFactory1 factory = null;
                if (CreateDXGIFactory1(ref iid, out factory) != 0 || factory == null) return "";
                try
                {
                    string wanted = (gameGpuName ?? "").Trim().ToLowerInvariant();
                    string best = "";
                    int bestScore = 0;
                    for (uint i = 0; i < 16; i++)
                    {
                        IDxgiAdapter1 adapter = null;
                        int hr = factory.EnumAdapters1(i, out adapter);
                        if (hr != 0 || adapter == null) break;
                        try
                        {
                            DxgiAdapterDesc1 d;
                            if (adapter.GetDesc1(out d) != 0) continue;
                            if ((d.Flags & 2) != 0) continue; // software adapter
                            long vram = (long)(ulong)d.DedicatedVideoMemory;
                            if (vram <= 0) continue;
                            string desc = (d.Description ?? "").Trim().ToLowerInvariant();
                            bool nameExact = wanted != "" && desc == wanted;
                            bool namePart = wanted != "" && !nameExact && (desc.IndexOf(wanted) >= 0 || wanted.IndexOf(desc) >= 0);
                            bool vramMatch = gameVramBytes > 0 && Math.Abs(vram - gameVramBytes) <= Math.Max(64L * 1024 * 1024, gameVramBytes / 50);
                            if (!nameExact && !namePart && !vramMatch) continue;
                            int score = (nameExact ? 100 : (namePart ? 60 : 0)) + (vramMatch ? 40 : 0) + (vram >= 1073741824L ? 10 : 0);
                            if (score > bestScore)
                            {
                                bestScore = score;
                                best = "luid_0x" + ((uint)d.LuidHigh).ToString("X8") + "_0x" + d.LuidLow.ToString("X8") + "_";
                            }
                        }
                        catch { }
                        finally { try { Marshal.ReleaseComObject(adapter); } catch { } }
                    }
                    return best;
                }
                finally { try { Marshal.ReleaseComObject(factory); } catch { } }
            }
            catch { return ""; }
        }

        private static string FormatGb(long bytes)
        {
            return (bytes / 1073741824.0).ToString("0.0") + " GB";
        }

        private static bool IsGameRunning(GameInfo game)
        {
            List<string> names = PerformanceCenter.GameProcessNames(game);
            foreach (string name in names)
            {
                try
                {
                    Process[] procs = Process.GetProcessesByName(name);
                    bool found = procs.Length > 0;
                    foreach (Process p in procs) { try { p.Dispose(); } catch { } }
                    if (found) return true;
                }
                catch { }
            }
            return false;
        }

        // ------------------------------------------------------------------ Visibility (UI thread)

        private void ApplyVisibility()
        {
            Sample s = _sample;
            if (!s.SessionActive)
            {
                _missTicks = 0;
                if (Visible) Hide();
                return;
            }
            if (s.GameRunning)
            {
                _missTicks = 0;
                if (!Visible) ShowOverlay();
            }
            else if (Visible)
            {
                _missTicks++;
                if (_missTicks >= 3) Hide();
            }
        }

        private void ShowOverlay()
        {
            try
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.Right - Width - (int)Math.Round(18 * _s), wa.Top + (int)Math.Round(18 * _s));
                Show();
                TopMost = true;
            }
            catch { }
        }

        private static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2;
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

        protected override void Dispose(bool disposing)
        {
            _disposed = true;
            if (disposing)
            {
                try { if (_timer != null) _timer.Dispose(); } catch { }
                try
                {
                    if (_vramCounters != null)
                    {
                        foreach (PerformanceCounter pc in _vramCounters) { try { pc.Dispose(); } catch { } }
                        _vramCounters = null;
                    }
                }
                catch { }
                if (_ownFonts)
                {
                    try { _fontHead.Dispose(); } catch { }
                    try { _fontGame.Dispose(); } catch { }
                    try { _fontLabel.Dispose(); } catch { }
                    try { _fontValue.Dispose(); } catch { }
                    try { _fontSub.Dispose(); } catch { }
                }
            }
            base.Dispose(disposing);
        }
    }
}

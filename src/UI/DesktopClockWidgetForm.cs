using System;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using UltimateAlarm.Core;

namespace UltimateAlarm.UI
{
    internal sealed class DesktopClockWidgetForm : Form
    {
        private DesktopWidgetConfig _config;
        private DateTime _currentNow;
        private WeatherSnapshot _weather;
        private string _nextAlarmText = "";
        private bool _isRinging;
        private string _ringingLabel = "";

        private bool _hovered;
        private bool _dragging;
        private Point _dragStartMouse;
        private Point _dragStartForm;
        private bool _reorderingZOrder;
        private string _lastRenderKey = "";
        private System.Windows.Forms.Timer _zOrderTimer;

        private ContextMenuStrip _menu;
        private ToolStripMenuItem _miLock;
        private ToolStripMenuItem _miTopMost;
        private ToolStripMenuItem _mi24h;
        private ToolStripMenuItem _miSeconds;
        private ToolStripMenuItem _miWeather;

        public event Action<DesktopWidgetConfig> ConfigChanged;
        public event Action RequestOpenApp;
        public event Action RequestOpenSettings;
        public event Action RequestOpenChallenge;
        public event Action RequestRefreshWeather;

        public DesktopClockWidgetForm(DesktopWidgetConfig initialConfig)
        {
            _config = initialConfig != null ? initialConfig.Clone() : new DesktopWidgetConfig();
            _config.Sanitize();
            _currentNow = DateTime.Now;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            ControlBox = false;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            Text = "UltimateAlarm Desktop Clock";

            BuildContextMenu();

            _zOrderTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _zOrderTimer.Tick += delegate
            {
                if (Visible && _config != null && !_config.AlwaysOnTop)
                {
                    EnsureDesktopZOrder();
                }
            };
            _zOrderTimer.Start();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
                if (_config != null)
                {
                    if (_config.Locked && _config.ClickThroughWhenLocked)
                    {
                        cp.ExStyle |= NativeMethods.WS_EX_TRANSPARENT;
                    }
                    if (_config.AlwaysOnTop)
                    {
                        cp.ExStyle |= NativeMethods.WS_EX_TOPMOST;
                    }
                }
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)NativeMethods.MA_NOACTIVATE;
                return;
            }

            if (m.Msg == NativeMethods.WM_WINDOWPOSCHANGING && _config != null && !_config.AlwaysOnTop && !_reorderingZOrder)
            {
                try
                {
                    NativeMethods.WINDOWPOS wp = (NativeMethods.WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(NativeMethods.WINDOWPOS));
                    if ((wp.flags & NativeMethods.SWP_NOZORDER) == 0 &&
                        (wp.hwndInsertAfter == NativeMethods.HWND_TOP || wp.hwndInsertAfter == NativeMethods.HWND_TOPMOST))
                    {
                        wp.flags |= NativeMethods.SWP_NOZORDER;
                        Marshal.StructureToPtr(wp, m.LParam, false);
                    }
                }
                catch { }
            }

            base.WndProc(ref m);

            if (m.Msg == NativeMethods.WM_DISPLAYCHANGE)
            {
                ClampToVirtualScreen();
            }
        }

        public void ApplyConfig(DesktopWidgetConfig cfg)
        {
            _config = cfg != null ? cfg.Clone() : new DesktopWidgetConfig();
            _config.Sanitize();

            ApplyExStyleFlags();
            _lastRenderKey = "";
            RenderIfNeeded(true);
            PositionFromConfig();
            EnsureDesktopZOrder();
        }

        public void UpdateLiveData(DateTime now, WeatherSnapshot weather, string nextAlarmText, bool isRinging, string ringingLabel)
        {
            _currentNow = now;
            _weather = weather;
            _nextAlarmText = nextAlarmText ?? "";
            _isRinging = isRinging;
            _ringingLabel = ringingLabel ?? "";

            RenderIfNeeded(false);
        }

        public void RefreshTheme()
        {
            _lastRenderKey = "";
            RenderIfNeeded(true);
            if (_menu != null)
            {
                _menu.Renderer = new WidgetMenuRenderer();
                _menu.BackColor = UiTheme.BgMenu;
                _menu.ForeColor = UiTheme.TextPrimary;
            }
        }

        public void CenterOnDesktop(bool saveChange)
        {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            int targetX = area.Left + Math.Max(0, (area.Width - Width) / 2);
            int targetY = area.Top + Math.Max(32, (int)Math.Round(area.Height * 0.14));
            Location = new Point(targetX, targetY);
            ClampToVirtualScreen();

            _config.HasCustomPosition = true;
            _config.PosX = Left;
            _config.PosY = Top;

            if (saveChange && ConfigChanged != null)
            {
                ConfigChanged(_config.Clone());
            }
        }

        private void PositionFromConfig()
        {
            if (_config != null && _config.HasCustomPosition)
            {
                Location = new Point(_config.PosX, _config.PosY);
                ClampToVirtualScreen();
            }
            else
            {
                CenterOnDesktop(false);
            }
        }

        private void ClampToVirtualScreen()
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            if (vs.Width <= 0 || vs.Height <= 0) return;

            int minVisible = 48;
            int maxX = vs.Right - Math.Min(Width, minVisible);
            int minX = vs.Left - Math.Max(0, Width - minVisible);
            int maxY = vs.Bottom - Math.Min(Height, minVisible);
            int minY = vs.Top;

            int nx = Math.Max(minX, Math.Min(maxX, Left));
            int ny = Math.Max(minY, Math.Min(maxY, Top));
            if (nx != Left || ny != Top)
            {
                Location = new Point(nx, ny);
            }
        }

        private void ApplyExStyleFlags()
        {
            if (!IsHandleCreated) return;
            int exStyle = NativeMethods.GetWindowLong(Handle, NativeMethods.GWL_EXSTYLE);
            exStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;

            if (_config != null && _config.Locked && _config.ClickThroughWhenLocked)
            {
                exStyle |= NativeMethods.WS_EX_TRANSPARENT;
            }
            else
            {
                exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
            }

            NativeMethods.SetWindowLong(Handle, NativeMethods.GWL_EXSTYLE, exStyle);
            NativeMethods.SetWindowPos(
                Handle,
                IntPtr.Zero,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);

            EnsureDesktopZOrder();
        }

        private void RenderIfNeeded(bool force)
        {
            if (_config == null || IsDisposed) return;

            string timeSig = _config.ShowSeconds
                ? _currentNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
                : _currentNow.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);

            string weatherSig = (_config.ShowWeather && _weather != null && _weather.HasData)
                ? (_weather.WeatherCode.ToString(CultureInfo.InvariantCulture) + ":" + _weather.IsDay + ":" + _weather.FormatTemperature(_config.TempUnit))
                : "none";

            string key = string.Join("|", new string[]
            {
                timeSig,
                _config.Use24Hour ? "24" : "12",
                _config.ShowDate ? "D1" : "D0",
                weatherSig,
                _config.ShowNextAlarm ? _nextAlarmText : "",
                _isRinging ? ("R:" + _ringingLabel) : "R0",
                _config.Style,
                _config.FontStyle,
                _config.ColorMode,
                _config.ScalePercent.ToString(CultureInfo.InvariantCulture),
                _config.OpacityPercent.ToString(CultureInfo.InvariantCulture),
                (_hovered && !_config.Locked) ? "H1" : "H0",
                _config.Locked ? "L1" : "L0",
                UiTheme.CurrentThemeId ?? "Default"
            });

            if (!force && string.Equals(key, _lastRenderKey, StringComparison.Ordinal))
            {
                return;
            }
            _lastRenderKey = key;

            bool showCue = _hovered && !_config.Locked;
            using (Bitmap bmp = DesktopClockRenderer.RenderWidgetBitmap(
                _config,
                _currentNow,
                _weather,
                _nextAlarmText,
                _isRinging,
                _ringingLabel,
                showCue,
                true,
                0f))
            {
                int oldW = Width;
                int oldH = Height;
                PushBitmapToLayeredWindow(bmp);
                if ((oldW != bmp.Width || oldH != bmp.Height) && _config != null && !_config.HasCustomPosition)
                {
                    CenterOnDesktop(false);
                }
            }
        }

        private void PushBitmapToLayeredWindow(Bitmap bmp)
        {
            if (!IsHandleCreated || bmp == null) return;

            Size = new Size(bmp.Width, bmp.Height);
            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;

            try
            {
                hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);

                NativeMethods.POINT ptDst = new NativeMethods.POINT { x = Left, y = Top };
                NativeMethods.SIZE size = new NativeMethods.SIZE { cx = bmp.Width, cy = bmp.Height };
                NativeMethods.POINT ptSrc = new NativeMethods.POINT { x = 0, y = 0 };

                int opPct = _config != null ? _config.OpacityPercent : 96;
                byte masterAlpha = (byte)Math.Max(40, Math.Min(255, (int)Math.Round(opPct * 2.55)));
                NativeMethods.BLENDFUNCTION blend = new NativeMethods.BLENDFUNCTION
                {
                    BlendOp = NativeMethods.AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = masterAlpha,
                    AlphaFormat = NativeMethods.AC_SRC_ALPHA
                };

                NativeMethods.UpdateLayeredWindow(
                    Handle,
                    screenDc,
                    ref ptDst,
                    ref size,
                    memDc,
                    ref ptSrc,
                    0,
                    ref blend,
                    NativeMethods.ULW_ALPHA);
            }
            finally
            {
                if (oldBitmap != IntPtr.Zero) NativeMethods.SelectObject(memDc, oldBitmap);
                if (hBitmap != IntPtr.Zero) NativeMethods.DeleteObject(hBitmap);
                if (memDc != IntPtr.Zero) NativeMethods.DeleteDC(memDc);
                if (screenDc != IntPtr.Zero) NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        public void EnsureDesktopZOrder()
        {
            if (!IsHandleCreated || !Visible || IsDisposed) return;

            if (_config != null && _config.AlwaysOnTop)
            {
                if (!TopMost)
                {
                    _reorderingZOrder = true;
                    try { TopMost = true; }
                    finally { _reorderingZOrder = false; }
                }
                return;
            }

            if (TopMost)
            {
                _reorderingZOrder = true;
                try { TopMost = false; }
                finally { _reorderingZOrder = false; }
            }

            IntPtr desktopHost = FindDesktopShellWindow();
            if (desktopHost == IntPtr.Zero) return;

            IntPtr prev = NativeMethods.GetWindow(desktopHost, NativeMethods.GW_HWNDPREV);
            if (prev == Handle) return;

            IntPtr insertAfter;
            if (prev == IntPtr.Zero || (NativeMethods.GetWindowLong(prev, NativeMethods.GWL_EXSTYLE) & NativeMethods.WS_EX_TOPMOST) != 0)
            {
                insertAfter = NativeMethods.HWND_NOTOPMOST;
            }
            else
            {
                insertAfter = prev;
            }

            _reorderingZOrder = true;
            try
            {
                NativeMethods.SetWindowPos(
                    Handle,
                    insertAfter,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            }
            finally
            {
                _reorderingZOrder = false;
            }
        }

        private static IntPtr FindDesktopShellWindow()
        {
            IntPtr progman = NativeMethods.FindWindow("Progman", null);
            if (progman != IntPtr.Zero &&
                NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                return progman;
            }

            IntPtr found = IntPtr.Zero;
            NativeMethods.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                IntPtr shellView = NativeMethods.FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (shellView != IntPtr.Zero)
                {
                    found = hWnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            return found;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (_config != null && !_config.Locked)
            {
                _hovered = true;
                Cursor = Cursors.SizeAll;
                RenderIfNeeded(true);
            }
            else
            {
                Cursor = Cursors.Default;
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hovered)
            {
                _hovered = false;
                RenderIfNeeded(true);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && _config != null && !_config.Locked)
            {
                _dragging = true;
                _dragStartMouse = Cursor.Position;
                _dragStartForm = Location;
                Capture = true;
            }
            else if (e.Button == MouseButtons.Right && _menu != null)
            {
                _menu.Show(Cursor.Position);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                Point cur = Cursor.Position;
                int dx = cur.X - _dragStartMouse.X;
                int dy = cur.Y - _dragStartMouse.Y;
                int newX = _dragStartForm.X + dx;
                int newY = _dragStartForm.Y + dy;

                Rectangle monitor = Screen.FromPoint(cur).WorkingArea;
                int centerTarget = monitor.Left + (monitor.Width - Width) / 2;
                if (Math.Abs(newX - centerTarget) <= 12)
                {
                    newX = centerTarget;
                }

                Location = new Point(newX, newY);
                ClampToVirtualScreen();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging && e.Button == MouseButtons.Left)
            {
                _dragging = false;
                Capture = false;
                if (_config != null)
                {
                    _config.HasCustomPosition = true;
                    _config.PosX = Left;
                    _config.PosY = Top;
                    if (ConfigChanged != null)
                    {
                        ConfigChanged(_config.Clone());
                    }
                }
            }
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            if (_isRinging && RequestOpenChallenge != null)
            {
                RequestOpenChallenge();
            }
            else if (RequestOpenApp != null)
            {
                RequestOpenApp();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_zOrderTimer != null)
            {
                _zOrderTimer.Stop();
                _zOrderTimer.Dispose();
                _zOrderTimer = null;
            }
            if (_menu != null)
            {
                _menu.Dispose();
                _menu = null;
            }
            base.OnFormClosing(e);
        }

        private void BuildContextMenu()
        {
            _menu = new ContextMenuStrip();
            _menu.Renderer = new WidgetMenuRenderer();
            _menu.BackColor = UiTheme.BgMenu;
            _menu.ForeColor = UiTheme.TextPrimary;
            _menu.Font = UiTheme.FontBody;

            _menu.Items.Add("Open UltimateAlarm", null, delegate
            {
                if (RequestOpenApp != null) RequestOpenApp();
            });
            _menu.Items.Add("Widget Settings...", null, delegate
            {
                if (RequestOpenSettings != null) RequestOpenSettings();
            });
            _menu.Items.Add("-");

            _miLock = new ToolStripMenuItem("Lock Position");
            _miLock.Click += delegate
            {
                MutateAndNotify(delegate(DesktopWidgetConfig c) { c.Locked = !c.Locked; });
            };
            _miTopMost = new ToolStripMenuItem("Always on Top");
            _miTopMost.Click += delegate
            {
                MutateAndNotify(delegate(DesktopWidgetConfig c) { c.AlwaysOnTop = !c.AlwaysOnTop; });
            };
            _mi24h = new ToolStripMenuItem("24-Hour Format");
            _mi24h.Click += delegate
            {
                MutateAndNotify(delegate(DesktopWidgetConfig c) { c.Use24Hour = !c.Use24Hour; });
            };
            _miSeconds = new ToolStripMenuItem("Show Seconds");
            _miSeconds.Click += delegate
            {
                MutateAndNotify(delegate(DesktopWidgetConfig c) { c.ShowSeconds = !c.ShowSeconds; });
            };
            _miWeather = new ToolStripMenuItem("Show Weather");
            _miWeather.Click += delegate
            {
                MutateAndNotify(delegate(DesktopWidgetConfig c) { c.ShowWeather = !c.ShowWeather; });
            };

            _menu.Items.AddRange(new ToolStripItem[] { _miLock, _miTopMost, _mi24h, _miSeconds, _miWeather });
            _menu.Items.Add("-");

            _menu.Items.Add("Refresh Weather", null, delegate
            {
                if (RequestRefreshWeather != null) RequestRefreshWeather();
            });
            _menu.Items.Add("Center on Desktop", null, delegate
            {
                CenterOnDesktop(true);
            });
            _menu.Items.Add("Hide Widget", null, delegate
            {
                MutateAndNotify(delegate(DesktopWidgetConfig c) { c.Enabled = false; });
            });

            _menu.Opening += delegate
            {
                if (_config == null) return;
                _miLock.Checked = _config.Locked;
                _miTopMost.Checked = _config.AlwaysOnTop;
                _mi24h.Checked = _config.Use24Hour;
                _miSeconds.Checked = _config.ShowSeconds;
                _miWeather.Checked = _config.ShowWeather;
            };
        }

        private void MutateAndNotify(Action<DesktopWidgetConfig> mutator)
        {
            if (_config == null) return;
            DesktopWidgetConfig next = _config.Clone();
            mutator(next);
            next.Sanitize();
            ApplyConfig(next);
            if (ConfigChanged != null)
            {
                ConfigChanged(next);
            }
        }

        private sealed class WidgetMenuRenderer : ToolStripProfessionalRenderer
        {
            public WidgetMenuRenderer() : base(new WidgetMenuColorTable()) { }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? UiTheme.TextPrimary : UiTheme.TextMuted;
                base.OnRenderItemText(e);
            }
        }

        private sealed class WidgetMenuColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return UiTheme.BgMenu; } }
            public override Color MenuBorder { get { return UiTheme.BorderSubtle; } }
            public override Color MenuItemBorder { get { return UiTheme.BorderSubtle; } }
            public override Color MenuItemSelected { get { return UiTheme.BgMenuHover; } }
            public override Color MenuItemSelectedGradientBegin { get { return UiTheme.BgMenuHover; } }
            public override Color MenuItemSelectedGradientEnd { get { return UiTheme.BgMenuHover; } }
            public override Color ImageMarginGradientBegin { get { return UiTheme.BgMenu; } }
            public override Color ImageMarginGradientMiddle { get { return UiTheme.BgMenu; } }
            public override Color ImageMarginGradientEnd { get { return UiTheme.BgMenu; } }
            public override Color SeparatorDark { get { return UiTheme.BorderSubtle; } }
            public override Color SeparatorLight { get { return UiTheme.BorderSubtle; } }
            public override Color CheckBackground { get { return UiTheme.AccentTint; } }
            public override Color CheckSelectedBackground { get { return UiTheme.AccentTint; } }
        }
    }
}

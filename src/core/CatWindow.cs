using System;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace SysCat
{
    /// <summary>
    /// 고양이 창: 테두리/배경 없는 레이어드 윈도우(항상 위, 작업표시줄 버튼 없음, 포커스를 뺏지 않음).
    /// 애니메이션 타이머와 시스템 정보 수집 타이머는 분리되어 있다.
    /// </summary>
    internal sealed class CatWindow : Form
    {
        Settings cfg;
        readonly SystemMonitor monitor = new SystemMonitor();
        readonly StateEngine engine = new StateEngine();
        readonly CatRenderer renderer;
        readonly Timer animTimer = new Timer();
        readonly Timer monTimer = new Timer();
        readonly ToolTip tip = new ToolTip();
        readonly ContextMenuStrip menu;
        ToolStripMenuItem headerItem;
        NotifyIcon tray; IntPtr trayHicon;
        SettingsForm settingsForm;

        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Animator anim = new Animator();
        double lastReal;
        float dpiScale = 1f;

        bool userHidden, fullscreenHidden, mouseInside, started;
        bool pressed, dragging;
        Point pressCursor, pressWin;
        int posX, posY;

        Color colFrom, colTo, colCur;
        Color outFrom, outCur;   // 외곽선도 채우기 색과 함께 서서히 바뀐다
        double colStart = -1e9;
        const double ColorBlendMs = 700;

        Snapshot lastSnap; bool haveSnap;
        string lastTipText;

        // 성능 측정용 카운터(진단: 툴팁에는 표시하지 않음)
        public long FramesRendered, AnimTicks;

        public CatWindow(Settings settings)
        {
            cfg = settings;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            Text = Edition.Title;

            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpiScale = g.DpiX / 96f;
            renderer = new CatRenderer(ScaleFor(cfg.Size));
            colCur = colFrom = colTo = cfg.BaseColor;
            outCur = outFrom = CatRenderer.OutlineFor(cfg.BaseColor);
            InitPosition();
            Bounds = new Rectangle(posX, posY, renderer.Width, renderer.Height);

            tip.ShowAlways = true;
            tip.InitialDelay = 400;
            tip.ReshowDelay = 200;
            tip.AutoPopDelay = 30000;
            menu = BuildMenu();

            animTimer.Tick += delegate { AnimTick(); };
            monTimer.Tick += delegate { MonitorTick(); };
            monTimer.Interval = cfg.SampleSec * 1000;
        }

        float ScaleFor(int size) { return size / 48f * dpiScale; }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style = Native.WS_POPUP;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnPaintBackground(PaintEventArgs e) { /* UpdateLayeredWindow가 그린다 */ }
        protected override void OnPaint(PaintEventArgs e) { }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
            if (m.Msg == Native.WM_DISPLAYCHANGE && IsHandleCreated)
            {
                BeginInvoke((MethodInvoker)delegate { ClampToScreen(); MoveWindowTo(posX, posY); });
            }
            base.WndProc(ref m);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            started = true;
            lastReal = clock.Elapsed.TotalMilliseconds;
            anim.Start();
            MonitorTick();
            monTimer.Start();
            KickAnim();
            // 시작 직후 한 번만 사용하지 않는 초기화 페이지를 정리
            Timer once = new Timer();
            once.Interval = 10000;
            once.Tick += delegate { once.Stop(); once.Dispose(); TrimMemory(); };
            once.Start();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            animTimer.Stop();
            monTimer.Stop();
            HideTray();
            if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.Close();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                animTimer.Dispose(); monTimer.Dispose(); tip.Dispose(); menu.Dispose();
                renderer.Dispose();
                HideTray();
            }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------ 위치

        void InitPosition()
        {
            int w = renderer.Width, h = renderer.Height;
            if (cfg.HasPosition)
            {
                Point probe = new Point(cfg.PosX + w / 2, cfg.PosY + renderer.GroundPx - 2);
                foreach (Screen s in Screen.AllScreens)
                {
                    if (s.Bounds.Contains(probe))
                    {
                        posX = cfg.PosX; posY = cfg.PosY;
                        ClampToScreen();
                        return;
                    }
                }
            }
            // 최초 실행: 작업표시줄 바로 위, 오른쪽 구석 근처
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            posX = wa.Right - w - (int)((16 + Edition.FirstRunShiftX) * dpiScale);
            posY = wa.Bottom - renderer.GroundPx;
        }

        void ClampToScreen()
        {
            Point c = new Point(posX + renderer.Width / 2, posY + renderer.GroundPx - 2);
            Rectangle b = Screen.FromPoint(c).Bounds;
            int maxX = b.Right - renderer.Width, maxY = b.Bottom - renderer.GroundPx;
            if (posX > maxX) posX = maxX;
            if (posX < b.Left) posX = b.Left;
            if (posY > maxY) posY = maxY;
            if (posY < b.Top) posY = b.Top;
        }

        void MoveWindowTo(int x, int y)
        {
            posX = x; posY = y;
            if (IsHandleCreated)
                Native.SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0,
                    Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        // ------------------------------------------------------------------ 마우스

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                pressed = true;
                pressCursor = Cursor.Position;
                pressWin = new Point(posX, posY);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!pressed) return;
            Point c = Cursor.Position;
            if (!dragging)
            {
                Size ds = SystemInformation.DragSize;
                if (Math.Abs(c.X - pressCursor.X) < ds.Width && Math.Abs(c.Y - pressCursor.Y) < ds.Height) return;
                dragging = true;
                tip.Hide(this);
                tipShown = false;
                tip.Active = false;
                anim.CancelSequence();
                // 렌더러가 정한 잡는 지점(목덜미)이 커서에 오도록 들어 올린다
                pressCursor = c;
                pressWin = new Point(c.X - renderer.GrabX, c.Y - renderer.GrabY);
            }
            MoveWindowTo(pressWin.X + (c.X - pressCursor.X), pressWin.Y + (c.Y - pressCursor.Y));
            KickAnim();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) EndDrag();
            else if (e.Button == MouseButtons.Right && !dragging)
            {
                tip.Hide(this);
                tipShown = false;
                headerItem.Text = cfg.Name + " · " + engine.Describe();
                menu.Show(Cursor.Position);
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (pressed && !Capture) EndDrag();
        }

        void EndDrag()
        {
            bool was = dragging;
            pressed = false;
            dragging = false;
            if (!was) return;
            tip.Active = true;
            ClampToScreen();
            MoveWindowTo(posX, posY);
            cfg.PosX = posX; cfg.PosY = posY;
            cfg.Save();
            anim.StartDrop();
            KickAnim();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            mouseInside = true;
        }

        protected override void OnMouseHover(EventArgs e)
        {
            base.OnMouseHover(e);
            if (dragging) return;
            UpdateTip(true);
            if (anim.Notice(Environment.TickCount)) KickAnim();   // 앉아 있으면 고개를 한 번 갸웃
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            mouseInside = false;
            tipShown = false;
            tip.Hide(this);
        }

        // ------------------------------------------------------------------ 메뉴 / 숨기기 / 트레이

        ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            headerItem = new ToolStripMenuItem(cfg.Name);
            headerItem.Enabled = false;
            m.Items.Add(headerItem);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("설정...", null, delegate { BeginInvoke((MethodInvoker)OpenSettings); });
            m.Items.Add("숨기기", null, delegate { BeginInvoke((MethodInvoker)delegate { SetUserHidden(true); }); });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("종료", null, delegate { BeginInvoke((MethodInvoker)Close); });
            return m;
        }

        public void RequestShowFromOutside()
        {
            if (IsHandleCreated && !IsDisposed)
            {
                try { BeginInvoke((MethodInvoker)delegate { SetUserHidden(false); }); }
                catch (InvalidOperationException) { }
            }
        }

        void SetUserHidden(bool hidden)
        {
            userHidden = hidden;
            UpdateVisibility();
            if (!hidden) MonitorTick();
        }

        void UpdateVisibility()
        {
            bool show = !userHidden && !fullscreenHidden;
            if (show && !Visible)
            {
                Show();
                renderer.Invalidate();
                lastReal = clock.Elapsed.TotalMilliseconds;
                KickAnim();
            }
            else if (!show && Visible)
            {
                animTimer.Stop();       // 숨겨진 동안 애니메이션 중단
                tip.Hide(this);
                Hide();
            }

            if (userHidden)
            {
                monTimer.Stop();        // 사용자가 숨긴 동안은 수집도 중단
                ShowTray();
            }
            else
            {
                if (started && !monTimer.Enabled) monTimer.Start();
                HideTray();
            }
        }

        void ShowTray()
        {
            if (tray != null) return;
            trayHicon = CatRenderer.CreateIconHandle(cfg.BaseColor);
            tray = new NotifyIcon();
            tray.Icon = Icon.FromHandle(trayHicon);
            string text = cfg.Name + " (숨김) - 클릭하면 다시 보입니다";
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
            ContextMenuStrip m = new ContextMenuStrip();
            m.Items.Add("보이기", null, delegate { BeginInvoke((MethodInvoker)delegate { SetUserHidden(false); }); });
            m.Items.Add("종료", null, delegate { BeginInvoke((MethodInvoker)Close); });
            tray.ContextMenuStrip = m;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) BeginInvoke((MethodInvoker)delegate { SetUserHidden(false); });
            };
            tray.Visible = true;
        }

        void HideTray()
        {
            if (tray == null) return;
            tray.Visible = false;
            ContextMenuStrip m = tray.ContextMenuStrip;
            tray.Dispose();
            tray = null;
            if (m != null) m.Dispose();
            if (trayHicon != IntPtr.Zero) { Native.DestroyIcon(trayHicon); trayHicon = IntPtr.Zero; }
        }

        // ------------------------------------------------------------------ 설정

        void OpenSettings()
        {
            if (settingsForm != null && !settingsForm.IsDisposed) { settingsForm.Activate(); return; }
            settingsForm = new SettingsForm(cfg.Clone(), monitor.Temp.Status, ApplySettings);
            settingsForm.FormClosed += delegate
            {
                settingsForm = null;
                BeginInvoke((MethodInvoker)TrimMemory);
            };
            settingsForm.Show();
            settingsForm.Activate();
        }

        void ApplySettings(Settings n)
        {
            n.PosX = cfg.PosX; n.PosY = cfg.PosY;
            n.Clamp();
            bool sizeChanged = n.Size != cfg.Size;
            cfg = n;

            if (sizeChanged)
            {
                // 바닥 중앙을 기준으로 크기 변경
                int gx = posX + renderer.Width / 2, gy = posY + renderer.GroundPx;
                renderer.Resize(ScaleFor(cfg.Size));
                posX = gx - renderer.Width / 2;
                posY = gy - renderer.GroundPx;
                ClampToScreen();
                cfg.PosX = posX; cfg.PosY = posY;
            }
            monTimer.Interval = cfg.SampleSec * 1000;
            if (!cfg.HideFullscreen && fullscreenHidden) { fullscreenHidden = false; UpdateVisibility(); }
            engine.Resolve(cfg);
            cfg.Save();
            renderer.Invalidate();
            ApplyEngineState(false);
            lastTipText = null;
        }

        static void TrimMemory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Native.EmptyWorkingSet(Native.GetCurrentProcess());
        }

        // ------------------------------------------------------------------ 시스템 정보 수집 (3~10초 간격)

        void MonitorTick()
        {
            Snapshot s = monitor.Sample(cfg.EnableTemp, Math.Max(15, cfg.SampleSec * 3));
            lastSnap = s; haveSnap = true;
            bool chargeStarted;
            engine.Update(s, cfg, DateTime.UtcNow, out chargeStarted);

            bool fs = cfg.HideFullscreen && !dragging &&
                      FullscreenDetector.IsActive(Handle, new Point(posX + renderer.Width / 2, posY + renderer.Height / 2));
            if (fs != fullscreenHidden) { fullscreenHidden = fs; UpdateVisibility(); }
            if (!Visible) return;

            // 작업표시줄을 클릭하면 작업표시줄이 위로 올라오므로 주기적으로 최상위를 다시 지정
            if (!mouseInside && !dragging)
                Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);

            ApplyEngineState(chargeStarted);
            if (mouseInside && !dragging) UpdateTip(false);
        }

        void ApplyEngineState(bool chargeStarted)
        {
            anim.SetMotion(engine.Motion, engine.GaitSpeed(cfg));
            if (chargeStarted && cfg.EnableCharge && !dragging) anim.StartHappy();
            SetTargetColor(ColorFor(engine.Color));
            KickAnim();
        }

        Color ColorFor(CatColor c)
        {
            switch (c)
            {
                case CatColor.HighTemp: return cfg.TempColor;
                case CatColor.LowBattery: return cfg.LowBatColor;
                case CatColor.HighCpu: return cfg.CpuColor;
                case CatColor.HighMem: return cfg.MemColor;
                case CatColor.Charging: return cfg.ChargeColor;
                default: return cfg.BaseColor;
            }
        }

        void SetTargetColor(Color c)
        {
            if (c.ToArgb() == colTo.ToArgb()) return;
            colFrom = colCur;
            outFrom = outCur;
            colTo = c;
            colStart = clock.Elapsed.TotalMilliseconds;
        }

        // ------------------------------------------------------------------ 툴팁

        bool tipShown;

        /// <summary>툴팁을 고양이 위쪽에 직접 표시(화면 밖으로 나가지 않게 보정).</summary>
        void UpdateTip(bool force)
        {
            if (!mouseInside || dragging) return;
            if (!tipShown && !force) return; // 호버(잠시 멈춤) 전에는 표시하지 않음
            string t = BuildTip();
            if (t == lastTipText && tipShown) return;
            lastTipText = t;

            Size sz = TextRenderer.MeasureText(t, SystemFonts.StatusFont);
            sz = new Size(sz.Width + 12, sz.Height + 10);
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Rectangle sb = Screen.FromPoint(Cursor.Position).Bounds;
            int x = posX + renderer.Width / 2 - sz.Width / 2;
            int y = posY + renderer.TipTop - sz.Height - 4;
            if (y < sb.Top) y = posY + renderer.Height + 4;
            if (x + sz.Width > wa.Right) x = wa.Right - sz.Width;
            if (x < wa.Left) x = wa.Left;
            if (y + sz.Height > sb.Bottom) y = sb.Bottom - sz.Height;
            tip.Show(t, this, x - posX, y - posY, 30000);
            tipShown = true;
        }

        string BuildTip()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(cfg.Name).Append(" · ").Append(engine.Describe());
            if (!haveSnap) { sb.AppendLine().Append("측정 중..."); return sb.ToString(); }
            Snapshot s = lastSnap;
            sb.AppendLine();
            if (double.IsNaN(engine.CpuAvg)) sb.Append("CPU 측정 중");
            else sb.AppendFormat("CPU {0:0}% (평균 {1:0}%)", double.IsNaN(s.Cpu) ? engine.CpuAvg : s.Cpu, engine.CpuAvg);
            sb.AppendLine();
            sb.AppendFormat("메모리 {0:0}% ({1:0.0} / {2:0.0} GB)", s.Mem, s.MemUsedGB, s.MemTotalGB).AppendLine();

            if (!cfg.EnableTemp) sb.Append("온도: 반응 꺼짐");
            else if (monitor.Temp.Status == TemperatureReader.Unavailable) sb.Append("온도: 읽을 수 없음 (기능 비활성)");
            else if (double.IsNaN(s.TempC)) sb.Append("온도: 확인 중");
            else sb.AppendFormat("온도 {0:0}°C (ACPI 열 영역)", s.TempC);
            sb.AppendLine();

            if (s.HasBattery)
            {
                sb.AppendFormat("배터리 {0}% · ", s.BatteryPct);
                sb.Append(s.Charging ? "충전 중" : (s.AcOnline ? "전원 연결됨" : "배터리 사용 중"));
            }
            else sb.Append("배터리: 없음");
            sb.AppendLine();

            int idle = (int)s.IdleSec;
            if (idle < 60) sb.AppendFormat("입력 없음 {0}초", idle);
            else if (idle < 3600) sb.AppendFormat("입력 없음 {0}분 {1}초", idle / 60, idle % 60);
            else sb.AppendFormat("입력 없음 {0}시간 {1}분", idle / 3600, (idle / 60) % 60);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ 애니메이션

        void KickAnim()
        {
            if (Visible) AnimTick();
        }

        void AnimTick()
        {
            if (!Visible) { animTimer.Stop(); return; }
            AnimTicks++;
            double real = clock.Elapsed.TotalMilliseconds;
            double dt = real - lastReal;
            if (dt < 0 || dt > 250) dt = 250;
            lastReal = real;
            double speed = cfg.AnimSpeed / 100.0;
            anim.Advance(dt * speed);

            AnimState st = anim.Step(dragging, engine.GaitSpeed(cfg), speed);
            int interval = int.MaxValue;   // 색 전환 중이면 ColorAt이 40ms 이하로 줄인다
            Color c = ColorAt(real, ref interval);
            int frameMs;
            if (renderer.Frame(st, c, outCur, cfg.Outline, out frameMs))
            {
                renderer.Present(Handle, posX, posY);
                FramesRendered++;
            }
            if (frameMs == 0) frameMs = anim.WaitUntilEvent(speed);   // 정지 자세: 다음 행동까지 다시 그리지 않음
            if (frameMs < interval) interval = frameMs;

            if (interval < 16) interval = 16;
            if (interval > 2000) interval = 2000;
            animTimer.Interval = interval;
            if (!animTimer.Enabled) animTimer.Start();
        }

        Color ColorAt(double real, ref int interval)
        {
            double f = (real - colStart) / ColorBlendMs;
            Color outTo = CatRenderer.OutlineFor(colTo);
            if (f >= 1) { colCur = colTo; outCur = outTo; }
            else
            {
                if (f < 0) f = 0;
                f = f * f * (3 - 2 * f);
                colCur = Lerp(colFrom, colTo, f);
                outCur = Lerp(outFrom, outTo, f); // 밝기 기준을 넘는 순간에도 외곽선이 튀지 않음
                if (interval > 40) interval = 40;
            }
            return colCur;
        }

        static Color Lerp(Color a, Color b, double f)
        {
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * f),
                (int)(a.R + (b.R - a.R) * f),
                (int)(a.G + (b.G - a.G) * f),
                (int)(a.B + (b.B - a.B) * f));
        }
    }
}

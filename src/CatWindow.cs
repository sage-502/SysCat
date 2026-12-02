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
        readonly Random rng = new Random();
        double lastReal, animT, lastDtAnim;
        double gaitPhase, gaitSpeed;   // 걷기/뛰기 위상(0..1)과 현재 속도(0..1, 목표값으로 서서히 이동)
        float dpiScale = 1f;

        bool userHidden, fullscreenHidden, mouseInside, started;
        bool pressed, dragging;
        Point pressCursor, pressWin;
        int posX, posY;

        enum Seq { None, Drop, Happy, Stretch, Wag, Tilt, Twitch, Sigh }
        Seq seq = Seq.None;
        double seqStart, seqLen, nextEvent, lastStretch = -1e9;
        Motion motion = Motion.Idle;

        Color colFrom, colTo, colCur;
        Color outFrom, outCur;   // 외곽선도 채우기 색과 함께 서서히 바뀐다
        double colStart = -1e9;
        const double ColorBlendMs = 700;

        FrameKey lastKey; bool keyValid;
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
            Text = "SysCat";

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
            nextEvent = animT + 2500;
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
            posX = wa.Right - w - (int)(16 * dpiScale);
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
                if (seq != Seq.None) seq = Seq.None;
                // 목덜미(디자인 좌표 36,7)가 커서에 오도록 들어 올린다
                float k = ScaleFor(cfg.Size);
                pressCursor = c;
                pressWin = new Point(c.X - (int)(1 + 36 * k), c.Y - (int)(1 + 7 * k));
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
            StartSeq(Seq.Drop, 380);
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
            if (!dragging) UpdateTip(true);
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
                keyValid = false;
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
            keyValid = false;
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
            Motion m = engine.Motion;
            if (m != motion)
            {
                // 걷기↔뛰기 전환 시 속도가 이어지도록: 가장 빠른 걷기 → 가장 느린 뛰기, 그 반대도 마찬가지
                if (motion == Motion.Walk && m == Motion.Run) gaitSpeed = 0;
                else if (motion == Motion.Run && m == Motion.Walk) gaitSpeed = 1;
                else if (m == Motion.Walk || m == Motion.Run) gaitSpeed = engine.GaitSpeed(cfg);
                motion = m;
                if (seq != Seq.Drop && seq != Seq.Happy) seq = Seq.None;
                nextEvent = animT + 1000 + rng.NextDouble() * 2000;
            }
            if (chargeStarted && cfg.EnableCharge && !dragging) StartSeq(Seq.Happy, 2600);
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
            int y = posY + (int)(8 * ScaleFor(cfg.Size)) - sz.Height - 4;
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

        void StartSeq(Seq s, double len)
        {
            seq = s;
            seqStart = animT;
            seqLen = len;
        }

        void EndSeq()
        {
            seq = Seq.None;
            double gapMin = 3500, gapMax = 8000;
            if (motion == Motion.Weak) { gapMin = 5000; gapMax = 9000; }
            else if (motion == Motion.Flop) { gapMin = 4000; gapMax = 9000; }
            nextEvent = animT + gapMin + rng.NextDouble() * (gapMax - gapMin);
        }

        void PickEvent()
        {
            switch (motion)
            {
                case Motion.Idle:
                    double r = rng.NextDouble();
                    if (animT - lastStretch > 40000 && r < 0.2) { StartSeq(Seq.Stretch, 2600); lastStretch = animT; }
                    else if (r < 0.78) StartSeq(Seq.Wag, 1800 + rng.NextDouble() * 1800);
                    else StartSeq(Seq.Tilt, 1600);
                    break;
                case Motion.Weak: StartSeq(Seq.Sigh, 1800); break;
                case Motion.Flop: StartSeq(Seq.Twitch, 900); break;
                default: nextEvent = double.MaxValue; break;
            }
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
            lastDtAnim = dt * speed;
            animT += lastDtAnim;

            int interval;
            Pose p = ComputePose(speed, out interval);
            Color c = ColorAt(real, ref interval);
            Present(p, c);

            if (interval < 16) interval = 16;
            if (interval > 2000) interval = 2000;
            animTimer.Interval = interval;
            if (!animTimer.Enabled) animTimer.Start();
        }

        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        int WaitUntilEvent(double speed)
        {
            double ms = (nextEvent - animT) / speed;
            if (ms < 50) ms = 50;
            if (ms > 2000) ms = 2000;
            return (int)ms;
        }

        Pose ComputePose(double speed, out int interval)
        {
            Pose p = new Pose();
            double t = animT;

            if (dragging)
            {
                p.Kind = PoseKind.Lifted;
                p.Tail = (float)Math.Sin(t / 1100.0 * 2 * Math.PI);
                interval = 50;
                return p;
            }

            if (seq != Seq.None && t >= seqStart + seqLen) EndSeq();
            if (seq == Seq.None && t >= nextEvent) PickEvent();
            double el = t - seqStart;
            double f = seq != Seq.None ? el / seqLen : 0;

            if (seq == Seq.Drop)
            {
                if (el < 110) { double q = el / 110; p.OffsetY = (float)(-8 * (1 - q * q)); }
                else { double q = Math.Min(1, (el - 110) / (seqLen - 110)); p.Squash = (float)((1 - q) * (1 - q)); }
                interval = 30;
                return p;
            }
            if (seq == Seq.Happy) { interval = 30; return HappyPose(el); }

            switch (motion)
            {
                case Motion.Walk:
                case Motion.Run:
                {
                    // 속도는 CPU 평균에 비례하는 목표값을 향해 약 1.2초에 걸쳐 부드럽게 이동
                    double target = engine.GaitSpeed(cfg);
                    gaitSpeed += (target - gaitSpeed) * Math.Min(1.0, lastDtAnim / 1200.0);
                    bool run = motion == Motion.Run;
                    double period = run ? 560 - 260 * gaitSpeed      // 뛰기: 한 걸음 560ms → 300ms
                                        : 1400 - 700 * gaitSpeed;    // 걷기: 1400ms → 700ms
                    gaitPhase = (gaitPhase + lastDtAnim / period) % 1.0; // 위상 누적: 속도가 바뀌어도 끊기지 않음
                    p.Kind = run ? PoseKind.Run : PoseKind.Walk;
                    p.Tail = (float)gaitPhase;
                    double realMs = period / speed;
                    interval = run ? Clamp((int)(realMs / 6), 45, 70)    // 한 걸음당 약 6프레임
                                   : Clamp((int)(realMs / 10), 70, 110); // 한 걸음당 약 10프레임
                    return p;
                }

                case Motion.Sleep:
                    p.Kind = PoseKind.Sleep;
                    p.Breath = (float)((1 - Math.Cos(t / 4200 * 2 * Math.PI)) / 2);
                    interval = 250;
                    return p;

                case Motion.Weak:
                    p.Kind = PoseKind.Weak;
                    if (seq == Seq.Sigh) { p.Breath = (float)Math.Sin(Math.PI * f); interval = 100; }
                    else interval = WaitUntilEvent(speed);
                    return p;

                case Motion.Flop:
                    p.Kind = PoseKind.Flop;
                    if (seq == Seq.Twitch) { p.Tail = (float)Math.Abs(Math.Sin(2 * Math.PI * f)); interval = 80; }
                    else interval = WaitUntilEvent(speed);
                    return p;
            }

            // 평상시: 앉아 있다가 가끔 꼬리 흔들기 / 고개 갸웃 / 기지개
            p.Kind = PoseKind.Sit;
            switch (seq)
            {
                case Seq.Wag:
                    p.Tail = (float)(Math.Sin(el / 650 * 2 * Math.PI) * Math.Sin(Math.PI * f));
                    interval = 80;
                    break;
                case Seq.Tilt:
                    p.Head = (float)(Math.Sin(Math.PI * f) * 12);
                    interval = 90;
                    break;
                case Seq.Stretch:
                    double a = el < 450 ? el / 450 : (el > seqLen - 450 ? (seqLen - el) / 450 : 1);
                    a = a * a * (3 - 2 * a);
                    if (a > 0.08) { p.Kind = PoseKind.Stretch; p.Amount = (float)a; }
                    interval = 60;
                    break;
                default:
                    interval = WaitUntilEvent(speed); // 정지 상태: 다시 그리지 않음
                    break;
            }
            return p;
        }

        Pose HappyPose(double ms)
        {
            Pose p = new Pose();
            if (ms < 1200)
            {
                double a = ms < 350 ? ms / 350 : (ms > 950 ? (1200 - ms) / 250 : 1);
                if (a > 0.08) { p.Kind = PoseKind.Stretch; p.Amount = (float)a; }
                else { p.Kind = PoseKind.Sit; p.TailUp = true; }
            }
            else if (ms < 2100)
            {
                double f = ((ms - 1200) % 450) / 450;
                p.Kind = PoseKind.Sit; p.TailUp = true;
                p.OffsetY = (float)(-Math.Sin(Math.PI * f) * 7);
                if (f > 0.88) p.Squash = (float)((f - 0.88) / 0.12 * 0.5);
            }
            else
            {
                p.Kind = PoseKind.Sit; p.TailUp = true;
                p.Tail = (float)(Math.Sin((ms - 2100) / 120 * Math.PI) * 0.5);
            }
            return p;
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

        void Present(Pose p, Color c)
        {
            FrameKey k = FrameKey.From(p, c);
            if (keyValid && k.Same(lastKey)) return;   // 변화가 없으면 화면 갱신 안 함
            renderer.Render(p, c, outCur, cfg.Outline);
            renderer.Present(Handle, posX, posY);
            lastKey = k;
            keyValid = true;
            FramesRendered++;
        }
    }
}

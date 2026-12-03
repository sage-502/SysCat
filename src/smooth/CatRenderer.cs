using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace SysCat
{
    internal enum PoseKind : byte { Sit, Stretch, Sleep, Weak, Flop, Run, Lifted, Walk }

    /// <summary>한 프레임의 자세. 모든 수치는 디자인 좌표(72x60, 바닥 y=58) 기준.</summary>
    internal struct Pose
    {
        public PoseKind Kind;
        public float Tail;     // 앉기: 꼬리 흔들림 -1..1 / 걷기·달리기: 위상 0..1 / 늘어짐: 꼬리 경련 0..1 / 들림: 흔들림 -1..1
        public float Breath;   // 잠/웅크림: 호흡 0..1
        public float Head;     // 고개 기울기(도)
        public float Amount;   // 기지개 정도 0..1
        public float OffsetY;  // 수직 이동 (음수 = 위)
        public float Squash;   // 착지 찌그러짐 0..1
        public bool TailUp;    // 꼬리를 세움(기쁨)
    }

    /// <summary>프레임 비교용 키. 같으면 다시 그리지 않는다.</summary>
    internal struct FrameKey
    {
        public PoseKind Kind; public bool TailUp;
        public short A, B, C, D, E, F; public int Argb;

        public static FrameKey From(Pose p, Color c)
        {
            FrameKey k;
            k.Kind = p.Kind; k.TailUp = p.TailUp;
            k.A = Q(p.Tail, 50); k.B = Q(p.Breath, 40); k.C = Q(p.Head, 2);
            k.D = Q(p.Amount, 40); k.E = Q(p.OffsetY, 4); k.F = Q(p.Squash, 40);
            k.Argb = c.ToArgb();
            return k;
        }
        static short Q(float v, float m) { return (short)Math.Round(v * m); }

        public bool Same(FrameKey o)
        {
            return Kind == o.Kind && TailUp == o.TailUp && A == o.A && B == o.B && C == o.C
                && D == o.D && E == o.E && F == o.F && Argb == o.Argb;
        }
    }

    /// <summary>
    /// 고양이 실루엣을 GDI+로 마스크에 그린 뒤, 단색 + 얇은 외곽선으로 합성하여
    /// 미리 곱한 알파(PARGB) DIB에 기록하고 UpdateLayeredWindow로 표시한다.
    /// 알파 0인 픽셀은 마우스 클릭이 통과된다.
    /// </summary>
    internal sealed class CatRenderer : IDisposable
    {
        public const float DesignW = 72f, DesignH = 60f, Ground = 58f;
        const int Margin = 1;

        int w, h; float k;
        Bitmap mask; Graphics g;
        IntPtr memDC, dib, oldObj, bits;
        readonly SolidBrush brush = new SolidBrush(Color.White);
        // 눈은 같은 마스크에 검정으로 칠한다: 알파는 그대로(머리 안쪽), 색 채널만 0 → Compose에서 흰 눈으로 바뀐다
        readonly SolidBrush eyeBrush = new SolidBrush(Color.Black);
        readonly Pen pen;

        public int Width { get { return w; } }
        public int Height { get { return h; } }
        /// <summary>창 위쪽에서 바닥선까지의 픽셀 거리.</summary>
        public int GroundPx { get { return Margin + (int)Math.Round(Ground * k); } }

        public CatRenderer(float scale)
        {
            pen = new Pen(Color.White, 1f);
            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
            Resize(scale);
        }

        public void Resize(float scale)
        {
            FreeSurfaces();
            k = scale;
            w = (int)Math.Ceiling(DesignW * k) + Margin * 2;
            h = (int)Math.Ceiling(DesignH * k) + Margin * 2;

            mask = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            g = Graphics.FromImage(mask);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Native.BITMAPINFOHEADER bi = new Native.BITMAPINFOHEADER();
            bi.biSize = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
            bi.biWidth = w; bi.biHeight = -h; // top-down
            bi.biPlanes = 1; bi.biBitCount = 32;
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            memDC = Native.CreateCompatibleDC(screen);
            dib = Native.CreateDIBSection(screen, ref bi, 0, out bits, IntPtr.Zero, 0);
            Native.ReleaseDC(IntPtr.Zero, screen);
            if (memDC == IntPtr.Zero || dib == IntPtr.Zero) throw new InvalidOperationException("DIB 생성 실패");
            oldObj = Native.SelectObject(memDC, dib);
        }

        void FreeSurfaces()
        {
            if (g != null) { g.Dispose(); g = null; }
            if (mask != null) { mask.Dispose(); mask = null; }
            if (memDC != IntPtr.Zero)
            {
                if (oldObj != IntPtr.Zero) Native.SelectObject(memDC, oldObj);
                Native.DeleteDC(memDC); memDC = IntPtr.Zero; oldObj = IntPtr.Zero;
            }
            if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; bits = IntPtr.Zero; }
        }

        public void Dispose()
        {
            FreeSurfaces();
            brush.Dispose(); eyeBrush.Dispose(); pen.Dispose();
        }

        /// <summary>들어 올릴 때 커서가 올 지점(목덜미, 디자인 좌표 36,7). 창 기준 픽셀.</summary>
        public int GrabX { get { return (int)(1 + 36 * k); } }
        public int GrabY { get { return (int)(1 + 7 * k); } }
        /// <summary>툴팁을 붙일 머리 위쪽 기준선(창 위쪽에서의 픽셀 거리).</summary>
        public int TipTop { get { return (int)(8 * k); } }

        // ------------------------------------------------------------------ 동작 → 자세

        FrameKey lastKey; bool keyValid;
        internal Pose LastPose;   // 마지막으로 계산한 자세(회귀 테스트용)

        /// <summary>다음 Frame에서 반드시 다시 그리게 한다(크기 변경, 다시 보이기 등).</summary>
        public void Invalidate() { keyValid = false; }

        /// <summary>
        /// 코어가 정한 동작을 자세로 옮겨 그린다. 이전 프레임과 같으면 그리지 않고 false.
        /// interval: 이 동작에 맞는 다음 프레임 간격(실제 ms). 0이면 정지 자세(다음 행동까지 기다림).
        /// </summary>
        public bool Frame(AnimState a, Color fill, Color outlineColor, bool outline, out int interval)
        {
            Pose p = PoseFor(a, out interval);
            LastPose = p;
            FrameKey key = FrameKey.From(p, fill);
            if (keyValid && key.Same(lastKey)) return false;   // 변화가 없으면 화면 갱신 안 함
            Render(p, fill, outlineColor, outline);
            lastKey = key;
            keyValid = true;
            return true;
        }

        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        static Pose PoseFor(AnimState a, out int interval)
        {
            Pose p = new Pose();
            double el = a.T;
            double f = a.Len > 0 ? el / a.Len : 0;
            switch (a.Act)
            {
                case Act.Lifted:
                    p.Kind = PoseKind.Lifted;
                    p.Tail = (float)Math.Sin(a.Clock / 1100.0 * 2 * Math.PI);
                    interval = 50;
                    return p;

                case Act.Drop:
                    if (el < 110) { double q = el / 110; p.OffsetY = (float)(-8 * (1 - q * q)); }
                    else { double q = Math.Min(1, (el - 110) / (a.Len - 110)); p.Squash = (float)((1 - q) * (1 - q)); }
                    interval = 30;
                    return p;

                case Act.Happy:
                    interval = 30;
                    return HappyPose(el);

                case Act.Walk:
                case Act.Run:
                {
                    bool run = a.Act == Act.Run;
                    p.Kind = run ? PoseKind.Run : PoseKind.Walk;
                    p.Tail = (float)a.GaitPhase;
                    double realMs = a.GaitPeriod / a.Speed;
                    interval = run ? Clamp((int)(realMs / 6), 45, 70)    // 한 걸음당 약 6프레임
                                   : Clamp((int)(realMs / 10), 70, 110); // 한 걸음당 약 10프레임
                    return p;
                }

                case Act.Sleep:
                    p.Kind = PoseKind.Sleep;
                    p.Breath = (float)((1 - Math.Cos(a.Clock / 4200 * 2 * Math.PI)) / 2);
                    interval = 250;
                    return p;

                case Act.Sigh:
                    p.Kind = PoseKind.Weak;
                    p.Breath = (float)Math.Sin(Math.PI * f);
                    interval = 100;
                    return p;
                case Act.Weak:
                    p.Kind = PoseKind.Weak;
                    interval = 0;
                    return p;

                case Act.Twitch:
                    p.Kind = PoseKind.Flop;
                    p.Tail = (float)Math.Abs(Math.Sin(2 * Math.PI * f));
                    interval = 80;
                    return p;
                case Act.Flop:
                    p.Kind = PoseKind.Flop;
                    interval = 0;
                    return p;

                case Act.Wag:
                    p.Kind = PoseKind.Sit;
                    p.Tail = (float)(Math.Sin(el / 650 * 2 * Math.PI) * Math.Sin(Math.PI * f));
                    interval = 80;
                    return p;
                case Act.Tilt:
                    p.Kind = PoseKind.Sit;
                    p.Head = (float)(Math.Sin(Math.PI * f) * 12);
                    interval = 90;
                    return p;
                case Act.Stretch:
                {
                    p.Kind = PoseKind.Sit;
                    double s = el < 450 ? el / 450 : (el > a.Len - 450 ? (a.Len - el) / 450 : 1);
                    s = s * s * (3 - 2 * s);
                    if (s > 0.08) { p.Kind = PoseKind.Stretch; p.Amount = (float)s; }
                    interval = 60;
                    return p;
                }

                default:
                    p.Kind = PoseKind.Sit;
                    interval = 0;   // 정지 상태: 다시 그리지 않음
                    return p;
            }
        }

        static Pose HappyPose(double ms)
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

        // ------------------------------------------------------------------ 렌더링

        /// <summary>
        /// 외곽선 색: 고양이 색과 같은 계열. 어두운 색이면 밝은 톤, 밝은 색이면 진한 톤.
        /// (회색/검정을 섞지 않으므로 가장자리가 탁해지지 않는다) A = 외곽선 최대 불투명도.
        /// </summary>
        public static Color OutlineFor(Color c)
        {
            int lum = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
            if (lum < 140)
                return Color.FromArgb(150, c.R + (255 - c.R) * 55 / 100, c.G + (255 - c.G) * 55 / 100, c.B + (255 - c.B) * 55 / 100);
            return Color.FromArgb(170, c.R / 2, c.G / 2, c.B / 2);
        }

        public void Render(Pose p, Color fill, bool outline)
        {
            Render(p, fill, OutlineFor(fill), outline);
        }

        public void Render(Pose p, Color fill, Color outlineColor, bool outline)
        {
            g.ResetTransform();
            g.Clear(Color.Transparent);
            g.TranslateTransform(Margin, Margin);
            g.ScaleTransform(k, k);
            if (p.OffsetY != 0f) g.TranslateTransform(0f, p.OffsetY);
            if (p.Squash > 0f)
            {
                g.TranslateTransform(36f, Ground);
                g.ScaleTransform(1f + 0.12f * p.Squash, 1f - 0.16f * p.Squash);
                g.TranslateTransform(-36f, -Ground);
            }
            switch (p.Kind)
            {
                case PoseKind.Stretch: DrawStretch(p); break;
                case PoseKind.Sleep: DrawSleep(p); break;
                case PoseKind.Weak: DrawWeak(p); break;
                case PoseKind.Flop: DrawFlop(p); break;
                case PoseKind.Run: DrawRun(p); break;
                case PoseKind.Walk: DrawWalk(p); break;
                case PoseKind.Lifted: DrawLifted(p); break;
                default: DrawSit(p); break;
            }
            g.Flush();
            Compose(fill, outlineColor, outline);
        }

        public void Present(IntPtr hwnd, int x, int y)
        {
            Native.POINT dst = new Native.POINT(x, y);
            Native.SIZE size = new Native.SIZE(w, h);
            Native.POINT src = new Native.POINT(0, 0);
            Native.BLENDFUNCTION bf = new Native.BLENDFUNCTION();
            bf.BlendOp = 0; bf.BlendFlags = 0; bf.SourceConstantAlpha = 255; bf.AlphaFormat = 1; // AC_SRC_ALPHA
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            Native.UpdateLayeredWindow(hwnd, screen, ref dst, ref size, memDC, ref src, 0, ref bf, Native.ULW_ALPHA);
            Native.ReleaseDC(IntPtr.Zero, screen);
        }

        /// <summary>마스크 알파 → 단색 채우기 + 같은 계열 색의 1px 외곽선(배경 대비용) 합성.</summary>
        unsafe void Compose(Color fill, Color oc, bool outline)
        {
            BitmapData d = mask.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                byte* src = (byte*)d.Scan0;
                int stride = d.Stride;
                uint* dst = (uint*)bits;
                int fr = fill.R, fgc = fill.G, fb = fill.B;
                int or_ = oc.R, og = oc.G, ob = oc.B, oaMax = oc.A;

                for (int y = 0; y < h; y++)
                {
                    byte* row = src + y * stride;
                    uint* drow = dst + y * w;
                    for (int x = 0; x < w; x++)
                    {
                        int a = row[x * 4 + 3];
                        int o = 0;
                        // 눈: 마스크의 색 채널이 알파보다 작은 만큼 흰색을 섞는다
                        int pr = fr, pg = fgc, pb = fb;
                        if (a > 0)
                        {
                            int e = 255 - row[x * 4 + 2] * 255 / a;
                            if (e > 0) { pr = fr + (255 - fr) * e / 255; pg = fgc + (255 - fgc) * e / 255; pb = fb + (255 - fb) * e / 255; }
                        }
                        if (outline && a < 255)
                        {
                            int y0 = y > 0 ? y - 1 : 0, y1 = y < h - 1 ? y + 1 : h - 1;
                            int x0 = x > 0 ? x - 1 : 0, x1 = x < w - 1 ? x + 1 : w - 1;
                            for (int yy = y0; yy <= y1; yy++)
                            {
                                byte* r2 = src + yy * stride;
                                for (int xx = x0; xx <= x1; xx++)
                                {
                                    int v = r2[xx * 4 + 3];
                                    if (v > o) o = v;
                                }
                            }
                        }
                        int oa = o * oaMax / 255 * (255 - a) / 255;
                        int A = a + oa;
                        int R = (pr * a + or_ * oa) / 255;
                        int G = (pg * a + og * oa) / 255;
                        int B = (pb * a + ob * oa) / 255;
                        drow[x] = (uint)((A << 24) | (R << 16) | (G << 8) | B);
                    }
                }
            }
            finally { mask.UnlockBits(d); }
        }

        /// <summary>트레이 아이콘용 32x32 HICON 생성(호출자가 DestroyIcon).</summary>
        public static IntPtr CreateIconHandle(Color fill)
        {
            using (CatRenderer r = new CatRenderer(1f))
            {
                Pose p = new Pose();
                r.Render(p, fill, true);
                using (Bitmap src = new Bitmap(r.w, r.h, r.w * 4, PixelFormat.Format32bppPArgb, r.bits))
                using (Bitmap ico = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                using (Graphics ig = Graphics.FromImage(ico))
                {
                    ig.Clear(Color.Transparent);
                    ig.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    ig.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    ig.DrawImage(src, new RectangleF(0, 0, 32, 32), new RectangleF(Margin + 16, Margin + 9, 50, 50), GraphicsUnit.Pixel);
                    return ico.GetHicon();
                }
            }
        }

        // ------------------------------------------------------------------ 도형 도우미 (디자인 좌표)

        static PointF P(float x, float y) { return new PointF(x, y); }

        void E(float cx, float cy, float rx, float ry)
        {
            g.FillEllipse(brush, cx - rx, cy - ry, rx * 2f, ry * 2f);
        }

        void RE(float cx, float cy, float rx, float ry, float deg)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(deg);
            g.FillEllipse(brush, -rx, -ry, rx * 2f, ry * 2f);
            g.Restore(st);
        }

        void Line(float x1, float y1, float x2, float y2, float width)
        {
            pen.Width = width;
            g.DrawLine(pen, x1, y1, x2, y2);
        }

        void Curve(PointF a, PointF b, PointF c, PointF d, float width)
        {
            pen.Width = width;
            g.DrawBezier(pen, a, b, c, d);
        }

        enum Eyes { Side, Front, Half, Closed }

        /// <summary>둥근 머리 + 삼각형 귀 + 흰 타원 눈. 왼쪽을 바라본다(눈이 얼굴 왼쪽으로 모임).</summary>
        void Head(float cx, float cy, float r, float tilt, float earFlat, Eyes eyes)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(tilt);
            g.FillEllipse(brush, -r, -r * 0.92f, r * 2f, r * 1.84f);
            Ear(-1, r, earFlat);
            Ear(1, r, earFlat);
            float rx = 0.117f * r, ry = 0.178f * r, y = 0.01f * r;
            float x1 = -0.42f * r, x2 = 0.18f * r;
            switch (eyes)
            {
                case Eyes.Front: x1 = -0.31f * r; x2 = 0.31f * r; y = 0.05f * r; break;
                case Eyes.Half: ry *= 0.5f; y += 0.07f * r; break;                     // 힘없이 반쯤 감은 눈
                case Eyes.Closed: rx *= 1.25f; ry = 0.05f * r; y += 0.06f * r; break;  // 감은 눈: 가는 선
            }
            g.FillEllipse(eyeBrush, x1 - rx, y - ry, rx * 2f, ry * 2f);
            g.FillEllipse(eyeBrush, x2 - rx, y - ry, rx * 2f, ry * 2f);
            g.Restore(st);
        }

        void Ear(int side, float r, float flat)
        {
            GraphicsState st = g.Save();
            g.TranslateTransform(side * 0.52f * r, -0.58f * r);
            g.RotateTransform(side * (14f + flat * 55f));
            float tip = -0.9f * r * (1f - 0.3f * flat);
            PointF[] tri = { P(-0.42f * r, 0.18f * r), P(side * 0.06f * r, tip), P(0.42f * r, 0.18f * r) };
            g.FillPolygon(brush, tri);
            g.Restore(st);
        }

        // ------------------------------------------------------------------ 자세

        void DrawSit(Pose p)
        {
            float t = p.Tail;
            if (p.TailUp)
                Curve(P(47, 54), P(55, 53), P(55 + t * 1.5f, 42), P(54 + t * 3f, 31), 3.6f);
            else
                Curve(P(47, 55), P(57, 58.2f), P(60 + 3f * t, 48), P(56 + 7f * t, 39 + 2f * Math.Abs(t)), 3.6f);
            E(39.5f, 50.5f, 11.5f, 7.5f);   // 엉덩이
            E(36f, 44.5f, 9.5f, 12.5f);     // 몸통
            RE(31.5f, 42f, 6f, 11f, -12f);  // 가슴
            E(29.5f, 56.3f, 3.3f, 1.9f);    // 앞발
            E(34.8f, 56.6f, 3.1f, 1.7f);
            Head(30f, 25.5f, 9f, p.Head, 0f, Eyes.Side);
        }

        void DrawStretch(Pose p)
        {
            float a = p.Amount;
            float rearY = 42f - 2f * a;
            Curve(P(51, rearY - 1), P(57, rearY - 6), P(55, rearY - 14), P(59, rearY - 20), 3.6f);
            Line(45f, rearY + 3f, 46f, 56.5f, 5f);     // 뒷다리
            Line(41f, rearY + 4f, 41.5f, 56.5f, 4.6f);
            E(44f, rearY, 9f, 8f);                     // 엉덩이(위로)
            RE(35f, 46.5f, 13f, 6.5f, -16f);           // 몸통(앞으로 기울임)
            E(25f, 51f, 6.2f, 5f);                     // 가슴(낮게)
            Line(25f, 55.5f, 12f - 3f * a, 56.3f, 4.2f); // 앞다리 쭉
            Line(24f, 56f, 15f - 3f * a, 56.6f, 3.8f);
            Head(18f - a, 45f + a, 8f, -8f, 0.1f, Eyes.Closed);   // 기지개 켤 때는 눈을 질끈
        }

        void DrawSleep(Pose p)
        {
            float b = p.Breath;
            Curve(P(52, 55), P(51, 58), P(30, 58.3f), P(19, 56.3f), 3.4f); // 몸을 감싼 꼬리
            E(37f, 50.5f - b * 0.35f, 16f, 7.5f + b * 0.45f);
            Head(24.5f, 49.2f - b * 0.3f, 7f, -18f, 0.3f, Eyes.Closed);
        }

        void DrawWeak(Pose p)
        {
            float b = p.Breath;
            Curve(P(49, 54), P(52, 57.8f), P(40, 58), P(31, 57), 3f);
            E(38f, 50.5f - b * 0.3f, 12.5f, 7.5f + b * 0.35f);
            Head(27f, 48.5f + b * 0.4f, 7.4f, 28f, 0.85f, Eyes.Half); // 고개 푹, 귀 납작
        }

        void DrawFlop(Pose p)
        {
            Curve(P(54, 53), P(61, 51.5f), P(65, 55), P(69, 55.5f - p.Tail * 4f), 3f);
            Line(52f, 56f, 62f, 57f, 3.2f);   // 뒷다리 늘어짐
            E(37.5f, 53f, 18f, 5f);           // 납작한 몸
            Line(22f, 56.4f, 9f, 57f, 3.2f);  // 앞발 쭉
            Head(16.5f, 52f, 6.6f, -6f, 0.35f, Eyes.Closed);
        }

        void DrawRun(Pose p)
        {
            double ph = p.Tail * 2.0 * Math.PI;
            float s = (float)Math.Sin(ph);
            float by = -(float)((1 - Math.Cos(2 * ph)) / 2.0) * 2.5f;
            Curve(P(50, 41 + by), P(57, 38 + by), P(62, 36 + s * 3f + by), P(67, 32 + s * 4f + by), 3.4f);
            Leg(29f, 46f + by, s * 38f);
            Leg(32f, 46.5f + by, (float)Math.Sin(ph + 0.9) * 38f);
            Leg(44f, 45f + by, -s * 38f);
            Leg(47f, 45.5f + by, (float)Math.Sin(ph + Math.PI + 0.9) * 38f);
            RE(37f, 43f + by, 14f, 6.6f, s * 5f);
            Head(22.5f, 36f + by * 0.6f, 7.5f, -4f + s * 3f, 0.15f, Eyes.Side);
        }

        /// <summary>제자리 걷기: 대각선 다리가 짝을 이뤄 번갈아 딛고, 꼬리는 세워서 살랑거린다.</summary>
        void DrawWalk(Pose p)
        {
            double ph = p.Tail * 2.0 * Math.PI;
            float bob = -(float)Math.Abs(Math.Sin(ph)) * 0.8f;
            float sway = (float)Math.Sin(ph) * 1.5f;
            Curve(P(50, 42 + bob), P(57, 40 + bob), P(59 + sway * 0.5f, 32 + bob), P(56 + sway, 26 + bob), 3.4f);
            WalkLeg(32f, 47.5f + bob, ph + Math.PI);  // 앞다리(먼 쪽)
            WalkLeg(47f, 47f + bob, ph);              // 뒷다리(먼 쪽)
            RE(37f, 44f + bob, 13.5f, 6.8f, 0f);
            WalkLeg(29f, 47f + bob, ph);              // 앞다리(가까운 쪽)
            WalkLeg(44f, 46.5f + bob, ph + Math.PI);  // 뒷다리(가까운 쪽)
            Head(23f, 35f + bob * 0.5f, 7.5f, -2f, 0.1f, Eyes.Side);
        }

        void WalkLeg(float hx, float hy, double phase)
        {
            const float len = 10f;
            double rad = Math.Sin(phase) * 22.0 * Math.PI / 180.0;
            float lift = (float)Math.Max(0, Math.Cos(phase)) * 1.8f; // 앞으로 내딛는 동안 발을 듦
            float ex = hx - (float)Math.Sin(rad) * len;
            float ey = hy + (float)Math.Cos(rad) * len - lift;
            if (ey > 57f) ey = 57f;
            Line(hx, hy, ex, ey, 3.2f);
        }

        void Leg(float hx, float hy, float deg)
        {
            const float len = 11f;
            double rad = deg * Math.PI / 180.0;
            float ex = hx - (float)Math.Sin(rad) * len;
            float ey = hy + (float)Math.Cos(rad) * len;
            if (ey > 56.4f) ey = 56.4f;
            Line(hx, hy, ex, ey, 3.4f);
        }

        void DrawLifted(Pose p)
        {
            float s = p.Tail;
            GraphicsState st = g.Save();
            g.TranslateTransform(36f, 6f);  // 목덜미를 잡힌 지점 기준으로 흔들림
            g.RotateTransform(s * 6f);
            g.TranslateTransform(-36f, -6f);
            Curve(P(38, 44), P(39, 50), P(36 + s * 2f, 54), P(38 + s * 4f, 57), 3f);
            Line(33f, 42f, 32f + s, 51f, 3.4f);
            Line(41f, 42f, 42f + s, 51f, 3.4f);
            E(37f, 33f, 7.6f, 12f);
            Line(33f, 25f, 31f + s * 0.5f, 33f, 3f);
            Line(40.5f, 25f, 42.5f + s * 0.5f, 33f, 3f);
            Head(36f, 15.5f, 8.2f, s * 4f, 0.25f, Eyes.Front);
            g.Restore(st);
        }
    }
}

using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace SysCat
{
    /// <summary>
    /// 도트 고양이 렌더러. 32x32 논리 픽셀 스프라이트를 1비트 마스크(행마다 ulong)로 한 번만 만들어 두고,
    /// 그릴 때 채우기/외곽선 색을 입혀 정수 배율로 확대(최근접 이웃)해서 DIB에 기록한다.
    /// 색마다 스프라이트를 따로 저장하지 않는다. GDI+를 쓰지 않으므로 안티앨리어싱이 생기지 않는다.
    /// </summary>
    internal sealed class CatRenderer : IDisposable
    {
        const int Logical = 32;          // 스프라이트 논리 해상도
        const int LW = Logical + 2;      // 외곽선이 들어갈 좌우 여백 1px
        const int LH = Logical + 1;      // 발 아래 외곽선 1행
        const int GroundRow = 31;        // 발이 닿는 행

        int n;                           // 정수 배율 (논리 1px = 화면 n x n px)
        int w, h;
        IntPtr memDC, dib, oldObj, bits;

        public int Width { get { return w; } }
        public int Height { get { return h; } }
        public int GroundPx { get { return (GroundRow + 1) * n; } }
        /// <summary>들어 올릴 때 커서가 올 지점(들린 자세의 정수리, 논리 16,2).</summary>
        public int GrabX { get { return (1 + 16) * n + n / 2; } }
        public int GrabY { get { return 2 * n + n / 2; } }
        /// <summary>툴팁을 붙일 머리 위쪽 기준선.</summary>
        public int TipTop { get { return 9 * n; } }

        /// <summary>
        /// 크기 설정(Smooth와 같은 배율 k = 크기/48 x DPI)을 정수 배율로 바꾼다.
        /// 도트 고양이 1px ≈ Smooth 디자인 2.25단위이므로 n = round(k x 2.25), 최소 1.
        /// </summary>
        static int PixelScale(float k)
        {
            int v = (int)(k * 2.25f + 0.5f);
            return v < 1 ? 1 : v;
        }

        public CatRenderer(float scale) { Resize(scale); }

        public void Resize(float scale)
        {
            FreeSurfaces();
            n = PixelScale(scale);
            w = LW * n;
            h = LH * n;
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
            keyValid = false;
        }

        void FreeSurfaces()
        {
            if (memDC != IntPtr.Zero)
            {
                if (oldObj != IntPtr.Zero) Native.SelectObject(memDC, oldObj);
                Native.DeleteDC(memDC); memDC = IntPtr.Zero; oldObj = IntPtr.Zero;
            }
            if (dib != IntPtr.Zero) { Native.DeleteObject(dib); dib = IntPtr.Zero; bits = IntPtr.Zero; }
        }

        public void Dispose() { FreeSurfaces(); }

        /// <summary>외곽선 색: Smooth와 같은 규칙(같은 계열의 밝은/진한 톤, A = 최대 불투명도).</summary>
        public static Color OutlineFor(Color c)
        {
            int lum = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
            if (lum < 140)
                return Color.FromArgb(150, c.R + (255 - c.R) * 55 / 100, c.G + (255 - c.G) * 55 / 100, c.B + (255 - c.B) * 55 / 100);
            return Color.FromArgb(170, c.R / 2, c.G / 2, c.B / 2);
        }

        // ------------------------------------------------------------------ 동작 → 프레임

        int lastFrame = -1, lastDy; int lastFill, lastOut; bool lastOutline, keyValid;
        internal int LastFrame, LastDy;   // 마지막으로 고른 프레임(시트/테스트용)

        public void Invalidate() { keyValid = false; }

        /// <summary>
        /// 코어가 정한 동작을 프레임 번호와 수직 이동으로 바꿔 그린다. 같은 프레임이면 그리지 않고 false.
        /// interval: 다음 프레임 간격(실제 ms). 0이면 정지 자세(다음 행동까지 기다림).
        /// </summary>
        public bool Frame(AnimState a, Color fill, Color outlineColor, bool outline, out int interval)
        {
            int dy;
            int f = Pick(a, out dy, out interval);
            LastFrame = f; LastDy = dy;
            int fa = fill.ToArgb(), oa = outlineColor.ToArgb();
            if (keyValid && f == lastFrame && dy == lastDy && fa == lastFill && oa == lastOut && outline == lastOutline) return false;
            Draw(Frames[f], EyeMasks[f], dy, fill, outlineColor, outline);
            lastFrame = f; lastDy = dy; lastFill = fa; lastOut = oa; lastOutline = outline; keyValid = true;
            return true;
        }

        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        /// <summary>-1..1 값을 꼬리 프레임 5단계(0..4)로.</summary>
        static int Lean5(double v) { return Clamp((int)Math.Floor((v + 1) * 2.5), 0, 4); }

        static int Pick(AnimState a, out int dy, out int interval)
        {
            dy = 0;
            double el = a.T;
            double f = a.Len > 0 ? el / a.Len : 0;
            switch (a.Act)
            {
                case Act.Lifted:
                {
                    double s = Math.Sin(a.Clock / 1100.0 * 2 * Math.PI);
                    interval = 80;
                    return FLift + (s < -0.4 ? 0 : (s > 0.4 ? 2 : 1));
                }
                case Act.Drop:
                    interval = 40;
                    if (el < 110) { double q = el / 110; dy = -(int)Math.Round(3.5 * (1 - q * q)); return FSit + 2; }
                    return (el - 110) / (a.Len - 110) < 0.45 ? FSquash : FSit + 2;

                case Act.Happy:
                    interval = 40;
                    return Happy(el, out dy);

                case Act.Walk:
                case Act.Run:
                {
                    bool run = a.Act == Act.Run;
                    int idx = (int)(a.GaitPhase * 4) & 3;
                    double realMs = a.GaitPeriod / a.Speed;
                    // 프레임은 한 걸음에 4장. 간격은 프레임 길이의 절반 정도로 잡아 프레임을 놓치지 않게 한다.
                    interval = Clamp((int)(realMs / 8), 35, 90);
                    if (run) { dy = RunBob[idx]; return FRun + idx; }
                    return FWalk + idx;   // 걷기의 위아래 흔들림은 프레임에 들어 있다(발은 땅에)
                }

                case Act.Sleep:
                    interval = 250;
                    return FSleep + ((1 - Math.Cos(a.Clock / 4200 * 2 * Math.PI)) / 2 > 0.5 ? 1 : 0);

                case Act.Sigh:
                    interval = 100;
                    return FWeak + (Math.Sin(Math.PI * f) > 0.35 ? 1 : 0);
                case Act.Weak:
                    interval = 0;
                    return FWeak;

                case Act.Twitch:
                {
                    double t = Math.Abs(Math.Sin(2 * Math.PI * f));
                    interval = 80;
                    return FFlop + (t > 0.66 ? 2 : (t > 0.25 ? 1 : 0));
                }
                case Act.Flop:
                    interval = 0;
                    return FFlop;

                case Act.Wag:
                    interval = 80;
                    return FSit + Lean5(Math.Sin(el / 650 * 2 * Math.PI) * Math.Sin(Math.PI * f));
                case Act.Tilt:
                    interval = 90;
                    return Math.Sin(Math.PI * f) > 0.4 ? FTilt : FSit + 2;
                case Act.Stretch:
                {
                    double s = el < 450 ? el / 450 : (el > a.Len - 450 ? (a.Len - el) / 450 : 1);
                    s = s * s * (3 - 2 * s);
                    interval = 60;
                    return s > 0.6 ? FStretch + 1 : (s > 0.08 ? FStretch : FSit + 2);
                }
                default:
                    interval = 0;
                    return FSit + 2;
            }
        }

        static int Happy(double ms, out int dy)
        {
            dy = 0;
            if (ms < 1200)
            {
                double a = ms < 350 ? ms / 350 : (ms > 950 ? (1200 - ms) / 250 : 1);
                return a > 0.6 ? FStretch + 1 : (a > 0.08 ? FStretch : FUp + 1);
            }
            if (ms < 2100)
            {
                double f = ((ms - 1200) % 450) / 450;
                dy = -(int)Math.Round(Math.Sin(Math.PI * f) * 3);
                return f > 0.88 ? FSquashUp : FUp + 1;
            }
            double s = Math.Sin((ms - 2100) / 120 * Math.PI);
            return FUp + (s < -0.3 ? 0 : (s > 0.3 ? 2 : 1));
        }

        // ------------------------------------------------------------------ 그리기

        /// <summary>마스크 → (외곽선) → 색 입히기(눈은 흰색) → n배 확대. 논리 행 하나를 화면 n행으로 복사한다.</summary>
        unsafe void Draw(ulong[] m, ulong[] eyes, int dy, Color fill, Color oc, bool outline)
        {
            uint fc = Premul(fill.A, fill);
            uint occ = Premul(oc.A, oc);
            uint ec = Premul(fill.A, Color.White);
            uint* dst = (uint*)bits;
            for (int y = 0; y < LH; y++)
            {
                int sy = y - dy;
                ulong fr = Row(m, sy);
                ulong er = Row(eyes, sy) & fr;
                ulong orow = 0;
                if (outline)
                {
                    ulong u = Row(m, sy - 1), d = Row(m, sy + 1);
                    ulong v = fr | u | d;
                    orow = (v | (v << 1) | (v >> 1)) & ~fr;
                }
                uint* line = dst + y * n * w;
                for (int x = 0; x < LW; x++)
                {
                    ulong bit = 1UL << x;
                    uint c = (fr & bit) != 0 ? ((er & bit) != 0 ? ec : fc) : ((orow & bit) != 0 ? occ : 0u);
                    uint* p = line + x * n;
                    for (int i = 0; i < n; i++) p[i] = c;
                }
                for (int r = 1; r < n; r++)
                    Buffer.MemoryCopy(line, line + r * w, w * 4, w * 4);
            }
        }

        static ulong Row(ulong[] m, int y) { return y >= 0 && y < LH ? m[y] : 0UL; }

        static uint Premul(byte a, Color c)
        {
            return ((uint)a << 24) | ((uint)(c.R * a / 255) << 16) | ((uint)(c.G * a / 255) << 8) | (uint)(c.B * a / 255);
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

        /// <summary>트레이 아이콘용 32x32 HICON (앉은 자세를 1배로, 호출자가 DestroyIcon).</summary>
        public static IntPtr CreateIconHandle(Color fill)
        {
            using (CatRenderer r = new CatRenderer(0.01f))
            {
                r.Draw(Frames[FSit + 2], EyeMasks[FSit + 2], 0, fill, OutlineFor(fill), true);
                using (Bitmap src = new Bitmap(r.w, r.h, r.w * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, r.bits))
                using (Bitmap ico = src.Clone(new Rectangle(3, 5, 28, 28), System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    return ico.GetHicon();
            }
        }

        // ------------------------------------------------------------------ 스프라이트 (시작 시 한 번 생성)

        // 프레임 번호
        const int FSit = 0;        // 앉기 + 꼬리 5단계 (2 = 가운데)
        const int FTilt = 5;       // 고개 갸웃
        const int FUp = 6;         // 꼬리 세운 앉기 3단계 (기쁨)
        const int FSquash = 9;     // 착지 찌그러짐
        const int FSquashUp = 10;  // 꼬리 세운 채 찌그러짐
        const int FStretch = 11;   // 기지개 2단계
        const int FWalk = 13;      // 걷기 4장
        const int FRun = 17;       // 뛰기 4장
        const int FSleep = 21;     // 잠 2장 (숨 내쉼/들이쉼)
        const int FWeak = 23;      // 웅크림 2장 (평소/한숨)
        const int FFlop = 25;      // 늘어짐 + 꼬리 경련 3단계
        const int FLift = 28;      // 들림 흔들림 3단계
        const int FrameCount = 31;

        static readonly int[] WalkBob = { 0, -1, 0, -1 };
        static readonly int[] RunBob = { -2, -1, 0, -1 };

        // 부품 그림 ('#' = 칠함). 고양이는 왼쪽을 본다.
        // 외곽선 없이도 형태가 읽히도록 굵게 그린다: 귀는 밑변 2~3px, 꼬리와 다리는 2px, 다리 사이는 띄운다.
        static readonly string[] Head = {
            ".##......##.",
            ".###....###.",
            ".##########.",
            "############",
            "############",
            "############",
            "############",
            ".##########.",
            "..########..",
        };
        static readonly string[] HeadTilt = {   // 왼쪽으로 갸웃: 왼쪽 귀가 내려가고 오른쪽 귀가 선다
            ".........##.",
            ".##.....###.",
            ".###.######.",
            "############",
            "############",
            "############",
            "############",
            ".##########.",
            "..########..",
        };
        static readonly string[] HeadSide = {   // 옆모습: 주둥이가 왼쪽으로
            "..##..##..",
            "..###.###.",
            ".#########",
            "##########",
            "##########",
            "##########",
            ".########.",
            "..######..",
        };
        static readonly string[] HeadDown = {   // 고개 숙임: 귀가 옆으로 처짐
            "##.......##",
            "###.....###",
            ".#########.",
            "###########",
            "###########",
            ".#########.",
            "..#######..",
        };
        static readonly string[] BodySit = {
            "..#########.....",
            "..##########....",
            ".############...",
            ".#############..",
            ".#############..",
            ".##############.",
            ".##############.",
            ".##############.",
            ".##############.",
            ".##############.",
            ".##############.",
            "..#############.",
            "..##.##########.",
            ".###.#########..",
        };
        static readonly string[] Torso = {
            "..###########..",
            ".#############.",
            "###############",
            "###############",
            "###############",
            ".#############.",
            "..###########..",
        };
        static readonly string[] Stretch = {    // 기지개(꼬리 제외): 머리와 가슴은 낮게, 엉덩이는 위로, 앞발은 앞으로 쭉
            "...................######..",
            ".................#########.",
            "...............############",
            ".............##############",
            ".##......##################",
            ".###....###################",
            ".##########################",
            "####################..##.##",
            "##################....##.##",
            "################......##.##",
            "##############........##.##",
            ".###########..........##.##",
            "###############.......##.##",
        };
        static readonly string[] BodyWeak = {   // 웅크림: 둥글게 솟은 등
            ".....#####.....",
            "...#########...",
            "..###########..",
            ".#############.",
            "###############",
            "###############",
            "###############",
            "###############",
            ".#############.",
        };
        static readonly string[] Sleep = {      // 동그랗게 말아 잠 (머리 포함)
            ".##...##..........",
            ".###.###..######..",
            ".###############..",
            "#################.",
            "##################",
            "##################",
            "##################",
            ".################.",
        };
        static readonly string[] BodyFlop = {   // 옆으로 누운 몸
            "..###################..",
            ".#####################.",
            "#######################",
            "#######################",
            ".#####################.",
        };
        static readonly string[] BodyLift = {
            ".#######.",
            "#########",
            "#########",
            "#########",
            "#########",
            "#########",
            "#########",
            "#########",
            "#########",
            ".#######.",
            "..#####..",
        };

        // 정적 필드는 선언 순서대로 초기화되므로 부품 그림 뒤에 둔다
        static readonly ulong[][] EyeMasks = new ulong[FrameCount][];   // 프레임별 눈(흰색) 마스크, Build가 채운다
        static readonly ulong[][] Frames = Build();

        sealed class M
        {
            public readonly ulong[] R = new ulong[LH];
            public readonly ulong[] E = new ulong[LH];   // 눈
            /// <summary>눈: (x,y)부터 w x h 칸 (뜬 눈 1x2, 감은 눈 2x1, 지친 눈 1x1).</summary>
            public void Eye(int x, int y, int w, int h)
            {
                for (int yy = y; yy < y + h; yy++)
                    for (int xx = x; xx < x + w; xx++)
                        if (xx + 1 >= 0 && xx + 1 < LW && yy >= 0 && yy < LH) E[yy] |= 1UL << (xx + 1);
            }
            public void Set(int x, int y)
            {
                x += 1; // 왼쪽 외곽선 여백
                if (x >= 0 && x < LW && y >= 0 && y < LH) R[y] |= 1UL << x;
            }
            public void Art(string[] a, int x, int y)
            {
                for (int r = 0; r < a.Length; r++)
                    for (int c = 0; c < a[r].Length; c++)
                        if (a[r][c] == '#') Set(x + c, y + r);
            }
            /// <summary>두께 1~2의 직선 (가파르면 가로로, 완만하면 세로로 두껍게).</summary>
            public void Line(int x0, int y0, int x1, int y1, int thick)
            {
                int dx = Math.Abs(x1 - x0), dy = Math.Abs(y1 - y0);
                int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, err = dx - dy;
                bool steep = dy > dx;
                while (true)
                {
                    Set(x0, y0);
                    if (thick > 1) { if (steep) Set(x0 + 1, y0); else Set(x0, y0 + 1); }
                    if (x0 == x1 && y0 == y1) break;
                    int e2 = 2 * err;
                    if (e2 > -dy) { err -= dy; x0 += sx; }
                    if (e2 < dx) { err += dx; y0 += sy; }
                }
            }
            public void Path(int thick, params int[] p)
            {
                for (int i = 0; i + 3 < p.Length; i += 2) Line(p[i], p[i + 1], p[i + 2], p[i + 3], thick);
            }
        }

        static ulong[][] Build()
        {
            ulong[][] f = new ulong[FrameCount][];

            // 앉기: 머리 + 몸 + 꼬리(-2..2 기울기)
            for (int i = 0; i < 5; i++)
            {
                M m = new M(); SitBase(m, Head);
                int l = i - 2;
                m.Path(2, 22, 30, 25, 30, 26, 28, 27 + l / 2, 25, 27 + l, 22, 26 + l, 20);
                SitEyes(m, 13);
                Store(f, FSit + i, m);
            }
            { M m = new M(); SitBase(m, HeadTilt); m.Path(2, 22, 30, 25, 30, 26, 28, 27, 25, 27, 22, 26, 20); m.Eye(10, 14, 1, 2); m.Eye(13, 13, 1, 2); Store(f, FTilt, m); }
            // 꼬리 세움 (기쁨)
            for (int i = 0; i < 3; i++)
            {
                M m = new M(); SitBase(m, Head);
                int s = i - 1;
                m.Path(2, 23, 29, 25, 28, 26, 25, 26, 22, 26 + s, 19, 25 + 2 * s, 17);
                SitEyes(m, 13);
                Store(f, FUp + i, m);
            }
            Store(f, FSquash, Squash(false));
            Store(f, FSquashUp, Squash(true));

            // 기지개: 0 = 몸을 낮추며 앞발을 내밂, 1 = 끝까지
            {
                M m = new M();
                m.Art(BodyWeak, 12, 23);
                m.Art(Head, 3, 20);
                m.Path(2, 12, 30, 2, 30);
                m.Path(2, 26, 26, 28, 23, 28, 19, 27, 17);
                m.Eye(5, 25, 2, 1); m.Eye(9, 25, 2, 1);      // 기지개 켤 때는 눈을 질끈
                Store(f, FStretch, m);
            }
            {
                M m = new M();
                m.Art(Stretch, 2, 19);
                m.Path(2, 27, 20, 29, 17, 29, 13, 28, 11);
                m.Eye(5, 26, 2, 1); m.Eye(9, 26, 2, 1);
                Store(f, FStretch + 1, m);
            }

            // 걷기 4장: 0: 대각선 쌍 A 앞/B 뒤, 1: A 지탱·B 들어 옮김, 2: A 뒤/B 앞, 3: B 지탱·A 들어 옮김
            int[] swA = { 2, 0, -2, 0 }, liftA = { 0, 0, 0, 2 }, liftB = { 0, 2, 0, 0 };
            for (int i = 0; i < 4; i++)
            {
                M m = new M();
                int a = swA[i], b = -swA[i], y = WalkBob[i];   // y: 몸이 1px 올라가는 순간(다리는 땅까지 늘어남)
                Leg(m, 13, 25 + y, b, liftB[i]); Leg(m, 22, 25 + y, a, liftA[i]);   // 먼 쪽 (앞=B, 뒤=A)
                m.Art(Torso, 10, 20 + y);
                m.Art(HeadSide, 2, 14 + y);
                Leg(m, 10, 25 + y, a, liftA[i]); Leg(m, 19, 25 + y, b, liftB[i]);   // 가까운 쪽 (앞=A, 뒤=B)
                int sw = i == 1 ? 1 : (i == 3 ? -1 : 0);
                m.Path(2, 24, 22, 26, 20, 27, 17, 26 + sw, 14);
                m.Eye(5, 17 + y, 1, 2);                      // 옆모습은 눈 하나
                Store(f, FWalk + i, m);
            }

            // 뛰기 4장 (갤럽): 쭉 뻗음 → 앞발 착지 → 모음 → 뒷발 차기
            int[][] run = {
                new[] { 4, 4, -4, -4 },   // 공중: 앞다리 앞으로, 뒷다리 뒤로 (+ = 앞쪽)
                new[] { 0, 2, -3, -2 },
                new[] { -1, -1, 1, 1 },   // 다리를 몸 아래로 모음
                new[] { 2, 0, 0, -2 },
            };
            for (int i = 0; i < 4; i++)
            {
                M m = new M();
                int[] r = run[i];
                RunLeg(m, 13, 26, r[1]); RunLeg(m, 22, 26, r[3]);
                m.Art(Torso, 10, 20);
                m.Art(HeadSide, 1, 15);
                RunLeg(m, 10, 26, r[0]); RunLeg(m, 19, 26, r[2]);
                int tw = i % 2 == 0 ? 0 : -1;
                m.Path(2, 24, 22, 27, 21, 29, 20 + tw, 30, 20 + tw);
                m.Eye(4, 18, 1, 2);
                Store(f, FRun + i, m);
            }

            // 잠 2장 (숨을 들이쉬면 등이 1px 오른다)
            for (int i = 0; i < 2; i++)
            {
                M m = new M();
                m.Art(Sleep, 6, 24);
                if (i == 1) m.Path(1, 17, 24, 22, 24);
                m.Eye(8, 28, 2, 1); m.Eye(11, 28, 2, 1);     // 감은 눈
                Store(f, FSleep + i, m);
            }
            // 웅크림 2장 (한숨: 등이 부풂)
            for (int i = 0; i < 2; i++)
            {
                M m = new M();
                m.Art(BodyWeak, 12, 23);
                if (i == 1) m.Path(1, 18, 22, 21, 22);
                m.Art(HeadDown, 3, 25);
                m.Path(2, 26, 30, 29, 30);                   // 바닥에 늘어뜨린 꼬리
                m.Eye(6, 28, 1, 1); m.Eye(9, 28, 1, 1);      // 힘없는 눈
                Store(f, FWeak + i, m);
            }
            // 늘어짐: 옆으로 누워 다리를 뻗음 + 꼬리 경련
            for (int i = 0; i < 3; i++)
            {
                M m = new M();
                m.Art(BodyFlop, 7, 26);
                m.Art(HeadSide, 0, 23);
                m.Path(2, 26, 30, 30, 30);                   // 뒷다리
                m.Path(2, 27, 26, 29, 25, 30, 24 - i);       // 꼬리
                m.Eye(2, 27, 2, 1);                          // 옆모습, 감은 눈
                Store(f, FFlop + i, m);
            }
            // 들림 (정수리를 잡혀 대롱대롱): 흔들림 -1, 0, +1
            for (int i = 0; i < 3; i++)
            {
                M m = new M();
                int s = i - 1;
                m.Art(Head, 10, 0);
                m.Art(BodyLift, 11, 9);
                m.Line(10, 10, 9 + s, 16, 2); m.Line(19, 10, 19 + s, 16, 2);   // 앞다리
                m.Line(12, 18, 11 + s, 23, 2); m.Line(17, 18, 17 + s, 23, 2);  // 뒷다리
                m.Path(2, 15, 20, 15, 24, 16 + s, 27, 17 + 2 * s, 29);        // 꼬리
                m.Eye(13, 4, 1, 2); m.Eye(18, 4, 1, 2);      // 정면
                Store(f, FLift + i, m);
            }
            return f;
        }

        static void SitBase(M m, string[] head)
        {
            m.Art(BodySit, 7, 18);
            m.Art(head, 7, 9);
        }

        static void Store(ulong[][] f, int i, M m) { f[i] = m.R; EyeMasks[i] = m.E; }

        static void SitEyes(M m, int y) { m.Eye(10, y, 1, 2); m.Eye(13, y, 1, 2); }   // 얼굴 왼쪽으로 모인 두 눈

        static M Squash(bool tailUp)
        {
            M m = new M();
            // 앉은 몸에서 두 행을 빼고 옆으로 1px씩 넓힌다(바닥은 그대로)
            int y = 20;
            for (int r = 0; r < BodySit.Length; r++)
            {
                if (r == 4 || r == 8) continue;
                string row = BodySit[r];
                for (int c = 0; c < row.Length; c++)
                    if (row[c] == '#') { m.Set(7 + c, y); m.Set(6 + c, y); m.Set(8 + c, y); }
                y++;
            }
            m.Art(Head, 7, 11);
            if (tailUp) m.Path(2, 23, 30, 25, 29, 26, 26, 26, 23, 25, 21);
            else m.Path(2, 23, 30, 26, 30, 27, 28, 28, 26, 28, 24);
            SitEyes(m, 15);
            return m;
        }

        static void Leg(M m, int hx, int hy, int swing, int lift)
        {
            if (lift > 0)
            {
                // 들어 옮기는 다리: 무릎을 앞으로 굽혀 발이 땅에서 뜬다
                m.Line(hx, hy, hx - 1, GroundRow - lift - 1, 2);
                m.Line(hx - 1, GroundRow - lift - 1, hx, GroundRow - lift, 2);
                return;
            }
            m.Line(hx, hy, hx - swing, GroundRow, 2);
        }

        static void RunLeg(M m, int hx, int hy, int swing)
        {
            int fy = hy + 5;
            m.Line(hx, hy, hx - swing, fy, 2);
        }

    }
}

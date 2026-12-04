using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace SysCat
{
    /// <summary>
    /// 설정. %APPDATA%\SysCat\settings.ini 에 key=value 형식으로 저장한다.
    /// 시작 시 한 번 읽고, 사용자가 설정을 바꾸거나 고양이를 옮겼을 때만 쓴다.
    /// </summary>
    internal sealed class Settings
    {
        public string Name = "나비";
        public int Size = 48;            // 논리 픽셀(100% 배율 기준)
        public int AnimSpeed = 100;      // %
        public bool Outline = true;      // 배경과 구분되는 얇은 외곽선

        public Color BaseColor = Color.FromArgb(0x55, 0x55, 0x5B);
        public Color CpuColor = Color.FromArgb(0xF2, 0xB1, 0x1B);
        public Color MemColor = Color.FromArgb(0x93, 0x5F, 0xD6);
        public Color TempColor = Color.FromArgb(0xE0, 0x3A, 0x30);
        public Color ChargeColor = Color.FromArgb(0x39, 0xB5, 0x6A);
        public Color LowBatColor = Color.FromArgb(0xF0, 0x74, 0x1A);

        public bool EnableCpu = true, EnableMem = true, EnableTemp = true,
                    EnableCharge = true, EnableLowBat = true, EnableSleep = true;

        public int WalkStart = 10;       // % 이상이면 걷기
        public int RunStart = 50;        // % 이상이면 뛰기
        public int CpuHigh = 70;         // % 이상이면 색상 변화(최고 속도)
        public int MemHigh = 85;         // %
        public int TempHigh = 85;        // °C
        public int LowBat = 20;          // %
        public int SleepIdleMin = 5;     // 분
        public int SleepCpuMax = 15;     // %
        public int SampleSec = 3;        // 초

        // 상태가 겹칠 때의 우선순위(앞이 먼저). 배열은 바꾸지 않고 통째로 교체한다(Clone이 얕은 복사).
        public static readonly string[] DefaultMotionOrder = { "lowbat", "run", "mem", "sleep", "walk" };
        public static readonly string[] DefaultColorOrder = { "temp", "lowbat", "cpu", "mem", "charge" };
        public string[] MotionOrder = DefaultMotionOrder;
        public string[] ColorOrder = DefaultColorOrder;

        public bool HideFullscreen = true;
        public int PosX = int.MinValue, PosY = int.MinValue;

        public bool HasPosition { get { return PosX != int.MinValue && PosY != int.MinValue; } }

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SysCat"); }
        }
        /// <summary>판마다 따로 쓰는 설정 파일 (Smooth: settings.ini, Pixel: settings.pixel.ini).</summary>
        public static string FilePath { get { return Path.Combine(Dir, Edition.SettingsFile); } }

        public Settings Clone() { return (Settings)MemberwiseClone(); }

        public void Clamp()
        {
            if (Name == null || Name.Trim().Length == 0) Name = "나비";
            Name = Name.Trim();
            if (Name.Length > 20) Name = Name.Substring(0, 20);
            Size = Lim(Size, 24, 192);
            AnimSpeed = Lim(AnimSpeed, 25, 300);
            WalkStart = Lim(WalkStart, 1, 90);
            RunStart = Lim(RunStart, WalkStart + 5, 100);
            CpuHigh = Lim(CpuHigh, 20, 100);
            MemHigh = Lim(MemHigh, 20, 100);
            TempHigh = Lim(TempHigh, 40, 110);
            LowBat = Lim(LowBat, 5, 60);
            SleepIdleMin = Lim(SleepIdleMin, 1, 240);
            SleepCpuMax = Lim(SleepCpuMax, 1, 100);
            SampleSec = Lim(SampleSec, 3, 10);
            MotionOrder = FixMotionOrder(Order(MotionOrder, DefaultMotionOrder));
            ColorOrder = Order(ColorOrder, DefaultColorOrder);
        }

        static int Lim(int v, int lo, int hi) { return v < lo ? lo : (v > hi ? hi : v); }

        /// <summary>알 수 없는 항목과 중복을 버리고, 빠진 항목은 기본 순서대로 뒤에 붙인다.</summary>
        static string[] Order(string[] v, string[] all)
        {
            System.Collections.Generic.List<string> r = new System.Collections.Generic.List<string>();
            if (v != null)
                foreach (string x in v)
                {
                    string t = x == null ? "" : x.Trim().ToLowerInvariant();
                    if (Array.IndexOf(all, t) >= 0 && !r.Contains(t)) r.Add(t);
                }
            foreach (string t in all) if (!r.Contains(t)) r.Add(t);
            return r.ToArray();
        }

        /// <summary>
        /// 뛰는 동안에도 걷기 조건이 켜져 있으므로, 걷기가 뛰기보다 앞에 오면 영영 뛰지 않는다.
        /// 그런 순서는 뛰기를 걷기 바로 앞으로 옮겨 바로잡는다.
        /// </summary>
        public static string[] FixMotionOrder(string[] v)
        {
            int w = Array.IndexOf(v, "walk"), r = Array.IndexOf(v, "run");
            if (w < 0 || r < 0 || r < w) return v;
            System.Collections.Generic.List<string> l = new System.Collections.Generic.List<string>(v);
            l.RemoveAt(r);
            l.Insert(w, "run");
            return l.ToArray();
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            bool seeded = false;
            try
            {
                if (File.Exists(FilePath)) s.ReadFile(FilePath);
                else if (Edition.SeedFrom != null && File.Exists(Path.Combine(Dir, Edition.SeedFrom)))
                {
                    // 처음 실행: 다른 판의 설정을 한 번만 복사해 온다. 창 크기가 다르므로 위치는 빼고.
                    s.ReadFile(Path.Combine(Dir, Edition.SeedFrom));
                    s.PosX = s.PosY = int.MinValue;
                    seeded = true;
                }
            }
            catch (Exception ex) { Log.Error(ex); }
            s.Clamp();
            if (seeded) s.Save();
            return s;
        }

        void ReadFile(string path)
        {
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                int eq = raw.IndexOf('=');
                if (eq <= 0 || raw.StartsWith("#")) continue;
                Set(raw.Substring(0, eq).Trim(), raw.Substring(eq + 1).Trim());
            }
        }

        void Set(string k, string v)
        {
            switch (k)
            {
                case "Name": Name = v; break;
                case "Size": Size = I(v, Size); break;
                case "AnimSpeed": AnimSpeed = I(v, AnimSpeed); break;
                case "Outline": Outline = B(v, Outline); break;
                case "BaseColor": BaseColor = C(v, BaseColor); break;
                case "CpuColor": CpuColor = C(v, CpuColor); break;
                case "MemColor": MemColor = C(v, MemColor); break;
                case "TempColor": TempColor = C(v, TempColor); break;
                case "ChargeColor": ChargeColor = C(v, ChargeColor); break;
                case "LowBatColor": LowBatColor = C(v, LowBatColor); break;
                case "EnableCpu": EnableCpu = B(v, EnableCpu); break;
                case "EnableMem": EnableMem = B(v, EnableMem); break;
                case "EnableTemp": EnableTemp = B(v, EnableTemp); break;
                case "EnableCharge": EnableCharge = B(v, EnableCharge); break;
                case "EnableLowBat": EnableLowBat = B(v, EnableLowBat); break;
                case "EnableSleep": EnableSleep = B(v, EnableSleep); break;
                case "WalkStart": WalkStart = I(v, WalkStart); break;
                case "RunStart": RunStart = I(v, RunStart); break;
                case "CpuHigh": CpuHigh = I(v, CpuHigh); break;
                case "MemHigh": MemHigh = I(v, MemHigh); break;
                case "TempHigh": TempHigh = I(v, TempHigh); break;
                case "LowBat": LowBat = I(v, LowBat); break;
                case "SleepIdleMin": SleepIdleMin = I(v, SleepIdleMin); break;
                case "SleepCpuMax": SleepCpuMax = I(v, SleepCpuMax); break;
                case "SampleSec": SampleSec = I(v, SampleSec); break;
                case "MotionOrder": MotionOrder = v.Split(','); break;
                case "ColorOrder": ColorOrder = v.Split(','); break;
                case "HideFullscreen": HideFullscreen = B(v, HideFullscreen); break;
                case "PosX": PosX = I(v, PosX); break;
                case "PosY": PosY = I(v, PosY); break;
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# SysCat settings");
                W(sb, "Name", Name);
                W(sb, "Size", Size); W(sb, "AnimSpeed", AnimSpeed); W(sb, "Outline", Outline);
                W(sb, "BaseColor", Hex(BaseColor)); W(sb, "CpuColor", Hex(CpuColor)); W(sb, "MemColor", Hex(MemColor));
                W(sb, "TempColor", Hex(TempColor)); W(sb, "ChargeColor", Hex(ChargeColor)); W(sb, "LowBatColor", Hex(LowBatColor));
                W(sb, "EnableCpu", EnableCpu); W(sb, "EnableMem", EnableMem); W(sb, "EnableTemp", EnableTemp);
                W(sb, "EnableCharge", EnableCharge); W(sb, "EnableLowBat", EnableLowBat); W(sb, "EnableSleep", EnableSleep);
                W(sb, "WalkStart", WalkStart); W(sb, "RunStart", RunStart); W(sb, "CpuHigh", CpuHigh); W(sb, "MemHigh", MemHigh); W(sb, "TempHigh", TempHigh); W(sb, "LowBat", LowBat);
                W(sb, "SleepIdleMin", SleepIdleMin); W(sb, "SleepCpuMax", SleepCpuMax); W(sb, "SampleSec", SampleSec);
                W(sb, "MotionOrder", string.Join(",", MotionOrder)); W(sb, "ColorOrder", string.Join(",", ColorOrder));
                W(sb, "HideFullscreen", HideFullscreen);
                if (HasPosition) { W(sb, "PosX", PosX); W(sb, "PosY", PosY); }

                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        static void W(StringBuilder sb, string k, object v)
        {
            string s = v is bool ? ((bool)v ? "1" : "0") : Convert.ToString(v, CultureInfo.InvariantCulture);
            sb.Append(k).Append('=').Append(s).AppendLine();
        }

        static int I(string v, int d)
        {
            int r;
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r) ? r : d;
        }

        static bool B(string v, bool d)
        {
            if (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (v == "0" || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return d;
        }

        static Color C(string v, Color d)
        {
            int r;
            if (v.StartsWith("#") && v.Length == 7 &&
                int.TryParse(v.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r))
                return Color.FromArgb(255, (r >> 16) & 255, (r >> 8) & 255, r & 255);
            return d;
        }

        public static string Hex(Color c) { return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B); }
    }
}

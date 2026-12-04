using System;

namespace SysCat
{
    internal enum Motion { Idle, Sleep, Walk, Run, Flop, Weak }
    internal enum CatColor { Normal, Charging, HighMem, HighCpu, LowBattery, HighTemp }

    /// <summary>
    /// 히스테리시스 + 연속 확인 + 최소 유지 시간을 가진 on/off 상태.
    /// 진입 조건과 해제 조건을 분리해 경계값 근처에서 깜빡이지 않게 한다.
    /// </summary>
    internal sealed class Flag
    {
        public bool On;
        int pending;
        DateTime last = DateTime.MinValue;

        public bool Step(bool enter, bool exit, DateTime now, int confirm, double minHoldSec)
        {
            bool flip = On ? exit : enter;
            if (!flip) { pending = 0; return false; }
            pending++;
            if (pending < confirm || (now - last).TotalSeconds < minHoldSec) return false;
            On = !On; pending = 0; last = now;
            return true;
        }

        public void Force(bool v, DateTime now)
        {
            if (On != v) { On = v; last = now; }
            pending = 0;
        }
    }

    /// <summary>
    /// 측정값 → (움직임, 색상). 둘은 독립적으로 결정되어 동시에 표현된다.
    /// 우선순위는 설정에서 바꿀 수 있다. 기본값:
    /// 색상: 고온 > 배터리 부족 > CPU > 메모리 > 충전 > 평상시
    /// 움직임: 배터리 부족 > 뛰기 > 메모리 > 잠 > 걷기 > 평상시 (뛰기는 항상 걷기보다 앞)
    /// CPU 사용량은 걸음걸이 구간(앉기/걷기/뛰기)을 정하고, 구간 안에서는 GaitSpeed로 속도를 연속 조절한다.
    /// </summary>
    internal sealed class StateEngine
    {
        public double CpuAvg = double.NaN, MemAvg = double.NaN, TempAvg = double.NaN;
        public readonly Flag HighCpu = new Flag(), HighMem = new Flag(), HighTemp = new Flag(),
                             LowBat = new Flag(), Charging = new Flag(), Sleep = new Flag(),
                             Walking = new Flag(), Running = new Flag();
        public Motion Motion = Motion.Idle;
        public CatColor Color = CatColor.Normal;
        bool first = true;

        static double Ema(double prev, double v, double a)
        {
            return double.IsNaN(prev) ? v : prev + a * (v - prev);
        }

        public void Update(Snapshot s, Settings c, DateTime now, out bool chargeStarted)
        {
            chargeStarted = false;

            if (!double.IsNaN(s.Cpu)) CpuAvg = Ema(CpuAvg, s.Cpu, 0.35);
            MemAvg = Ema(MemAvg, s.Mem, 0.5);
            TempAvg = double.IsNaN(s.TempC) ? double.NaN : Ema(TempAvg, s.TempC, 0.5);
            double cpu = double.IsNaN(CpuAvg) ? 0 : CpuAvg;

            // 진입: 기준 이상이 2회 연속 / 해제: 기준-여유 미만이 2회 연속, 최소 유지 시간 이후
            HighCpu.Step(cpu >= c.CpuHigh, cpu < c.CpuHigh - 10, now, 2, 8);   // 색상
            Walking.Step(cpu >= c.WalkStart, cpu < c.WalkStart - 4, now, 2, 6); // 걸음걸이 구간
            Running.Step(cpu >= c.RunStart, cpu < c.RunStart - 6, now, 2, 6);
            HighMem.Step(MemAvg >= c.MemHigh, MemAvg < c.MemHigh - 5, now, 2, 15);
            if (double.IsNaN(TempAvg)) HighTemp.Force(false, now);
            else HighTemp.Step(TempAvg >= c.TempHigh, TempAvg < c.TempHigh - 5, now, 2, 15);

            if (s.HasBattery)
            {
                bool was = Charging.On;
                if (Charging.Step(s.Charging, !s.Charging, now, 1, 5) && Charging.On && !was && !first)
                    chargeStarted = true;
                if (s.Charging || s.AcOnline) LowBat.Force(false, now);
                else LowBat.Step(s.BatteryPct <= c.LowBat, s.BatteryPct > c.LowBat + 3, now, 2, 20);
            }
            else
            {
                Charging.Force(false, now);
                LowBat.Force(false, now);
            }

            Sleep.Step(s.IdleSec >= c.SleepIdleMin * 60.0 && cpu < c.SleepCpuMax,
                       s.IdleSec < 5 || cpu >= c.SleepCpuMax + 10, now, 1, 0);

            first = false;
            Resolve(c);
        }

        /// <summary>현재 플래그와 활성화 설정으로 움직임/색상을 다시 결정.</summary>
        /// 우선순위는 설정의 MotionOrder / ColorOrder 순서(앞이 먼저)이며, 처음 켜진 항목 하나가 이긴다.
        public void Resolve(Settings c)
        {
            Motion = Motion.Idle;
            foreach (string id in c.MotionOrder)
            {
                Motion m = MotionFor(id, c);
                if (m != Motion.Idle) { Motion = m; break; }
            }

            Color = CatColor.Normal;
            foreach (string id in c.ColorOrder)
            {
                CatColor k = ColorFor(id, c);
                if (k != CatColor.Normal) { Color = k; break; }
            }
        }

        Motion MotionFor(string id, Settings c)
        {
            switch (id)
            {
                case "lowbat": return c.EnableLowBat && LowBat.On ? Motion.Weak : Motion.Idle;
                case "run": return c.EnableCpu && Running.On ? Motion.Run : Motion.Idle;
                case "mem": return c.EnableMem && HighMem.On ? Motion.Flop : Motion.Idle;
                case "sleep": return c.EnableSleep && Sleep.On ? Motion.Sleep : Motion.Idle;
                case "walk": return c.EnableCpu && Walking.On ? Motion.Walk : Motion.Idle;
            }
            return Motion.Idle;
        }

        CatColor ColorFor(string id, Settings c)
        {
            switch (id)
            {
                case "temp": return c.EnableTemp && HighTemp.On ? CatColor.HighTemp : CatColor.Normal;
                case "lowbat": return c.EnableLowBat && LowBat.On ? CatColor.LowBattery : CatColor.Normal;
                case "cpu": return c.EnableCpu && HighCpu.On ? CatColor.HighCpu : CatColor.Normal;
                case "mem": return c.EnableMem && HighMem.On ? CatColor.HighMem : CatColor.Normal;
                case "charge": return c.EnableCharge && Charging.On ? CatColor.Charging : CatColor.Normal;
            }
            return CatColor.Normal;
        }

        /// <summary>현재 걸음걸이 구간 안에서의 속도 0..1 (CPU 평균에 비례).</summary>
        public double GaitSpeed(Settings c)
        {
            double cpu = double.IsNaN(CpuAvg) ? 0 : CpuAvg;
            double v;
            if (Motion == Motion.Walk)
                v = (cpu - c.WalkStart) / Math.Max(1.0, c.RunStart - c.WalkStart);
            else if (Motion == Motion.Run)
            {
                double top = Math.Max(c.CpuHigh, c.RunStart + 10);
                v = (cpu - c.RunStart) / (top - c.RunStart);
            }
            else return 0;
            return v < 0 ? 0 : (v > 1 ? 1 : v);
        }

        public string Describe()
        {
            string m;
            switch (Motion)
            {
                case Motion.Sleep: m = "자는 중"; break;
                case Motion.Walk: m = "걷는 중"; break;
                case Motion.Run: m = "뛰어다님"; break;
                case Motion.Flop: m = "지쳐서 늘어짐"; break;
                case Motion.Weak: m = "힘없이 웅크림"; break;
                default: m = "평상시"; break;
            }
            string col = null;
            switch (Color)
            {
                case CatColor.HighTemp: col = "고온 경고"; break;
                case CatColor.LowBattery: col = "배터리 부족"; break;
                case CatColor.HighCpu: col = "CPU 높음"; break;
                case CatColor.HighMem: col = "메모리 높음"; break;
                case CatColor.Charging: col = "충전 중"; break;
            }
            return col == null ? m : m + " · " + col;
        }
    }
}

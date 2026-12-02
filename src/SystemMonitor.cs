using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace SysCat
{
    internal struct Snapshot
    {
        public double Cpu;          // % (첫 샘플은 NaN)
        public double Mem;          // %
        public double MemUsedGB, MemTotalGB;
        public bool HasBattery;
        public int BatteryPct;      // 배터리가 없으면 -1
        public bool Charging;
        public bool AcOnline;
        public double IdleSec;      // 마지막 입력 이후 경과 시간
        public double TempC;        // 읽을 수 없으면 NaN
    }

    /// <summary>
    /// 시스템 정보 수집. 모두 가벼운 Win32 API 호출이며 파일 접근이나 WMI를 쓰지 않는다.
    ///  - CPU: GetSystemTimes 의 두 시점 차이
    ///  - 메모리: GlobalMemoryStatusEx
    ///  - 배터리/충전: GetSystemPowerStatus
    ///  - 입력 없는 시간: GetLastInputInfo
    ///  - 온도: TemperatureReader (별도 스레드풀 작업, 읽을 수 없으면 비활성)
    /// </summary>
    internal sealed class SystemMonitor
    {
        long li, lk, lu;
        bool primed;
        DateTime lastTempReq = DateTime.MinValue;
        public readonly TemperatureReader Temp = new TemperatureReader();

        public SystemMonitor()
        {
            long i, k, u;
            if (Native.GetSystemTimes(out i, out k, out u)) { li = i; lk = k; lu = u; primed = true; }
        }

        public Snapshot Sample(bool wantTemp, int tempIntervalSec)
        {
            Snapshot s = new Snapshot();
            s.Cpu = double.NaN;
            s.TempC = double.NaN;
            s.BatteryPct = -1;

            long i, k, u;
            if (Native.GetSystemTimes(out i, out k, out u))
            {
                if (primed)
                {
                    long total = (k - lk) + (u - lu); // kernel 시간에는 idle 시간이 포함됨
                    long idle = i - li;
                    if (total > 0)
                    {
                        double v = 100.0 * (total - idle) / total;
                        s.Cpu = v < 0 ? 0 : (v > 100 ? 100 : v);
                    }
                }
                li = i; lk = k; lu = u; primed = true;
            }

            Native.MEMORYSTATUSEX m = new Native.MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            if (Native.GlobalMemoryStatusEx(ref m) && m.ullTotalPhys > 0)
            {
                ulong used = m.ullTotalPhys - m.ullAvailPhys;
                s.MemTotalGB = m.ullTotalPhys / 1073741824.0;
                s.MemUsedGB = used / 1073741824.0;
                s.Mem = 100.0 * used / m.ullTotalPhys;
            }

            Native.SYSTEM_POWER_STATUS ps;
            if (Native.GetSystemPowerStatus(out ps))
            {
                s.AcOnline = ps.ACLineStatus == 1;
                bool noBattery = (ps.BatteryFlag & 128) != 0 || ps.BatteryLifePercent == 255;
                s.HasBattery = !noBattery;
                if (!noBattery)
                {
                    s.BatteryPct = ps.BatteryLifePercent;
                    s.Charging = (ps.BatteryFlag & 8) != 0;
                }
            }

            Native.LASTINPUTINFO lii = new Native.LASTINPUTINFO();
            lii.cbSize = (uint)Marshal.SizeOf(typeof(Native.LASTINPUTINFO));
            if (Native.GetLastInputInfo(ref lii))
                s.IdleSec = unchecked((uint)Environment.TickCount - lii.dwTime) / 1000.0;

            if (wantTemp)
            {
                DateTime now = DateTime.UtcNow;
                if ((now - lastTempReq).TotalSeconds >= tempIntervalSec)
                {
                    lastTempReq = now;
                    Temp.RequestUpdate();
                }
                s.TempC = Temp.GetValue(TimeSpan.FromSeconds(tempIntervalSec * 3 + 30));
            }
            return s;
        }
    }

    /// <summary>
    /// 온도 읽기. 관리자 권한 없이 읽을 수 있는 Windows 성능 카운터
    /// "Thermal Zone Information"(ACPI 열 영역)을 사용한다.
    /// 첫 시도에서 읽지 못하면 이번 실행 동안 기능을 비활성화하고 다시 시도하지 않는다.
    /// 값을 지어내지 않는다: 범위를 벗어난 값은 버린다.
    /// </summary>
    internal sealed class TemperatureReader
    {
        public const int Unknown = 0, Available = 1, Unavailable = 2;

        volatile int status = Unknown;
        int busy, failures;
        readonly object gate = new object();
        double valueC = double.NaN;
        long valueTicks;
        PerformanceCounter[] counters;
        bool highPrecision;

        public int Status { get { return status; } }

        public double GetValue(TimeSpan maxAge)
        {
            lock (gate)
            {
                if (double.IsNaN(valueC)) return double.NaN;
                if (DateTime.UtcNow.Ticks - valueTicks > maxAge.Ticks) return double.NaN;
                return valueC;
            }
        }

        public void RequestUpdate()
        {
            if (status == Unavailable) return;
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Work(); }
                catch (Exception ex) { Log.Error(ex); }
                finally { Interlocked.Exchange(ref busy, 0); }
            });
        }

        void Work()
        {
            double c = Query();
            if (!double.IsNaN(c))
            {
                lock (gate) { valueC = c; valueTicks = DateTime.UtcNow.Ticks; }
                failures = 0;
                status = Available;
            }
            else
            {
                failures++;
                if (status == Unknown || failures >= 3)
                {
                    status = Unavailable;
                    ReleaseCounters();
                    lock (gate) valueC = double.NaN;
                }
            }
        }

        double Query()
        {
            try
            {
                if (counters == null)
                {
                    const string cat = "Thermal Zone Information";
                    if (!PerformanceCounterCategory.Exists(cat)) return double.NaN;
                    PerformanceCounterCategory pc = new PerformanceCounterCategory(cat);
                    string[] names = pc.GetInstanceNames();
                    if (names.Length == 0) return double.NaN;
                    highPrecision = pc.CounterExists("High Precision Temperature");
                    string counter = highPrecision ? "High Precision Temperature" : "Temperature";
                    List<PerformanceCounter> list = new List<PerformanceCounter>();
                    foreach (string n in names) list.Add(new PerformanceCounter(cat, counter, n, true));
                    counters = list.ToArray();
                }
                double best = double.NaN;
                foreach (PerformanceCounter pcnt in counters)
                {
                    long raw;
                    try { raw = pcnt.RawValue; } catch (Exception) { continue; }
                    if (raw <= 0) continue;
                    double kelvin = highPrecision ? raw / 10.0 : raw;
                    double c = kelvin - 273.15;
                    if (c > 5 && c < 125 && (double.IsNaN(best) || c > best)) best = c;
                }
                return best;
            }
            catch (Exception)
            {
                return double.NaN; // 권한/미지원 등: 해당 기능만 비활성
            }
        }

        void ReleaseCounters()
        {
            if (counters == null) return;
            foreach (PerformanceCounter p in counters) { try { p.Dispose(); } catch (Exception) { } }
            counters = null;
        }
    }
}

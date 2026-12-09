using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SysCat
{
    /// <summary>오류만 기록한다(최대 256KB). 정상 동작 중에는 파일에 접근하지 않는다.</summary>
    internal static class Log
    {
        public static void Error(Exception ex)
        {
            if (ex == null) return;
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                string path = Path.Combine(Settings.Dir, "error.log");
                FileInfo fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 256 * 1024) fi.Delete();
                File.AppendAllText(path, DateTime.Now.ToString("s") + " [" + Edition.Title + "] " + ex + Environment.NewLine);
            }
            catch (Exception) { }
        }
    }

    /// <summary>HKCU\...\Run 에 등록(관리자 권한 불필요). 항목 이름은 판마다 다르다(SysCat / SysCat.pixel).</summary>
    internal static class Autostart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = Edition.AutostartValue;

        static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key, false))
                    return k != null && k.GetValue(ValueName) != null;
            }
            catch (Exception) { return false; }
        }

        public static void Set(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (on) k.SetValue(ValueName, Command);
                else if (k.GetValue(ValueName) != null) k.DeleteValue(ValueName, false);
            }
        }

        /// <summary>
        /// 등록된 항목이 이 exe가 아닌 낡은 경로를 가리키면 지금 exe로 고친다. 시작할 때 한 번 부른다.
        /// Smooth는 v1(SysCat.exe)과 항목 이름이 같아서, v1에서 올라온 사용자는 부팅 때 옛 v1이 뜨고
        /// 설정 창 체크박스는 이름만 보므로 켜진 것처럼 보였다.
        /// 고치는 경우: 가리키는 파일이 없거나(폴더를 옮김), 같은 폴더의 다른 파일(옛 이름)일 때.
        /// 다른 폴더에 있는 다른 사본이 실행되었을 때는 사용자의 등록을 건드리지 않는다.
        /// 자동 실행이 꺼져 있으면(항목 없음) 아무것도 하지 않는다.
        /// </summary>
        public static void Repair()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key, true))
                {
                    if (k == null) return;
                    string v = k.GetValue(ValueName) as string;
                    if (v == null) return;
                    string target = TargetOf(v), self = Application.ExecutablePath;
                    if (target.Length > 0 && string.Equals(Full(target), Full(self), StringComparison.OrdinalIgnoreCase)) return;
                    bool missing = target.Length == 0 || !File.Exists(target);
                    bool sameDir = !missing && string.Equals(Full(Path.GetDirectoryName(target)),
                        Full(Path.GetDirectoryName(self)), StringComparison.OrdinalIgnoreCase);
                    if (missing || sameDir) k.SetValue(ValueName, Command);
                }
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        /// <summary>Run 값에서 실행 파일 경로만 꺼낸다 ("경로" 인수 / 경로).</summary>
        internal static string TargetOf(string v)
        {
            v = v.Trim();
            if (v.StartsWith("\""))
            {
                int end = v.IndexOf('"', 1);
                return end > 1 ? v.Substring(1, end - 1) : "";
            }
            int sp = v.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            return sp > 0 ? v.Substring(0, sp + 4) : v;
        }

        static string Full(string p)
        {
            try { return Path.GetFullPath(p).TrimEnd('\\'); } catch (Exception) { return p; }
        }
    }

    /// <summary>
    /// 고양이가 있는 모니터에서 전체 화면 프로그램이 실행 중인지 판단.
    /// (전경 창이 모니터 전체를 덮고 최대화 창이 아님) 또는 D3D 전체화면/프레젠테이션 모드.
    /// </summary>
    internal static class FullscreenDetector
    {
        public static bool IsActive(IntPtr self, Point catCenter)
        {
            int state;
            if (Native.SHQueryUserNotificationState(out state) == 0 && (state == 3 || state == 4))
                return true; // QUNS_RUNNING_D3D_FULL_SCREEN, QUNS_PRESENTATION_MODE

            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == self) return false;

            StringBuilder sb = new StringBuilder(64);
            Native.GetClassName(fg, sb, sb.Capacity);
            string cls = sb.ToString();
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd")
                return false;
            if (Native.IsZoomed(fg)) return false;

            Native.RECT r;
            if (!Native.GetWindowRect(fg, out r)) return false;
            IntPtr mon = Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST);
            Native.MONITORINFO mi = new Native.MONITORINFO();
            mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MONITORINFO));
            if (!Native.GetMonitorInfo(mon, ref mi)) return false;

            bool covers = r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
                          r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
            if (!covers) return false;

            IntPtr catMon = Native.MonitorFromPoint(new Native.POINT(catCenter.X, catCenter.Y), Native.MONITOR_DEFAULTTONEAREST);
            return catMon == mon;
        }
    }
}

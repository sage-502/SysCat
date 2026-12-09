using System;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle(SysCat.Edition.Title)]
[assembly: AssemblyProduct("SysCat")]
[assembly: AssemblyDescription("시스템 상태를 보여주는 데스크톱 고양이")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace SysCat
{
    internal static class Program
    {
        // 판마다 다른 이름 (Smooth는 기존 SysCat과 같은 이름 → 같은 설정 파일을 쓰는 기존 SysCat.exe와 동시에 실행되지 않음)
        const string MutexName = @"Local\SysCat" + Edition.InstanceTag + ".SingleInstance.6A1E2C57";
        const string ShowEventName = @"Local\SysCat" + Edition.InstanceTag + ".Show.6A1E2C57";

        [STAThread]
        static int Main()
        {
            bool created;
            using (Mutex mutex = new Mutex(true, MutexName, out created))
            {
                if (!created)
                {
                    // 이미 실행 중이면 숨겨진 고양이를 다시 보이게 하고 종료
                    try { using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName)) ev.Set(); }
                    catch (Exception) { }
                    return 0;
                }

                Autostart.Repair();

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log.Error(e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    Log.Error(e.ExceptionObject as Exception);
                };

                using (EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                using (CatWindow win = new CatWindow(Settings.Load()))
                {
                    RegisteredWaitHandle reg = ThreadPool.RegisterWaitForSingleObject(showEvent,
                        delegate { win.RequestShowFromOutside(); }, null, -1, false);
                    Application.Run(win);
                    reg.Unregister(null);
                }
                GC.KeepAlive(mutex);
            }
            return 0;
        }
    }
}

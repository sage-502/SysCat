namespace SysCat
{
    /// <summary>
    /// 이 실행 파일(SysCat.smooth.exe)의 이름표. 렌더러 폴더마다 하나씩 있고, 코어는 이 값으로
    /// 설정 파일, 중복 실행 방지, 자동 실행 항목을 판마다 구분한다.
    /// Smooth는 기존 SysCat(v1.0.0)을 그대로 잇는 판이므로 기존 이름을 그대로 쓴다:
    /// 기존 사용자의 설정과 자동 실행 등록이 그대로 이어지고, 같은 설정 파일을 쓰는
    /// 기존 SysCat.exe와는 동시에 실행되지 않는다.
    /// </summary>
    internal static class Edition
    {
        public const string Title = "SysCat Smooth";
        public const string SettingsFile = "settings.ini";
        public static readonly string SeedFrom = null;             // 처음 실행할 때 복사해 올 설정 파일 (없음)
        public const string AutostartValue = "SysCat";
        public const string InstanceTag = "";            // 중복 실행 방지 이름에 붙는 꼬리표
        public const int FirstRunShiftX = 0;             // 처음 위치를 오른쪽 구석에서 왼쪽으로 옮길 거리(DIP)
    }
}

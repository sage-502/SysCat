namespace SysCat
{
    /// <summary>
    /// 이 실행 파일(SysCat.pixel.exe)의 이름표. 렌더러 폴더마다 하나씩 있고, 코어는 이 값으로
    /// 설정 파일, 중복 실행 방지, 자동 실행 항목을 판마다 구분한다.
    /// Pixel은 자기 설정 파일을 따로 쓰고, 처음 실행할 때 Smooth 설정을 한 번 복사해 온다
    /// (창 크기가 달라 위치만은 가져오지 않는다). 두 판을 동시에 실행해도 서로 덮어쓰지 않는다.
    /// </summary>
    internal static class Edition
    {
        public const string Title = "SysCat Pixel";
        public const string SettingsFile = "settings.pixel.ini";
        public static readonly string SeedFrom = "settings.ini";   // 처음 실행할 때 복사해 올 설정 파일
        public const string AutostartValue = "SysCat.pixel";
        public const string InstanceTag = ".Pixel";      // 중복 실행 방지 이름에 붙는 꼬리표
        public const int FirstRunShiftX = 110;           // Smooth와 겹치지 않게 처음 위치를 왼쪽으로(DIP)
    }
}

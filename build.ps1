# SysCat 빌드 스크립트
# 사용법:  powershell -ExecutionPolicy Bypass -File build.ps1 [-Target smooth|pixel|all] [-Legacy]
#   -Target : 만들 실행 파일 (기본 all). smooth → dist\SysCat.smooth.exe, pixel → dist\SysCat.pixel.exe
#   -Legacy : .NET SDK가 있어도 Windows 기본 C# 컴파일러(csc.exe)로 빌드
# 각 실행 파일은 공통 코어(src\core) + 자기 렌더러 폴더(src\<target>)만 컴파일한다. 공용 DLL은 없다.
# 인터넷 연결이나 NuGet 패키지가 필요 없다. Windows에 기본 포함된 .NET Framework 4.x 어셈블리를 참조한다.
param([ValidateSet('smooth', 'pixel', 'all')][string]$Target = 'all', [switch]$Legacy)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'src'
$out  = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $out | Out-Null

$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
$refs = 'mscorlib.dll', 'System.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll' |
    ForEach-Object { '/reference:' + (Join-Path $fw $_) }

$roslyn = $null
if (-not $Legacy) {
    $roslyn = Get-ChildItem (Join-Path $env:ProgramFiles 'dotnet\sdk\*\Roslyn\bincore\csc.dll') -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1
}
if ($roslyn) { Write-Host "Roslyn: $($roslyn.FullName)" } else { Write-Host "csc: $(Join-Path $fw 'csc.exe')" }

function Build-Target([string]$name) {
    $files = @(Get-ChildItem (Join-Path $src 'core'), (Join-Path $src $name) -Filter *.cs | ForEach-Object { $_.FullName })
    $exe = Join-Path $out "SysCat.$name.exe"
    # 실행 중인 exe는 덮어쓸 수 없다. Roslyn은 이때 기존 파일을 숨김 파일로 이름을 바꿔 치우므로, 미리 멈춘다.
    if (Test-Path $exe) {
        try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Close() }
        catch { throw "SysCat.$name.exe가 실행 중이라 빌드할 수 없습니다. 고양이를 종료(우클릭 → 종료)한 뒤 다시 빌드하세요." }
    }
    $cscArgs = @(
        '/nologo', '/noconfig', '/nostdlib+', '/target:winexe', '/platform:anycpu32bitpreferred',
        '/optimize+', '/unsafe', '/debug-', '/warn:4',
        ('/out:' + $exe),
        ('/win32manifest:' + (Join-Path $src 'core\app.manifest'))
    ) + $refs + $files
    if ($roslyn) { & dotnet $roslyn.FullName @cscArgs } else { & (Join-Path $fw 'csc.exe') @cscArgs }
    if ($LASTEXITCODE -ne 0) { throw "빌드 실패: $name (exit $LASTEXITCODE)" }
    Write-Host "완료: $exe"
}

$targets = if ($Target -eq 'all') { @('smooth', 'pixel') } else { @($Target) }
foreach ($t in $targets) { Build-Target $t }

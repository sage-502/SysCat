# SysCat 빌드 스크립트
# 사용법:  powershell -ExecutionPolicy Bypass -File build.ps1
#   -Legacy : .NET SDK가 있어도 Windows 기본 C# 컴파일러(csc.exe)로 빌드
# 인터넷 연결이나 NuGet 패키지가 필요 없다. Windows에 기본 포함된 .NET Framework 4.x 어셈블리를 참조한다.
param([switch]$Legacy)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'src'
$out  = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $out | Out-Null

$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
$refs = 'mscorlib.dll', 'System.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll' |
    ForEach-Object { '/reference:' + (Join-Path $fw $_) }
$files = Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName }

$cscArgs = @(
    '/nologo', '/noconfig', '/nostdlib+', '/target:winexe', '/platform:anycpu32bitpreferred',
    '/optimize+', '/unsafe', '/debug-', '/warn:4',
    ('/out:' + (Join-Path $out 'SysCat.exe')),
    ('/win32manifest:' + (Join-Path $src 'app.manifest'))
) + $refs + $files

$roslyn = $null
if (-not $Legacy) {
    $roslyn = Get-ChildItem (Join-Path $env:ProgramFiles 'dotnet\sdk\*\Roslyn\bincore\csc.dll') -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1
}

if ($roslyn) {
    Write-Host "Roslyn: $($roslyn.FullName)"
    & dotnet $roslyn.FullName @cscArgs
} else {
    $csc = Join-Path $fw 'csc.exe'
    Write-Host "csc: $csc"
    & $csc @cscArgs
}
if ($LASTEXITCODE -ne 0) { throw "빌드 실패 (exit $LASTEXITCODE)" }
Write-Host "완료: $(Join-Path $out 'SysCat.exe')"

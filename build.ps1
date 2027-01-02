param(
    [switch]$UpdateData
)

$ErrorActionPreference = 'Stop'
$rootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $rootDir

if ($UpdateData -or -not (Test-Path (Join-Path $rootDir 'data\game_db.json'))) {
    Write-Host '=== Step 1: Export Unity Schema ===' -ForegroundColor Cyan
    powershell -ExecutionPolicy Bypass -File (Join-Path $rootDir 'tools\dump_schema.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'dump_schema.ps1 failed!' }

    Write-Host '=== Step 2: Extract Game Database ===' -ForegroundColor Cyan
    python (Join-Path $rootDir 'tools\extract_game_data.py')
    if ($LASTEXITCODE -ne 0) { throw 'extract_game_data.py failed!' }
}

Write-Host '=== Step 2.5: Stop existing helper/daemon before compiling ===' -ForegroundColor Cyan
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
cmd.exe /c 'schtasks.exe /End /TN "AgainstTheStormHelperDaemon" >nul 2>nul'
$ErrorActionPreference = $prevEap
Get-Process -Name '风暴之城决策助手' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

Write-Host '=== Step 3: Compile WPF Native Executable ===' -ForegroundColor Cyan
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$winmd = 'C:\Windows\System32\WinMetadata'
$csc = Join-Path $fw 'csc.exe'
$outExe = Join-Path $rootDir '风暴之城决策助手.exe'
$srcFiles = Get-ChildItem -Path (Join-Path $rootDir 'src') -Filter '*.cs' | ForEach-Object { $_.FullName }

$icoFile = Join-Path $rootDir 'assets\app.ico'
$argsList = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/platform:anycpu',
    '/codepage:65001',
    ("/out:" + $outExe)
)
if (Test-Path $icoFile) {
    $argsList += ("/win32icon:" + $icoFile)
}
$argsList += @(
    ("/r:" + (Join-Path $fw 'WPF\PresentationFramework.dll')),
    ("/r:" + (Join-Path $fw 'WPF\PresentationCore.dll')),
    ("/r:" + (Join-Path $fw 'WPF\WindowsBase.dll')),
    ("/r:" + (Join-Path $fw 'System.Xaml.dll')),
    ("/r:" + (Join-Path $fw 'System.Web.Extensions.dll')),
    ("/r:" + (Join-Path $fw 'System.Management.dll')),
    ("/r:" + (Join-Path $fw 'System.Drawing.dll')),
    ("/r:" + (Join-Path $fw 'System.Runtime.WindowsRuntime.dll')),
    ("/r:" + (Join-Path $fw 'System.Runtime.dll')),
    ("/r:" + (Join-Path $fw 'System.Runtime.InteropServices.WindowsRuntime.dll')),
    ("/r:" + (Join-Path $fw 'System.Threading.Tasks.dll')),
    ("/r:" + (Join-Path $fw 'System.IO.dll')),
    ("/r:" + (Join-Path $winmd 'Windows.Foundation.winmd')),
    ("/r:" + (Join-Path $winmd 'Windows.Globalization.winmd')),
    ("/r:" + (Join-Path $winmd 'Windows.Graphics.winmd')),
    ("/r:" + (Join-Path $winmd 'Windows.Media.winmd')),
    ("/r:" + (Join-Path $winmd 'Windows.Storage.winmd')),
    ("/r:" + (Join-Path $fw 'System.Core.dll')),
    ("/r:" + (Join-Path $fw 'System.dll'))
) + $srcFiles

& $csc @argsList
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed!' }
Write-Host ("Built successfully: " + $outExe) -ForegroundColor Green

# Notify Windows Explorer to refresh the executable icon cache immediately
try {
    Start-Process -FilePath 'ie4uinit.exe' -ArgumentList '-show' -WindowStyle Hidden -ErrorAction SilentlyContinue | Out-Null
    Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class ShellNotify { [DllImport("shell32.dll")] public static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2); }' -ErrorAction SilentlyContinue
    [ShellNotify]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
} catch { }

Write-Host '=== Step 4: Run Automated Self-Test (19 Groups, registers WMI daemon auto-start) ===' -ForegroundColor Cyan
$proc = Start-Process -FilePath $outExe -ArgumentList '--self-test' -Wait -PassThru
$reportPath = Join-Path $rootDir 'self_test_report.txt'
if (Test-Path $reportPath) {
    Get-Content $reportPath -Encoding UTF8
}
if ($proc.ExitCode -ne 0) {
    throw ("Self-test failed with exit code " + $proc.ExitCode)
}
Write-Host 'ALL DONE!' -ForegroundColor Green

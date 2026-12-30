param(
    [string]$Version = '1.0.0'
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Split-Path -Parent $scriptDir
Set-Location $rootDir

$exePath = Join-Path $rootDir '风暴之城决策助手.exe'
$icoPath = Join-Path $rootDir 'assets\app.ico'
$dbPath = Join-Path $rootDir 'data\game_db.json'
if (-not (Test-Path $exePath)) {
    powershell -ExecutionPolicy Bypass -File (Join-Path $rootDir 'build.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'build.ps1 failed!' }
}
if (-not (Test-Path $icoPath)) { throw ("Missing icon: " + $icoPath) }
if (-not (Test-Path $dbPath)) { throw ("Missing game_db.json: " + $dbPath) }

$distDir = Join-Path $rootDir 'dist'
$stageRoot = Join-Path $distDir '_stage'
$stageApp = Join-Path $stageRoot '风暴之城决策助手'
if (Test-Path $distDir) { Remove-Item -Recurse -Force $distDir }
New-Item -ItemType Directory -Path (Join-Path $stageApp 'assets') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $stageApp 'data') -Force | Out-Null

Write-Host '=== Step 1: Stage clean release files ===' -ForegroundColor Cyan
Copy-Item $exePath -Destination (Join-Path $stageApp '风暴之城决策助手.exe')
Copy-Item $icoPath -Destination (Join-Path $stageApp 'assets\app.ico')
Copy-Item $dbPath -Destination (Join-Path $stageApp 'data\game_db.json')
foreach ($f in @('启动助手.bat', '开启随游戏自动启停.bat', '关闭随游戏自动启停.bat', 'README.md', 'LICENSE')) {
    $fp = Join-Path $rootDir $f
    if (Test-Path $fp) { Copy-Item $fp -Destination (Join-Path $stageApp $f) }
}

Write-Host '=== Step 2: Create Portable ZIP ===' -ForegroundColor Cyan
$zipName = "风暴之城决策助手-v" + $Version + "-绿色免安装版.zip"
$zipPath = Join-Path $distDir $zipName
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageRoot, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Write-Host ("Created Portable ZIP: " + $zipPath + " (" + (Get-Item $zipPath).Length + " bytes)") -ForegroundColor Green

Write-Host '=== Step 3: Compile Single-File WPF Installer ===' -ForegroundColor Cyan
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$setupName = "风暴之城决策助手-v" + $Version + "-一键安装包.exe"
$setupPath = Join-Path $distDir $setupName
$installerCs = Join-Path $scriptDir 'InstallerProgram.cs'

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/platform:anycpu',
    '/codepage:65001',
    ("/out:" + $setupPath),
    ("/win32icon:" + $icoPath),
    ("/resource:" + $zipPath + ",AtsHelperPayload.zip"),
    ("/r:" + (Join-Path $fw 'WPF\PresentationFramework.dll')),
    ("/r:" + (Join-Path $fw 'WPF\PresentationCore.dll')),
    ("/r:" + (Join-Path $fw 'WPF\WindowsBase.dll')),
    ("/r:" + (Join-Path $fw 'System.Xaml.dll')),
    ("/r:" + (Join-Path $fw 'System.IO.Compression.dll')),
    ("/r:" + (Join-Path $fw 'System.IO.Compression.FileSystem.dll')),
    ("/r:" + (Join-Path $fw 'System.Windows.Forms.dll')),
    ("/r:" + (Join-Path $fw 'System.Drawing.dll')),
    ("/r:" + (Join-Path $fw 'System.Core.dll')),
    ("/r:" + (Join-Path $fw 'System.dll')),
    $installerCs
)
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed!' }
Write-Host ("Created Single-File Installer: " + $setupPath + " (" + (Get-Item $setupPath).Length + " bytes)") -ForegroundColor Green

Write-Host '=== Step 4: Verify Installer Payload Extraction ===' -ForegroundColor Cyan
$verifyDir = Join-Path $distDir '_verify'
$vp = Start-Process -FilePath $setupPath -ArgumentList @('--verify-payload', ('"' + $verifyDir + '"')) -Wait -PassThru
if ($vp.ExitCode -ne 0) { throw ("Installer payload verification failed with exit code " + $vp.ExitCode) }
if (-not (Test-Path (Join-Path $verifyDir '风暴之城决策助手.exe'))) { throw 'Verified exe missing!' }
if (-not (Test-Path (Join-Path $verifyDir 'data\game_db.json'))) { throw 'Verified game_db.json missing!' }
if (-not (Test-Path (Join-Path $verifyDir 'assets\app.ico'))) { throw 'Verified app.ico missing!' }
Write-Host 'Installer payload verified OK!' -ForegroundColor Green

Remove-Item -Recurse -Force $stageRoot
Remove-Item -Recurse -Force $verifyDir

$ghSetupName = "AgainstTheStorm-Helper-v" + $Version + "-Setup.exe"
$ghZipName = "AgainstTheStorm-Helper-v" + $Version + "-Portable.zip"
Copy-Item $setupPath -Destination (Join-Path $distDir $ghSetupName) -Force
Copy-Item $zipPath -Destination (Join-Path $distDir $ghZipName) -Force

$shaSetup = (Get-FileHash -Path $setupPath -Algorithm SHA256).Hash
$shaZip = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash
$szSetupMB = [math]::Round((Get-Item $setupPath).Length / 1MB, 2)
$szZipMB = [math]::Round((Get-Item $zipPath).Length / 1MB, 2)

$notes = @"
## 《风暴之城》独立桌面决策助手 v$Version

原生 Windows 桌面游戏伴侣，**免 Steam Mod、不注入游戏进程、不修改游戏文件、不影响成就**。内置完整 **v1.11.5R（含全部 DLC）** 游戏数据库。

### 下载说明（二选一）
- **推荐：``$ghSetupName``**（风暴之城决策助手 v$Version 一键安装包，$szSetupMB MB）
  - 单文件图形安装向导，无需管理员权限，自动创建桌面/开始菜单快捷方式、可选开启「随 Steam 游戏自动启停」，并在 Windows「已安装的应用」中注册一键卸载。
- **便携：``$ghZipName``**（风暴之城决策助手 v$Version 绿色免安装版，$szZipMB MB）
  - 解压到任意目录，双击 ``风暴之城决策助手.exe`` 或 ``启动助手.bat`` 即可运行。

### 主要特性
- **弹幕式背景透明极简 HUD**：类似直播姬弹幕窗，背景透明度 ``8%~100%`` 可调，文字始终高清不透明 + 描边阴影，支持悬停高清与 ``Alt+Q`` 全局呼出/隐藏。
- **防断链五维评分引擎**：覆盖全部 **11 个生态群落专属特性**、**30+ 世界地图修正词条**、森林谜团、空地事件/废墟防重选、种族士气与阈值、库存加成爆发、燃料/口粮危机。
- **Windows 原生 OCR 实时同步 & 自动记入已选项**：无需等游戏落盘，连续选蓝图/基石/女王指令实时刷新，精准识别点击「选择」并自动记入本局（拦截「拒绝/重选/关闭」），支持 15 秒内一键撤销。
- **交互式产业链思维导图**：五栏横向贝塞尔 S 曲线流程图，支持点击节点钻取、缩放拖拽与断链红虚线标记。
- **随 Steam 游戏自动启停**：极低开销三级轻量探测（``FindWindow`` + ``SYNCHRONIZE`` PID 检测），不抢 Unity 焦点、不拖慢游戏启动。

### 运行环境要求
- Windows 10 / 11（64 位），免装额外运行库（使用系统自带 .NET Framework 4.8 与 Windows OCR）
- 游戏语言设为 **简体中文**，显示模式推荐 **无边框窗口 / 窗口模式**

### SHA256 校验值
- ``$ghSetupName`` / ``$setupName``: ``$shaSetup``
- ``$ghZipName`` / ``$zipName``: ``$shaZip``
"@

Set-Content -Path (Join-Path $distDir 'RELEASE_NOTES.md') -Value $notes -Encoding UTF8
Write-Host '=== PACKAGING COMPLETE ===' -ForegroundColor Green

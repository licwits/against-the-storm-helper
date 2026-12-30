@echo off
chcp 65001 >nul
cd /d "%~dp0"
"风暴之城决策助手.exe" --uninstall-autostart
echo.
echo [完成] 已关闭「随《风暴之城》自动启停」并停止后台守护进程。
echo.
pause

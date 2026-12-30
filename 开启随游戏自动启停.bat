@echo off
chcp 65001 >nul
cd /d "%~dp0"
"风暴之城决策助手.exe" --install-autostart
echo.
echo [完成] 已开启「随《风暴之城》自动启停」并启动后台静默守护进程！
echo 之后只需正常从 Steam 启动游戏，本工具会自动弹出，退出游戏后自动关闭。
echo.
pause

<p align="center">
  <img src="assets/app_256.png" width="96" height="96" alt="风暴之城决策助手图标" />
</p>

<h1 align="center">《风暴之城》独立桌面决策助手</h1>

<p align="center">
  原生 Windows 桌面游戏伴侣 · 免 Steam Mod · 不注入内存 · 不修改游戏文件 · 不影响成就 · <strong>中 / EN 双语</strong>
</p>

> **English Quick Start**: Native Windows 10/11 decision companion for *Against the Storm* (`v1.11.5R`, all DLCs). No mods, no memory injection, achievement-safe. Supports **full English & Simplified Chinese UI, database, flowchart, installer, and live OCR** — click **`EN / 中`** on the title bar to switch anytime. Download the latest installer or portable ZIP from [**Releases**](https://github.com/licwits/against-the-storm-helper/releases/latest).

<p align="center">
  <a href="https://github.com/licwits/against-the-storm-helper/releases/latest"><strong>⬇️ 下载最新版（一键安装包 / 绿色免安装版）</strong></a>
  ·
  <a href="#核心功能">核心功能</a>
  ·
  <a href="#运行环境要求">运行环境</a>
  ·
  <a href="#从源码构建">从源码构建</a>
</p>

---

## 下载与安装

前往 [**Releases 页面**](https://github.com/licwits/against-the-storm-helper/releases/latest) 下载（二选一）：

| 版本 | 文件 | 说明 |
| :--- | :--- | :--- |
| **一键安装包（推荐）** | `AgainstTheStorm-Helper-v1.1.0-Setup.exe` | 图形安装向导（中/EN 双语），免管理员权限；可自定义目录、创建桌面/开始菜单快捷方式、开启「随游戏自动启停」，并支持系统「已安装的应用」一键卸载 |
| **绿色免安装版** | `AgainstTheStorm-Helper-v1.1.0-Portable.zip` | 解压到任意文件夹，双击 `风暴之城决策助手.exe` 或 `启动助手.bat` 即可直接运行 |

> 首次运行 Windows SmartScreen 可能会提示“未知发布者”（个人开源软件无付费代码签名），点击「更多信息 → 仍要运行」即可。

---

## 运行环境要求

- **操作系统**：Windows 10 / Windows 11（64 位）
- **运行库**：无需额外安装（使用 Windows 自带 .NET Framework 4.8 与系统原生中/英文 OCR 引擎）
- **游戏设置建议**：
  - 游戏语言：**简体中文 / English 双语支持**（标题栏 `中 / EN` 一键切换，数据库与 OCR 均同时支持中英文识别；若在中文系统上游玩英文版游戏，建议在 Windows「时间和语言 → 语言和区域」中添加 `English (United States)` OCR 组件以获得最佳英文画面识别率）
  - 显示模式：**无边框窗口 / 窗口模式**（便于悬浮窗置顶显示）
- **适配游戏版本**：内置 `v1.11.5R`（含全部 DLC）完整数据，后续游戏更新可通过 `更新游戏数据.bat` 自动从本机 Steam 客户端重新提取。

---

## 核心功能

### 1. 弹幕式背景透明极简 HUD
- 类似「哔哩哔哩直播姬」弹幕窗设计：支持 **`中 / EN` 一键双语切换**（默认跟随系统语言），背景透明度 `8% ~ 100%` 自由调节，文字始终 100% 不透明并带黑色描边阴影；
- 支持 **悬停高清（👁）**、**窗口置顶（📌）**、**收起迷你胶囊（➖）** 与 **`Alt+Q` 全局呼出/隐藏**；
- 三种模式一键切换：**极简悬浮 HUD** ↔ **顶部迷你胶囊** ↔ **完整五合一工作台**。

### 2. 防断链五维综合评分引擎（S / A / B / C / D）
- **实时监听 `Save.save`（严格保护战争迷雾）**：自动过滤未发现空地（`wasDiscovered == false`），绝不剧透隐藏资源；
- **上游原料 & 地形硬约束（30 分）**：自动识别无面粉/黏土的面包店、无肥土/无间歇泉陷阱；第 1～2 年结合生态概率提示「开荒潜力」，避免误判开局农场；
- **下游价值 & 逆向救活（28 分）**：先选了断链工坊后，刷出补缺上游建筑时自动高亮 **🔥 逆向救活加分**，同时结合种族当前士气、声望冲刺窗口、进行中女王指令；
- **天气谜团 / 事件危机 / 地图特性（18 分）**：
  - 完整覆盖 **11 个生态群落专属特性**（乱石峡谷黑市/贸易、灰色矮树丛雷疫碎片/搬运车、沿海林地水藻降敌意/水黾港、竹林平原羽喙兽产肥、被封印的森林砍树+敌意等）；
  - 识别 **30+ 世界地图修正词条**（旱地无间歇泉、指令禁用、贫瘠无肥土、瞭望塔开图 0 敌意、禁止暂停、高危/双威胁空地等）；
  - 自动预警空地废墟防重选、未解空地事件缺料、燃料与口粮续航危机；
- **加成爆发 / 专精联动（14 分）** & **稀缺度 / 星级提升（10 分）**。

### 3. Windows 原生 OCR 实时同步 + 自动记入已选项
- 解决游戏连续选择蓝图/基石/女王指令时不立刻落盘 `Save.save` 的痛点：纯内存调用系统原生中/英文 OCR（1:1 裁剪中央弹窗区，单次约 `60 ms`），**不读内存、不改游戏文件**；
- 自动过滤游戏边缘常驻 HUD（顶部资源栏、右上角指令追踪栏、左上角头像），精准区分「声望奖励 / 选择一块基石 / 选择一个指令」；
- **无需再手动点「选」**：鼠标点击卡片「选择」按钮（严格排除「拒绝 / 重选 / 关闭」）并确认弹窗切换/关闭后自动记入本局，顶部提供 15 秒绿色提示条与一键 **「撤销」**；
- 游戏随后写入 `Save.save` 时自动对账校准。

### 4. 五栏交互式产业链思维导图
- 使用 WPF 矢量画布绘制横向五栏流程图（上游采集/资源 → 上游加工 → 当前核心 → 下游消耗 → 终端需求），带平滑贝塞尔 S 曲线、箭头与断链红虚线标记；
- 支持 **点击任意节点钻取聚焦**、**面包屑导航**、**拖拽平移**、**`Ctrl + 滚轮` 缩放** 与 **紧凑折叠分支**。

### 5. 低开销随 Steam 游戏自动启停
- 后台守护进程采用 Win32 `FindWindow` + `SYNCHRONIZE` PID 检测三级轻量探测（100 次检测仅 `1 ms`），不抢占 Unity 前台焦点、不拖慢 Steam 启动速度；
- 游戏启动后自动弹出极简 HUD，退出游戏后自动关闭；双击 `开启随游戏自动启停.bat` / `关闭随游戏自动启停.bat` 可随时开关。

---

## 快捷键与常用操作

| 操作 | 作用 |
| :--- | :--- |
| `Alt + Q` | 全局呼出 / 隐藏助手窗口 |
| 双击标题栏 | 在「极简悬浮 HUD」与「完整工作台」之间快速切换 |
| 拖动顶部「背景」拉杆 | 实时调整背景不透明度（文字始终保持清晰） |
| `🔄` 刷新按钮 | 立即刷新存档并强制重新识别当前画面 |

---

## 从源码构建

环境要求：Windows 10/11（自带 `csc.exe` 与 .NET Framework 4.8）。如需更新游戏数据需安装 Python 3。

```powershell
# 1. 编译主程序并运行 19 组自动化自检（含中英双语一致性和双语 OCR 验证，不修改游戏文件）
powershell -ExecutionPolicy Bypass -File .\build.ps1

# 2. 游戏大版本更新后，自动定位 Steam 游戏目录重新提取数据并重编译
powershell -ExecutionPolicy Bypass -File .\build.ps1 -UpdateData

# 3. 打包单文件一键安装包(.exe)与绿色免安装版(.zip)到 dist\
powershell -ExecutionPolicy Bypass -File .\tools\package_release.ps1 -Version "1.1.0"
```

---

## 开源许可与免责声明

本项目采用 [MIT License](LICENSE) 开源。
本工具为粉丝制作的非官方辅助软件，与《风暴之城》开发商 Eremite Games 或发行商 Hooded Horse 无任何隶属或合作关系。

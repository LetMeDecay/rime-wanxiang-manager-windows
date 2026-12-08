# Rime 万象拼音助手 (Windows 专用)

[![Platform: Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6?logo=windows)](https://github.com/LetMeDecay/rime-wanxiang-manager-windows)
[![Framework: .NET 8](https://img.shields.io/badge/.NET-8.0%20WPF-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](./LICENSE)

> **Windows 专用**：面向 Windows 平台 **Rime 小狼毫（Weasel）+ 万象拼音（rime-wanxiang）** 的原生轻量级桌面管理器与定时自动更新助手。

无需繁琐命令行脚本，开箱即用，支持系统托盘常驻、多模块自动更新、系统空闲无感切换、常用配置可视化管理、快照备份回滚与配置环境诊断。

---

## 核心功能

### 1. 状态看板与小狼毫控制
- **自动环境探测**：自动读取注册表 `HKCU\Software\Rime\Weasel\RimeUserDir` 与小狼毫安装目录，识别小狼毫版本、`librime` 引擎版本、算法服务运行状态、万象方案版本、当前双拼/全拼模式与本地 `.gram` 语法大模型信息。
- **快捷控制**：一键重新部署（`WeaselDeployer.exe /deploy`）、优雅停止/启动/重启算法服务（优先 `WeaselServer.exe /q` 安全释放文件锁）、快速打开用户配置目录与程序目录。
- **首页一站式对比**：在首页点击「立即检查更新」即可直接呈现 Rime 小狼毫引擎及万象各模块的本地与远端最新版本差异，并支持单行一键更新。

### 2. 四模块自动更新与定时任务
- **四大独立模块**：
  - **语法大模型 (`.gram`)**：支持简体 `wanxiang-lts-zh-hans.gram` 与繁体 `wanxiang-lts-zh-hant.gram`
  - **万象词库 (`dicts/`)**：支持标准版、Lite、Pure 与各辅码 Pro 版本词库
  - **万象完整方案 (`Schema & Lua`)**：解压升级时**严格保护用户私有文件**（不覆盖 `*.custom.yaml`、`custom_phrase.txt`、`*.userdb`、`user.yaml`、`installation.yaml`、`sync/`、`build/`、`*.gram`）
  - **Rime 小狼毫引擎 (`Weasel`)**：对接官方 `rime/weasel` Releases，支持 **正式版 (`Stable`)** / **测试版 (`Nightly`)** 通道，支持图形向导安装或 `/s` 静默安装
- **双源高速下载与容错**：默认优先 **CNB 国内镜像源**，查询或下载失败（如 404/超时）时**自动无缝回退至 GitHub Releases**；支持自定义 HTTP 代理与 GitHub 加速镜像前缀。
- **安全替换链路**：支持断点续传、SHA256 与文件大小严格校验、更新前自动备份快照、原子替换文件。
- **空闲无感切换与定时调度**：支持按天 / 每 3 天 / 每周自动检查，可开启 **Win32 系统空闲检测**（待键鼠空闲达到阈值后再停服替换部署，不打断正常打字），支持当前用户级开机静默自启（写入 `HKCU\...\Run`，无需管理员权限）。

### 3. 常用配置与自定义短语
- **基础设置可视化**：支持切换全拼及小鹤、自然码、微软、搜狗等常见双拼方案，调整候选词个数（`menu/page_size`）与候选框字号（`style/font_point`）。修改时**完整保留原 YAML 注释**，并自动先备份再部署。
- **自定义置顶短语 (`custom_phrase.txt`)**：可视化表格增删改查，保留文件头部说明注释，一键保存并重新部署生效。

### 4. 快照备份与一键回滚
- 支持手动创建或更新前自动创建配置快照（可按需包含约 400 MB 的 `.gram` 大模型），支持最大保留数量自动清理。
- 升级或改配置出现异常时，可一键停止服务、回滚至历史快照并自动重新部署。

### 5. 配置与环境诊断
- 一键扫描常见配置隐患：
  - 检测 `*.custom.yaml` 中重复的顶级 `patch:` 键（避免前面配置被覆盖失效），支持**一键自动合并修复**；
  - 检测 `.yaml` 文件是否误含 UTF-8 BOM 头，支持**一键无损去 BOM**；
  - 检测 `.gram` 模型是否缺失、损坏或长期未更新；
  - 检测小狼毫安装路径与 `WeaselServer` 服务运行状态。

### 6. 系统托盘常驻与运行日志
- 关闭主窗口默认最小化至系统托盘（极低内存占用），右键托盘菜单提供「打开主窗口 / 立即检查更新 / 更新小狼毫引擎 / 重新部署 / 重启服务 / 退出」。
- 内置实时日志面板、Windows 气泡通知以及按日滚动日志文件。

---

## 运行环境要求

- **操作系统**：Windows 10 / Windows 11 (64 位)
- **运行时**：[.NET 8.0 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/8.0)（Windows 常见开发/桌面环境多已自带）
- **输入法**：已安装 [Rime 小狼毫 (Weasel)](https://github.com/rime/weasel) 与 [万象拼音](https://github.com/amzxyz/rime-wanxiang)

---

## 快速开始

1. 前往本仓库 [Releases](https://github.com/LetMeDecay/rime-wanxiang-manager-windows/releases) 页面下载最新压缩包 `WanxiangManager-vX.Y.Z-win-x64.zip`。
2. 解压到任意目录（例如 `C:\Apps\WanxiangManager`）。
3. 双击 `WanxiangManager.exe` 启动即可使用。
4. 如需静默启动到系统托盘，可带参数运行：
   ```powershell
   WanxiangManager.exe --minimized
   ```

> **数据目录说明**：本工具的设置、更新状态、备份快照与运行日志统一保存在 `%LOCALAPPDATA%\WanxiangManager\`，卸载时直接删除程序目录与该数据目录即可，不污染系统目录。

---

## 从源码构建

需要安装 **.NET 8 SDK**：

```powershell
git clone https://github.com/LetMeDecay/rime-wanxiang-manager-windows.git
cd rime-wanxiang-manager-windows
dotnet build WanxiangManager.csproj -c Release
```

编译产物位于 `bin\Release\net8.0-windows\WanxiangManager.exe`（零第三方 NuGet 依赖，纯 .NET 8 WPF 实现）。

---

## 致谢

- [Rime / 小狼毫 (Weasel)](https://github.com/rime/weasel)
- [万象拼音 (amzxyz/rime-wanxiang)](https://github.com/amzxyz/rime-wanxiang)
- [万象词库与语法模型 (amzxyz/rime-wanxiang-data)](https://github.com/amzxyz/rime-wanxiang-data)

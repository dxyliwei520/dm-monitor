# DM 监控（DM Monitor）

一个极简的 Windows 桌面悬浮监控小窗：**CPU / 显卡 / 显存 / 内存 / 固态硬盘 / 风扇**，
置顶、无边框、可拖动、可折叠，1 秒刷新。

> 单文件 C# WinForms（.NET Framework 4.x），约 600 行，编译后 ~40 KB。
> 为 Windows 11 打造，解决了 CPU 温度读不到的一系列坑（见 [docs/pitfalls.md](docs/pitfalls.md)）。

## 功能

| 指标 | 数据来源 | 需要管理员 |
|---|---|---|
| CPU 使用率 | `GetSystemTimes` | 否 |
| **CPU 温度** | LibreHardwareMonitor + **PawnIO** 驱动（读 MSR） | 是 |
| **CPU 风扇转速** | LibreHardwareMonitor 主板 SuperIO（ITE IT8689E 等） | 是 |
| 显卡使用率 / 温度 / 风扇 % | NVML（`nvml.dll`） | 否 |
| 显存 | NVML | 否 |
| 内存 | `GlobalMemoryStatusEx` | 否 |
| 固态温度 | LibreHardwareMonitor Storage（IOCTL） | 否 |

- **折叠**：标题栏 `▾` 收起成一条，`▸` 展开（带动画）
- **拖动**：按住左键拖，松开即停
- 温度 ≥80 ℃ 橙色、≥90 ℃ 红色；显卡风扇有进度条
- 数值同时写入 `%TEMP%\dm-monitor.log`，方便排查

## 环境要求

- Windows 10 / 11 x64
- .NET Framework 4.7.2+（Win10/11 自带）
- 读 CPU 温度/风扇需要：
  1. [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases) 的 `LibreHardwareMonitorLib.dll`、`HidSharp.dll` 及依赖 DLL（放 `libs/`）
  2. [PawnIO](https://github.com/namazso/PawnIO.Setup/releases) 驱动：`PawnIO_setup.exe -install -silent`
- 显卡数据需要 NVIDIA 驱动（自带 `nvml.dll`），无 N 卡则该行显示 `—`
- 程序清单要求管理员权限（读 MSR / SuperIO 必需）

## 编译

```bat
build.bat
```

或手动：

```bat
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
%CSC% /nologo /target:winexe /platform:anycpu /optimize+ ^
  /out:DM监控.exe /win32icon:app.ico /win32manifest:app.manifest ^
  /r:libs\LibreHardwareMonitorLib.dll /r:libs\HidSharp.dll ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll ^
  src\DmMonitor.cs
```

把编译出的 exe 和 `libs\` 里的 DLL 放同一目录即可运行。

## 已知限制

- **CPU 风扇只有 RPM，没有百分比**：主板 SuperIO 的 `Control`（PWM 占空比）通常为 `null`，无法换算真实百分比。
- **CPU 温度依赖 PawnIO**：不装驱动就只能显示 `—`（这是 Windows 驱动签名策略决定的，见 pitfalls）。
- **多显卡 / 多 CPU 未适配**：默认取第一块 GPU、第一个 CPU。
- 只测过 Gigabyte Z790 + i9-14900KF + RTX 5070 Ti，其他平台理论上通用。

## 踩过的坑

全部写在 [docs/pitfalls.md](docs/pitfalls.md)，包括：

- HVCI（内存完整性）与"易受攻击驱动阻止列表"如何拦截 WinRing0
- HWiNFO 免费版为什么不支持命令行、共享内存怎么都不出现
- 技嘉 GCC 的私有管道为什么不能直接用
- ACPI 热区为什么是"死值"
- PawnIO 为什么能绕过以上所有限制
- WinForms 在 150% DPI 下窗口跑到屏幕外的修复

## 许可

MIT License，见 [LICENSE](LICENSE)。

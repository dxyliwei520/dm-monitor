# 踩坑记录：在 Windows 11 上读 CPU 温度到底有多难

> 环境：Windows 11 25H2 (build 26200) / i9-14900KF / Gigabyte Z790 EAGLE AX / RTX 5070 Ti
> 记录时间：2026-12-02

## 结论先行

**读 CPU 温度 = 需要 ring0 驱动。** Windows 11 默认会拦截绝大多数这类驱动，
必须同时满足：

1. 关闭 **内存完整性（HVCI / Core Isolation）**
2. 关闭 **Microsoft 易受攻击驱动阻止列表（Vulnerable Driver Blocklist）**
3. 使用一个**当前仍被允许**的驱动 —— 最终用 **[PawnIO](https://github.com/namazso/PawnIO.Setup)** 成功

CPU 风扇同理：主板 SuperIO（ITE IT8689E）由 LHM 通过 PawnIO 访问。

---

## 坑 1：内存完整性（HVCI）拦截

现象：LibreHardwareMonitor 打开成功，但所有 `Temperature` 传感器值为 `null`，
CPU 使用率等不依赖驱动的指标正常。

诊断：

```powershell
Get-CimInstance -Namespace root\Microsoft\Windows\DeviceGuard -ClassName Win32_DeviceGuard |
  Select-Object SecurityServicesRunning
# 含 2 → HVCI 开启
```

关闭（需重启）：

```powershell
HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity
  Enabled = 0   (DWORD)
```

注意：**关掉 HVCI 之后 CPU 温度可能依然读不到**，因为还有坑 2。

## 坑 2：易受攻击驱动阻止列表

HVCI 关了，WinRing0 仍被拒载。原因是 Windows 11 的驱动阻止列表（与 HVCI 独立）：

```powershell
HKLM\SYSTEM\CurrentControlSet\Control\CI\Config
  VulnerableDriverBlocklistEnable = 0   (DWORD，同样需要重启)
```

即使两个都关了，WinRing0 这类**证书过期**的驱动依然可能加载失败。
从 `sc query WinRing0` 查不到服务、LHM 温度全 `null` 就是这种情况。

## 坑 3：HWiNFO 免费版的连环套

思路：HWiNFO 有自己的签名驱动，应该能读。实际踩了三个坑：

1. **免费版不支持命令行参数**
   `HWiNFO64.exe -s` 会弹窗报错：
   > Command-line parameters are supported in HWiNFO64 Pro only.
2. **INI 不认手写的 SensorsOnly/SharedMem**
   预写 `HWiNFO64.INI` 里的 `SensorsOnly=1`、`SharedMem=1` 无效，
   仍然打开主窗口，共享内存对象 `Global\HWiNFO_SENS_SM2` 始终不存在。
3. **共享内存必须在界面里手动勾选**，且只能靠 GUI 交互开启。

结论：HWiNFO 免费版想无头（headless）拿数据，基本不可行。

## 坑 4：技嘉 GCC 的私有接口

GCC 能看到 CPU 温度/风扇，但那是它自己驱动算出来的。它的对外通道只有：

- 命名管道 `\\.\pipe\GigabyteEngine`
- 命名管道 `\\.\pipe\SmartGuardianFanControlCoordinateSystemPort.{guid}`
- `GHidApi.dll` / `GCC_Main_COMM_Fun.dll`（无公开 SDK）

没有文档、协议私有，逆向成本高且随版本失效，不建议。

另外：**GCC 界面是 WebView2 画的**，用 UI 自动化只能读到标签文本
（"CPU温度 / 风扇转速 / RPM"），**数值画在画布上，UIA 读不到**。

## 坑 5：ACPI 热区是"死值"

```powershell
Get-CimInstance -Namespace root/WMI -ClassName MSAcpi_ThermalZoneTemperature
# TZ00 = 27.9°C, TZ10 = 16.9°C
```

满载 25 秒后**纹丝不动** —— 说明这些是主板/机箱的静态传感器，
不是 CPU 核心温度，不能拿来当 CPU 温度显示。

## 坑 6：WinForms 窗口"消失"（150% 缩放）

现象：进程在、坐标在、`PrintWindow` 能画出内容，但屏幕上看不到窗口。

原因：系统实际是 **3840×2160 @150%**，程序清单只声明了 `dpiAware=true/pm`，
坐标被 DPI 虚拟化算到了屏幕外。

修复（两者都要）：

```xml
<dpiAware>true/pm</dpiAware>
<dpiAwareness>PerMonitorV2, PerMonitor</dpiAwareness>
```

并且 `AutoScaleMode = AutoScaleMode.Dpi`，位置放在 `OnShown` 里按物理工作区计算。

---

## 最终方案：PawnIO + LibreHardwareMonitor

1. 安装 PawnIO（合法、仍被 Windows 允许的签名驱动）：

```bat
PawnIO_setup.exe -install -silent
sc query PawnIO    :: 应为 RUNNING
```

2. 使用 LibreHardwareMonitor 0.9.6+（原生支持 PawnIO），打开：

```csharp
var c = new Computer();
c.IsCpuEnabled = true;
c.IsMotherboardEnabled = true;   // 风扇 / 主板温度
c.IsStorageEnabled = true;       // 固态温度
c.Open();
```

3. 实测读数：

```
CPU  Core Max = 34.0°C   Core Average = 30.9°C
SuperIO (ITE IT8689E): Fan #1 = 889 RPM（CPU 风扇）
                       Fan #5 = 1945 RPM（CPU OPT）
                       主板温度 #1~#6 = 23~40°C
```

## 其他坑（非温度相关）

- **NVML 读显卡**：`nvml.dll` 随 NVIDIA 驱动提供，`nvmlDeviceGetFanSpeed` 直接给百分比，
  不需要驱动签名折腾。
- **固态温度**：LHM 的 Storage 走 IOCTL（SMART），**不受 HVCI 影响**，一直可用。
- **管理员权限**：读 MSR/SuperIO 必须提权，所以 `app.manifest` 里用
  `requestedExecutionLevel level="requireAdministrator"`。
- **每次提权都弹 UAC 很烦**：可以建一个 `RunLevel=Highest` 的计划任务，
  用 `schtasks /run /tn 任务名` 启动就**不会弹 UAC**（见另一个仓库 windows-shortcut-icon-fix 的用法）。

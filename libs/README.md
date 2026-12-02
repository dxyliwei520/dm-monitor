# libs 目录

这里需要放 **LibreHardwareMonitor** 的依赖 DLL（不随仓库提交）。

## 获取方式

1. 打开 https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases
2. 下载最新 release 的 zip
3. 解压后把 `net4x` 目标框架下的这些文件复制到本目录：

```
LibreHardwareMonitorLib.dll
HidSharp.dll
System.Buffers.dll
System.Memory.dll
System.Numerics.Vectors.dll
System.Runtime.CompilerServices.Unsafe.dll
System.Threading.Tasks.Extensions.dll
（以及 release 里 net4x 目录下的其它依赖）
```

最省事的做法：把整个 `net4x` 目录的内容都复制过来。

## 注意

- 本程序只引用 `LibreHardwareMonitorLib.dll` 和 `HidSharp.dll`，
  其余是它们运行时需要的依赖，缺了会在 `Computer.Open()` 时抛
  `FileNotFoundException: System.Memory`。
- 读 CPU 温度/风扇还需要安装 **PawnIO** 驱动：
  https://github.com/namazso/PawnIO.Setup/releases
  `PawnIO_setup.exe -install -silent`

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace DmMonitor
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MonitorForm());
        }
    }

    sealed class MonitorForm : Form
    {
        static readonly Color C_BG = Color.FromArgb(14, 20, 27);
        static readonly Color C_CARD = Color.FromArgb(26, 36, 48);
        static readonly Color C_TEXT = Color.FromArgb(232, 238, 245);
        static readonly Color C_MUTE = Color.FromArgb(138, 154, 170);
        static readonly Color C_GREEN = Color.FromArgb(61, 220, 151);
        static readonly Color C_BLUE = Color.FromArgb(90, 200, 250);
        static readonly Color C_ORANGE = Color.FromArgb(255, 176, 80);
        static readonly Color C_RED = Color.FromArgb(255, 107, 107);
        static readonly string LogPath = Path.Combine(Path.GetTempPath(), "dm-monitor.log");

        Label _lblCpu, _lblGpu, _lblVram, _lblRam, _lblDisk, _lblFan, _lblFps;
        Panel _cpuTrack, _gpuTrack, _vramTrack, _ramTrack, _diskTrack, _fanTrack, _fpsTrack;
        Panel _cpuFill, _gpuFill, _vramFill, _ramFill, _diskFill, _fanFill, _fpsFill;
        Label _btnFold, _btnClose;
        System.Windows.Forms.Timer _foldAnim;
        int _fullH, _headH, _foldTarget;
        bool _collapsed;
        System.Windows.Forms.Timer _ui;
        Thread _worker;
        volatile bool _running = true;
        readonly object _lock = new object();

        float _cpuLoad = -1, _cpuTemp = -1;
        float _gpuUtil = -1, _gpuTemp = -1;
        float _vramUsed = -1, _vramTotal = -1;
        float _ramUsed = -1, _ramTotal = -1;
        float _gpuFan = -1;
        float _cpuFanRpm = -1;
        double _maxFanRpm = 2800;   // CPU 风扇满转转速（可在 dm-monitor.ini 里用 MaxCpuFanRpm 覆盖）
        PresentMonReader _pm;
        string _pmProc = "";
        string _diskText = "—";
        float _diskMax = -1;

        public MonitorForm()
        {
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            Text = "DM 监控";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(356, 412);
            BackColor = C_BG;
            TopMost = true;
            ShowInTaskbar = true;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            try
            {
                string ini = Path.Combine(Application.StartupPath, "dm-monitor.ini");
                if (File.Exists(ini))
                {
                    foreach (string line in File.ReadAllLines(ini))
                    {
                        string t = line.Trim();
                        int eq = t.IndexOf('=');
                        if (eq > 0 && t.Substring(0, eq).Trim().Equals("MaxCpuFanRpm", StringComparison.OrdinalIgnoreCase))
                        {
                            double v;
                            if (double.TryParse(t.Substring(eq + 1).Trim(), out v) && v >= 500) _maxFanRpm = v;
                        }
                    }
                }
            }
            catch { }
            try { File.WriteAllText(LogPath, "DM 监控 启动 " + DateTime.Now.ToString("HH:mm:ss") + "\r\n"); } catch { }

            BuildHeader();
            _lblCpu = BuildRow("CPU", 46, out _cpuTrack, out _cpuFill, C_GREEN);
            _lblGpu = BuildRow("显卡", 100, out _gpuTrack, out _gpuFill, C_BLUE);
            _lblVram = BuildRow("显存", 154, out _vramTrack, out _vramFill, C_BLUE);
            _lblRam = BuildRow("内存", 208, out _ramTrack, out _ramFill, C_ORANGE);
            _lblDisk = BuildRow("固态", 262, out _diskTrack, out _diskFill, C_RED);
            _lblFan = BuildRow("风扇", 316, out _fanTrack, out _fanFill, C_BLUE);
            _lblFps = BuildRow("帧数", 370, out _fpsTrack, out _fpsFill, C_GREEN);

            // 按系统 DPI 放大整体布局（AutoScaleMode.Dpi + PerMonitorV2 清单）

            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - ClientSize.Width - 16, wa.Top + 16);

            // 拖动：只有按住左键才移动；松开左键立即停止
            MouseDown += DragStart;
            MouseMove += DragMove;
            MouseUp += DragEnd;
            foreach (Control c in Controls)
            {
                if (c is Label && c.Text != "✕")
                {
                    c.MouseDown += DragStart;
                    c.MouseMove += DragMove;
                    c.MouseUp += DragEnd;
                }
            }

            _ui = new System.Windows.Forms.Timer();
            _ui.Interval = 700;
            _ui.Tick += delegate { RefreshUi(); };
            _ui.Start();

            _worker = new Thread(SampleLoop);
            _worker.IsBackground = true;
            _worker.Start();
        }

        void BuildHeader()
        {
            var title = new Label();
            title.Text = "DM 监控";
            title.Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
            title.ForeColor = C_TEXT;
            title.AutoSize = true;
            title.Location = new Point(14, 10);
            Controls.Add(title);

            var sub = new Label();
            sub.Text = "CPU · 显卡 · 内存";
            sub.Font = new Font("Microsoft YaHei UI", 7.5f);
            sub.ForeColor = C_MUTE;
            sub.AutoSize = true;
            sub.Location = new Point(100, 14);
            Controls.Add(sub);

            var close = new Label();
            close.Text = "✕";
            close.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            close.ForeColor = C_MUTE;
            close.AutoSize = false;
            close.Size = new Size(22, 22);
            close.TextAlign = ContentAlignment.MiddleCenter;
            close.Location = new Point(ClientSize.Width - 30, 8);
            close.Cursor = Cursors.Hand;
            close.Click += delegate { _running = false; _ui.Stop(); Close(); };
            close.MouseEnter += delegate { close.ForeColor = C_RED; };
            close.MouseLeave += delegate { close.ForeColor = C_MUTE; };
            Controls.Add(close);
            _btnClose = close;

            // 折叠按钮
            var fold = new Label();
            fold.Text = "▾";
            fold.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
            fold.ForeColor = C_MUTE;
            fold.AutoSize = false;
            fold.Size = new Size(22, 22);
            fold.TextAlign = ContentAlignment.MiddleCenter;
            fold.Location = new Point(ClientSize.Width - 58, 8);
            fold.Cursor = Cursors.Hand;
            fold.Click += delegate { ToggleFold(); };
            fold.MouseEnter += delegate { fold.ForeColor = C_TEXT; };
            fold.MouseLeave += delegate { fold.ForeColor = C_MUTE; };
            Controls.Add(fold);
            _btnFold = fold;

            var line = new Panel();
            line.BackColor = C_CARD;
            line.Location = new Point(12, 36);
            line.Size = new Size(ClientSize.Width - 24, 1);
            Controls.Add(line);
        }

        Label BuildRow(string name, int y, out Panel track, out Panel fill, Color color)
        {
            var n = new Label();
            n.Text = name;
            n.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            n.ForeColor = color;
            n.AutoSize = true;
            n.Location = new Point(14, y);
            Controls.Add(n);

            var val = new Label();
            val.Text = "—";
            val.Font = new Font("Microsoft YaHei UI", 9f);
            val.ForeColor = C_TEXT;
            val.AutoSize = false;
            val.Size = new Size(ClientSize.Width - 28, 20);
            val.TextAlign = ContentAlignment.TopRight;
            val.Location = new Point(14, y);
            Controls.Add(val);

            track = new Panel();
            track.BackColor = C_CARD;
            track.Location = new Point(14, y + 26);
            track.Size = new Size(ClientSize.Width - 28, 6);
            Controls.Add(track);

            fill = new Panel();
            fill.BackColor = color;
            fill.Location = new Point(0, 0);
            fill.Size = new Size(0, 6);
            track.Controls.Add(fill);
            return val;
        }

        bool _dragging; Point _dragStart; Point _formStart;
        void DragStart(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _dragging = true; _dragStart = Cursor.Position; _formStart = Location; }
        }
        void DragMove(object s, MouseEventArgs e)
        {
            if (!_dragging) return;
            // 关键：鼠标左键已经松开（哪怕抬起事件被子控件吃掉）就立刻停止拖动
            if ((Control.MouseButtons & MouseButtons.Left) == 0) { _dragging = false; return; }
            Point p = Cursor.Position;
            Location = new Point(_formStart.X + p.X - _dragStart.X, _formStart.Y + p.Y - _dragStart.Y);
        }
        void DragEnd(object s, MouseEventArgs e) { _dragging = false; }
        protected override void OnMouseUp(MouseEventArgs e) { _dragging = false; base.OnMouseUp(e); }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        static string ForegroundProcessName()
        {
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return "";
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == 0) return "";
                using (Process p = Process.GetProcessById((int)pid)) return p.ProcessName;
            }
            catch { return ""; }
        }

        // ---- 折叠 / 展开 ----
        void ToggleFold()
        {
            _collapsed = !_collapsed;
            if (_btnFold != null) _btnFold.Text = _collapsed ? "▸" : "▾";
            AnimateTo(_collapsed ? _headH : _fullH);
        }

        void AnimateTo(int target)
        {
            _foldTarget = target;
            if (_foldAnim == null)
            {
                _foldAnim = new System.Windows.Forms.Timer();
                _foldAnim.Interval = 15;
                _foldAnim.Tick += delegate
                {
                    int cur = Height;
                    int diff = _foldTarget - cur;
                    if (Math.Abs(diff) <= 8) { Height = _foldTarget; _foldAnim.Stop(); }
                    else Height = cur + diff / 2 + (diff > 0 ? 6 : -6);
                };
            }
            _foldAnim.Start();
        }

        void RefreshUi()
        {
            float cpu, cpuT, gpu, gpuT, vUsed, vTotal, rUsed, rTotal, dMax;
            string dText;
            lock (_lock)
            {
                cpu = _cpuLoad; cpuT = _cpuTemp;
                gpu = _gpuUtil; gpuT = _gpuTemp;
                vUsed = _vramUsed; vTotal = _vramTotal;
                rUsed = _ramUsed; rTotal = _ramTotal;
                dText = _diskText; dMax = _diskMax;
            }

            _lblCpu.Text = (cpu >= 0 ? "使用率 " + cpu.ToString("0") + "%" : "使用率 —")
                         + (cpuT >= 0 ? "   " + cpuT.ToString("0") + " °C" : "");
            _lblCpu.ForeColor = TempColor(cpuT, C_TEXT);
            SetBar(_cpuTrack, _cpuFill, cpu);

            _lblGpu.Text = (gpu >= 0 ? "使用率 " + gpu.ToString("0") + "%" : "使用率 —")
                         + "   " + (gpuT >= 0 ? gpuT.ToString("0") + " °C" : "—");
            _lblGpu.ForeColor = TempColor(gpuT, C_TEXT);
            SetBar(_gpuTrack, _gpuFill, gpu);

            _lblVram.Text = vTotal > 0
                ? vUsed.ToString("0.0") + " / " + vTotal.ToString("0.0") + " GB（" + (vUsed / vTotal * 100f).ToString("0") + "%）"
                : "—";
            SetBar(_vramTrack, _vramFill, vTotal > 0 ? vUsed / vTotal * 100f : -1);

            _lblRam.Text = rTotal > 0
                ? rUsed.ToString("0.0") + " / " + rTotal.ToString("0.0") + " GB（" + (rUsed / rTotal * 100f).ToString("0") + "%）"
                : "—";
            SetBar(_ramTrack, _ramFill, rTotal > 0 ? rUsed / rTotal * 100f : -1);

            _lblDisk.Text = dText;
            _lblDisk.ForeColor = TempColor(dMax, C_TEXT);
            SetBar(_diskTrack, _diskFill, dMax > 0 ? dMax : -1);

            float fan, rpm2; lock (_lock) { fan = _gpuFan; rpm2 = _cpuFanRpm; }
            int cpuPct = rpm2 > 0 ? (int)Math.Round(Math.Min(100.0, rpm2 / _maxFanRpm * 100.0)) : -1;
            _lblFan.Text = (cpuPct >= 0 ? "CPU " + cpuPct + "%" : "CPU —")
                         + "   显卡 " + (fan >= 0 ? fan.ToString("0") + "%" : "—");
            _lblFan.ForeColor = C_TEXT;
            SetBar(_fanTrack, _fanFill, Math.Max(cpuPct, (int)fan));

            // 帧数（PresentMon）
            double fFps = 0, fMs = 0, fLow = 0;
            if (_pm != null) _pm.GetFps(out fFps, out fMs, out fLow);
            _lblFps.Text = fFps > 0 ? fFps.ToString("0") + " FPS" : "—";
            _lblFps.ForeColor = fFps >= 100 ? C_GREEN : (fFps >= 50 ? Color.FromArgb(255, 210, 90) : C_RED);
            SetBar(_fpsTrack, _fpsFill, fFps > 0 ? (int)Math.Round(Math.Min(100.0, fFps / 240.0 * 100.0)) : -1);

            try
            {
                File.AppendAllText(LogPath,
                    DateTime.Now.ToString("HH:mm:ss")
                    + "  CPU " + (cpu >= 0 ? cpu.ToString("0") + "%" : "?") + " " + (cpuT >= 0 ? cpuT.ToString("0") + "C" : "?")
                    + "  GPU " + (gpu >= 0 ? gpu.ToString("0") + "%" : "?") + " " + (gpuT >= 0 ? gpuT.ToString("0") + "C" : "?")
                    + "  VRAM " + (vTotal > 0 ? vUsed.ToString("0.0") + "/" + vTotal.ToString("0.0") : "?")
                    + "  RAM " + (rTotal > 0 ? rUsed.ToString("0.0") + "/" + rTotal.ToString("0.0") : "?")
                    + "  DISK " + dText
                    + "\r\n");
            }
            catch { }
        }

        static Color TempColor(float t, Color normal)
        {
            if (t < 0) return normal;
            if (t >= 90) return C_RED;
            if (t >= 80) return C_ORANGE;
            return normal;
        }

        static void SetBar(Panel track, Panel fill, float pct)
        {
            if (track == null || fill == null) return;
            if (pct < 0) { fill.Width = 0; return; }
            if (pct > 100) pct = 100;
            fill.Width = (int)(track.Width * pct / 100f);
            fill.Height = track.Height;
        }

        static Dictionary<string, string> BuildDiskMap()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT * FROM Win32_DiskDrive"))
                {
                    foreach (ManagementObject disk in searcher.Get())
                    {
                        string model = Convert.ToString(disk["Model"]);
                        if (string.IsNullOrEmpty(model)) continue;
                        var letters = new List<string>();
                        try
                        {
                            foreach (ManagementObject part in disk.GetRelated("Win32_DiskPartition"))
                                foreach (ManagementObject ld in part.GetRelated("Win32_LogicalDisk"))
                                {
                                    string id = Convert.ToString(ld["DeviceID"]);
                                    if (!string.IsNullOrEmpty(id)) letters.Add(id.Replace(":", ""));
                                }
                        }
                        catch { }
                        map[model.Trim()] = string.Join("/", letters.ToArray());
                    }
                }
            }
            catch { }
            return map;
        }

        void SampleLoop()
        {
            Computer lhm = null;
            Nvml nv = null;
            try
            {
                lhm = new Computer();
                lhm.IsCpuEnabled = true;
                lhm.IsGpuEnabled = false;
                lhm.IsMemoryEnabled = false;
                lhm.IsMotherboardEnabled = true;
                lhm.IsStorageEnabled = true;
                lhm.IsNetworkEnabled = false;
                lhm.IsControllerEnabled = false;
                lhm.Open();
            }
            catch { lhm = null; }

            try { nv = new Nvml(); } catch { nv = null; }

            long prevIdle = 0, prevKernel = 0, prevUser = 0;
            Dictionary<string, string> diskMap = BuildDiskMap();
            int tick = 0;

            while (_running)
            {
                try
                {
                    // CPU 使用率（GetSystemTimes 差值，不依赖管理员）
                    long idle, kernel, user;
                    if (GetSystemTimes(out idle, out kernel, out user))
                    {
                        long dIdle = idle - prevIdle, dKernel = kernel - prevKernel, dUser = user - prevUser;
                        long total = dKernel + dUser;
                        if (prevKernel != 0 && total > 0)
                        {
                            float load = (float)(total - dIdle) * 100f / total;
                            if (load < 0) load = 0; if (load > 100) load = 100;
                            lock (_lock) _cpuLoad = load;
                        }
                        prevIdle = idle; prevKernel = kernel; prevUser = user;
                    }

                    // CPU 温度（LHM）
                    if (lhm != null)
                    {
                        float t = -1;
                        foreach (IHardware hw in lhm.Hardware)
                        {
                            if (hw.HardwareType != HardwareType.Cpu) continue;
                            hw.Update();
                            float pkg = -1, coreMax = -1;
                            foreach (ISensor s in hw.Sensors)
                            {
                                if (s.SensorType != SensorType.Temperature || !s.Value.HasValue) continue;
                                if (s.Name == "CPU Package") pkg = s.Value.Value;
                                else if (s.Name == "Core Max") coreMax = s.Value.Value;
                            }
                            t = pkg >= 0 ? pkg : coreMax;
                        }
                        lock (_lock) _cpuTemp = t;
                    }

                    // CPU 风扇转速（主板 SuperIO，需要 PawnIO 驱动）
                    if (lhm != null && (tick % 2 == 0))
                    {
                        float rpm = -1;
                        foreach (IHardware hw in lhm.Hardware)
                        {
                            if (hw.HardwareType != HardwareType.Motherboard) continue;
                            hw.Update();
                            var list = new List<IHardware>();
                            list.Add(hw);
                            foreach (IHardware sub in hw.SubHardware) { sub.Update(); list.Add(sub); }
                            foreach (IHardware h in list)
                                foreach (ISensor s in h.Sensors)
                                    if (s.SensorType == SensorType.Fan && s.Name == "Fan #1" && s.Value.HasValue)
                                        rpm = s.Value.Value;
                        }
                        lock (_lock) _cpuFanRpm = rpm;
                    }

                    // GPU（NVML）
                    if (nv != null)
                    {
                        GpuInfo g = nv.Sample();
                        lock (_lock)
                        {
                            _gpuUtil = g.Util;
                            _gpuTemp = g.Temp;
                            _gpuFan = g.Fan;
                            _vramUsed = g.MemUsedGB;
                            _vramTotal = g.MemTotalGB;
                        }
                    }

                    // 内存（GlobalMemoryStatusEx）
                    MEMORYSTATUSEX ms = new MEMORYSTATUSEX();
                    ms.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                    if (GlobalMemoryStatusEx(ref ms))
                    {
                        double totalGB = ms.ullTotalPhys / 1073741824.0;
                        double availGB = ms.ullAvailPhys / 1073741824.0;
                        lock (_lock)
                        {
                            _ramTotal = (float)totalGB;
                            _ramUsed = (float)(totalGB - availGB);
                        }
                    }
                }
                catch { }

                // 固态硬盘温度（LHM 的 Storage 走 IOCTL，不受 HVCI 影响；3 秒刷一次即可）
                if (lhm != null && (tick % 3 == 0))
                {
                    try
                    {
                        var parts = new List<string>();
                        float maxT = -1;
                        foreach (IHardware hw in lhm.Hardware)
                        {
                            if (hw.HardwareType != HardwareType.Storage) continue;
                            hw.Update();
                            float t = -1;
                            foreach (ISensor s in hw.Sensors)
                                if (s.SensorType == SensorType.Temperature && s.Name == "Composite Temperature" && s.Value.HasValue)
                                    t = s.Value.Value;
                            if (t <= 0) continue;
                            string letters = "";
                            foreach (var kv in diskMap)
                            {
                                if (kv.Key.IndexOf(hw.Name, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    hw.Name.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                                { letters = kv.Value; break; }
                            }
                            parts.Add((letters != "" ? letters + " " : "") + t.ToString("0") + "°");
                            if (t > maxT) maxT = t;
                        }
                        lock (_lock)
                        {
                            _diskText = parts.Count > 0 ? string.Join("  ", parts.ToArray()) : "—";
                            _diskMax = maxT;
                        }
                    }
                    catch { }
                }
                // 帧数：跟随前台窗口的进程（每 2 秒检查一次）
                if (tick % 2 == 0)
                {
                    try
                    {
                        string fg = ForegroundProcessName();
                        if (fg != _pmProc)
                        {
                            if (_pm != null) { try { _pm.Stop(); } catch { } _pm = null; }
                            _pmProc = fg;
                            if (!string.IsNullOrEmpty(fg) && fg != "DM监控" && fg != "explorer")
                            {
                                _pm = new PresentMonReader(fg, delegate { });
                                try { _pm.Start(); } catch { _pm = null; }
                            }
                        }
                    }
                    catch { }
                }
                tick++;

                Thread.Sleep(1000);
            }

            try { if (nv != null) nv.Close(); } catch { }
            try { if (lhm != null) lhm.Close(); } catch { }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);

        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.Right - Width - 16, wa.Top + 16);
                _fullH = ClientSize.Height;
                _headH = Math.Max(30, (int)Math.Round(_fullH * 40.0 / 304.0));
                if (_btnFold != null) _btnFold.Location = new Point(ClientSize.Width - 58, 8);
                if (_btnClose != null) _btnClose.Location = new Point(ClientSize.Width - 30, 8);
                TopMost = true;
                BringToFront();
                Activate();
                SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040); // NOSIZE|NOMOVE|SHOWWINDOW
            }
            catch { }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _running = false;
            base.OnFormClosing(e);
        }
    }

    struct GpuInfo
    {
        public float Util;
        public float Temp;
        public float Fan;
        public float MemUsedGB;
        public float MemTotalGB;
    }

    sealed class Nvml
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Util { public uint Gpu; public uint Memory; }
        [StructLayout(LayoutKind.Sequential)]
        struct Mem { public ulong Total; public ulong Free; public ulong Used; }

        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlShutdown();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Util utilization);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out Mem memory);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensorType, out uint temp);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetFanSpeed(IntPtr device, out uint speed);

        IntPtr _handle;
        bool _ok;

        public Nvml()
        {
            _ok = nvmlInit_v2() == 0;
            if (!_ok) return;
            uint count;
            if (nvmlDeviceGetCount_v2(out count) != 0 || count == 0) { _ok = false; return; }
            if (nvmlDeviceGetHandleByIndex_v2(0, out _handle) != 0) _ok = false;
        }

        public GpuInfo Sample()
        {
            GpuInfo g = new GpuInfo();
            g.Util = -1; g.Temp = -1; g.Fan = -1;
            if (!_ok) return g;
            try
            {
                Util u;
                if (nvmlDeviceGetUtilizationRates(_handle, out u) == 0) g.Util = u.Gpu;
                uint t;
                if (nvmlDeviceGetTemperature(_handle, 0, out t) == 0) g.Temp = t;
                uint f;
                if (nvmlDeviceGetFanSpeed(_handle, out f) == 0) g.Fan = f;
                Mem m;
                if (nvmlDeviceGetMemoryInfo(_handle, out m) == 0)
                {
                    g.MemTotalGB = m.Total / 1073741824f;
                    g.MemUsedGB = m.Used / 1073741824f;
                }
            }
            catch { }
            return g;
        }

        public void Close()
        {
            try { if (_ok) nvmlShutdown(); } catch { }
        }
    }

    internal sealed class PresentMonReader

    {

        private struct Frame

        {

            public DateTime At;

            public double Ms;

        }



        private readonly string processName;

        private readonly Action<string> status;

        private readonly object sync = new object();

        private readonly Queue<Frame> frames = new Queue<Frame>();

        private Process proc;

        private Thread reader;

        private volatile bool running;

        private double fps;

        private double frameMs;

        private double lowFps;



        public PresentMonReader(string processName, Action<string> status)

        {

            this.processName = processName;

            this.status = status;

        }



        public void Start()

        {

            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PresentMon.exe");

            if (!File.Exists(exe))

            {

                SetStatus("找不到 PresentMon.exe");

                return;

            }

            ProcessStartInfo psi = new ProcessStartInfo();

            psi.FileName = exe;

            psi.Arguments = "--process_name \"" + processName + "\" --output_stdout --no_console_stats --v1_metrics --terminate_on_proc_exit --session_name DmGameMonitor --stop_existing_session";

            psi.UseShellExecute = false;

            psi.CreateNoWindow = true;

            psi.RedirectStandardOutput = true;

            psi.RedirectStandardError = true;

            proc = new Process();

            proc.StartInfo = psi;

            proc.Start();

            running = true;

            SetStatus("监控中");

            reader = new Thread(ReadLoop);

            reader.IsBackground = true;

            reader.Name = "presentmon-reader";

            reader.Start();

            Thread err = new Thread(ReadError);

            err.IsBackground = true;

            err.Name = "presentmon-err";

            err.Start();

        }



        private void ReadLoop()

        {

            int msIndex = -1;

            try

            {

                string line;

                while (running && (line = proc.StandardOutput.ReadLine()) != null)

                {

                    if (line.Length == 0) continue;

                    if (msIndex < 0)

                    {

                        List<string> h = SplitCsv(line);

                        for (int i = 0; i < h.Count; i++)

                        {

                            if (string.Equals(h[i].Trim(), "MsBetweenPresents", StringComparison.OrdinalIgnoreCase)) { msIndex = i; break; }

                        }

                        continue;

                    }

                    List<string> c = SplitCsv(line);

                    if (c.Count <= msIndex) continue;

                    double ms;

                    if (double.TryParse(c[msIndex].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out ms) && ms > 0.01)

                        AddFrame(ms);

                }

            }

            catch { }

            if (running)

            {

                SetStatus("游戏已退出 / FPS 停止");

            }

        }



        private void ReadError()

        {

            try

            {

                string line;

                while ((line = proc.StandardError.ReadLine()) != null)

                {

                    if (line.IndexOf("access denied", StringComparison.OrdinalIgnoreCase) >= 0 ||

                        line.IndexOf("administrative", StringComparison.OrdinalIgnoreCase) >= 0)

                        SetStatus("FPS 需要管理员权限");

                    else if (line.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0)

                        SetStatus(line.Length > 80 ? line.Substring(0, 80) : line);

                }

            }

            catch { }

        }



        private void AddFrame(double ms)

        {

            DateTime now = DateTime.UtcNow;

            lock (sync)

            {

                frames.Enqueue(new Frame { At = now, Ms = ms });

                while (frames.Count > 0 && (now - frames.Peek().At).TotalSeconds > 5.0)

                    frames.Dequeue();



                double sum = 0;

                int n = 0;

                List<double> all = new List<double>();

                foreach (Frame f in frames)

                {

                    all.Add(f.Ms);

                    if ((now - f.At).TotalSeconds <= 1.0) { sum += f.Ms; n++; }

                }

                if (n > 0)

                {

                    frameMs = sum / n;

                    fps = 1000.0 / frameMs;

                }

                if (all.Count >= 20)

                {

                    all.Sort();

                    int worst = Math.Max(1, all.Count / 100);

                    double s = 0;

                    for (int i = 0; i < worst; i++) s += all[i];

                    lowFps = 1000.0 / (s / worst);

                }

                else lowFps = fps;

            }

        }



        public void GetFps(out double f, out double ms, out double low)

        {

            lock (sync) { f = fps; ms = frameMs; low = lowFps; }

        }



        public void Stop()

        {

            running = false;

            try

            {

                if (proc != null && !proc.HasExited)

                {

                    proc.Kill();

                    proc.WaitForExit(2000);

                }

            }

            catch { }

            try { if (reader != null) reader.Join(1500); } catch { }

            proc = null;

        }



        private void SetStatus(string s)

        {

            try { if (status != null) status(s); } catch { }

        }



        private static List<string> SplitCsv(string line)

        {

            List<string> result = new List<string>();

            StringBuilder sb = new StringBuilder();

            bool quote = false;

            for (int i = 0; i < line.Length; i++)

            {

                char ch = line[i];

                if (ch == '"')

                {

                    if (quote && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }

                    else quote = !quote;

                }

                else if (ch == ',' && !quote) { result.Add(sb.ToString()); sb.Length = 0; }

                else sb.Append(ch);

            }

            result.Add(sb.ToString());

            return result;

        }

    }
}

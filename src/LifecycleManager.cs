using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace AtsHelper
{
    public class UserSettings
    {
        public bool AutoStartWithGame { get; set; }
        public bool AutoCloseWithGame { get; set; }
        public bool Topmost { get; set; }
        public bool CompactMode { get; set; }
        public bool MiniHudMode { get; set; }
        public double WindowOpacity { get; set; }
        public bool HoverOpaque { get; set; }
        public string Language { get; set; }

        public UserSettings()
        {
            AutoStartWithGame = true;
            AutoCloseWithGame = true;
            Topmost = true;
            CompactMode = false;
            MiniHudMode = true;
            WindowOpacity = 0.78;
            HoverOpaque = true;
            Language = "";
        }
    }

    public static class LifecycleManager
    {
        public const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RunRegistryValueName = "AgainstTheStormHelperDaemon";
        public const string DaemonMutexName = @"Local\AtsDecisionHelperDaemon";
        public const string DaemonStopEventName = @"Local\AtsDecisionHelperDaemonStop";
        public const string UIMutexName = @"Local\AtsDecisionHelperUI";
        public const string GameProcessName = "Against the Storm";

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        private const uint TH32CS_SNAPPROCESS = 0x00000002;
        private const uint SYNCHRONIZE = 0x00100000;
        private const uint WAIT_TIMEOUT = 0x00000102;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        private static readonly object _probeLock = new object();
        private static uint _lastKnownGamePid = 0;
        private static int _lastSnapshotTick = 0;
        private static bool _hasSnapshotTick = false;
        private static bool _lastSnapshotResult = false;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        public static IntPtr FindGameWindow()
        {
            try { return FindWindow("UnityWndClass", GameProcessName); }
            catch { return IntPtr.Zero; }
        }

        public static bool IsGameWindowReady()
        {
            IntPtr h = FindGameWindow();
            return h != IntPtr.Zero && IsWindowVisible(h);
        }

        public static string SettingsPath
        {
            get
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "user_settings.json");
            }
        }

        public static UserSettings LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string raw = File.ReadAllText(SettingsPath, Encoding.UTF8);
                    var ser = new JavaScriptSerializer();
                    var s = ser.Deserialize<UserSettings>(raw);
                    if (s != null)
                    {
                        if (s.WindowOpacity < 0.08 || s.WindowOpacity > 1.0) s.WindowOpacity = 0.84;
                        s.Language = Loc.Normalize(s.Language);
                        Loc.Init(s.Language);
                        return s;
                    }
                }
            }
            catch { }
            var def = new UserSettings();
            def.Language = Loc.DetectSystemDefault();
            Loc.Init(def.Language);
            return def;
        }

        public static void SaveSettings(UserSettings s)
        {
            try
            {
                string dir = Path.GetDirectoryName(SettingsPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var ser = new JavaScriptSerializer();
                File.WriteAllText(SettingsPath, ser.Serialize(s), Encoding.UTF8);
            }
            catch { }
        }

        private static bool IsPidAlive(uint pid)
        {
            if (pid == 0) return false;
            IntPtr h = OpenProcess(SYNCHRONIZE, false, pid);
            if (h == IntPtr.Zero)
                return Marshal.GetLastWin32Error() == 5; // ERROR_ACCESS_DENIED => still running
            try
            {
                return WaitForSingleObject(h, 0) == WAIT_TIMEOUT;
            }
            finally
            {
                CloseHandle(h);
            }
        }

        public static bool IsGameRunning()
        {
            // Tier 1 (~2 µs): FindWindow("UnityWndClass", "Against the Storm")
            IntPtr hwnd = FindGameWindow();
            if (hwnd != IntPtr.Zero)
            {
                uint wndPid = 0;
                try { GetWindowThreadProcessId(hwnd, out wndPid); } catch { }
                lock (_probeLock)
                {
                    if (wndPid != 0) _lastKnownGamePid = wndPid;
                    _lastSnapshotResult = true;
                    _lastSnapshotTick = Environment.TickCount;
                    _hasSnapshotTick = true;
                }
                return true;
            }

            // Tier 2 (~3 µs): verify last known game PID is still alive even after window closes
            uint cachedPid;
            lock (_probeLock) { cachedPid = _lastKnownGamePid; }
            if (cachedPid != 0)
            {
                if (IsPidAlive(cachedPid)) return true;
                lock (_probeLock)
                {
                    if (_lastKnownGamePid == cachedPid) _lastKnownGamePid = 0;
                    _lastSnapshotResult = false;
                }
            }

            // Tier 3 (throttled to at most once per 3000 ms when idle): Win32 Toolhelp32 snapshot
            lock (_probeLock)
            {
                int now = Environment.TickCount;
                if (_hasSnapshotTick && unchecked((uint)(now - _lastSnapshotTick)) < 3000U)
                    return _lastSnapshotResult;
            }

            bool found = false;
            uint foundPid = 0;
            IntPtr snap = IntPtr.Zero;
            try
            {
                snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
                if (snap == IntPtr.Zero || snap == INVALID_HANDLE_VALUE)
                {
                    var procs = Process.GetProcessesByName(GameProcessName);
                    if (procs != null && procs.Length > 0)
                    {
                        found = true;
                        try { foundPid = (uint)procs[0].Id; } catch { }
                    }
                    if (procs != null)
                    {
                        foreach (var p in procs)
                        {
                            try { p.Dispose(); } catch { }
                        }
                    }
                }
                else
                {
                    var pe = new PROCESSENTRY32W();
                    pe.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W));
                    if (Process32FirstW(snap, ref pe))
                    {
                        do
                        {
                            if (string.Equals(pe.szExeFile, "Against the Storm.exe", StringComparison.OrdinalIgnoreCase))
                            {
                                found = true;
                                foundPid = pe.th32ProcessID;
                                break;
                            }
                        }
                        while (Process32NextW(snap, ref pe));
                    }
                }
            }
            catch { }
            finally
            {
                if (snap != IntPtr.Zero && snap != INVALID_HANDLE_VALUE)
                    CloseHandle(snap);
            }

            lock (_probeLock)
            {
                _lastSnapshotTick = Environment.TickCount;
                _hasSnapshotTick = true;
                _lastSnapshotResult = found;
                if (found && foundPid != 0) _lastKnownGamePid = foundPid;
            }
            return found;
        }

        public static bool IsAutoStartRegistered()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(RunRegistryValueName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsDaemonRunning()
        {
            bool createdNew;
            using (var m = new Mutex(false, DaemonMutexName, out createdNew))
            {
                return !createdNew;
            }
        }

        public static void SetAutoStart(bool enabled, string exePath)
        {
            var settings = LoadSettings();
            settings.AutoStartWithGame = enabled;
            settings.AutoCloseWithGame = enabled ? true : settings.AutoCloseWithGame;
            SaveSettings(settings);

            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key != null)
                    {
                        if (enabled)
                            key.SetValue(RunRegistryValueName, "\"" + exePath + "\" --daemon");
                        else if (key.GetValue(RunRegistryValueName) != null)
                            key.DeleteValue(RunRegistryValueName, false);
                    }
                }
            }
            catch { }

            if (enabled)
                EnsureDaemonRunning(exePath);
            else
                SignalDaemonStop();
        }

        public static void EnsureDaemonRunning(string exePath)
        {
            if (IsDaemonRunning()) return;

            string workDir = Path.GetDirectoryName(exePath) ?? "";
            string cmdLine = "\"" + exePath + "\" --daemon";

            // Spawn detached via WMI Win32_Process.Create so it belongs to WmiPrvSE.exe
            // and survives parent shell Job Object destruction without needing admin rights!
            try
            {
                using (var mc = new ManagementClass("Win32_Process"))
                {
                    var inParams = mc.GetMethodParameters("Create");
                    inParams["CommandLine"] = cmdLine;
                    if (!string.IsNullOrEmpty(workDir))
                        inParams["CurrentDirectory"] = workDir;
                    var outParams = mc.InvokeMethod("Create", inParams, null);
                    uint ret = outParams != null ? Convert.ToUInt32(outParams["ReturnValue"]) : 1;
                    if (ret == 0)
                    {
                        for (int i = 0; i < 10; i++)
                        {
                            Thread.Sleep(200);
                            if (IsDaemonRunning()) return;
                        }
                        return;
                    }
                }
            }
            catch { }

            // Fallback: direct CreateProcessW launch
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = "--daemon",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = workDir
                };
                Process.Start(psi);
            }
            catch { }
        }

        public static void SignalDaemonStop()
        {
            try
            {
                EventWaitHandle ev;
                if (EventWaitHandle.TryOpenExisting(DaemonStopEventName, out ev))
                {
                    ev.Set();
                    ev.Dispose();
                }
            }
            catch { }
        }

        public static int RunDaemonLoop(string exePath)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, DaemonMutexName, out createdNew))
            {
                if (!createdNew) return 0;

                try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }

                bool stopCreated;
                using (var stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, DaemonStopEventName, out stopCreated))
                {
                    stopEvent.Reset();
                    bool handledCurrentGameSession = false;

                    while (true)
                    {
                        bool gameRunning = IsGameRunning();
                        if (!gameRunning)
                        {
                            handledCurrentGameSession = false;
                        }
                        else if (!handledCurrentGameSession)
                        {
                            // Wait gently for Unity's window to appear so we don't contend with Steam cold-load
                            bool ready = IsGameWindowReady();
                            for (int wi = 0; wi < 10 && !ready; wi++)
                            {
                                if (stopEvent.WaitOne(350)) return 0;
                                if (!IsGameRunning()) { gameRunning = false; break; }
                                ready = IsGameWindowReady();
                            }
                            if (!gameRunning) continue;
                            // Brief settle so DXGI fullscreen swapchain stabilizes before WPF initializes
                            if (stopEvent.WaitOne(350)) return 0;

                            handledCurrentGameSession = true;
                            bool uiFree;
                            using (var uiCheck = new Mutex(false, UIMutexName, out uiFree))
                            {
                                if (uiFree)
                                {
                                    try
                                    {
                                        var psi = new ProcessStartInfo
                                        {
                                            FileName = exePath,
                                            Arguments = "--auto-launched",
                                            UseShellExecute = false,
                                            WorkingDirectory = Path.GetDirectoryName(exePath)
                                        };
                                        Process.Start(psi);
                                    }
                                    catch { }
                                }
                            }
                        }

                        int waitMs = gameRunning ? 2500 : 600;
                        if (stopEvent.WaitOne(waitMs))
                            break;
                    }
                }
            }
            return 0;
        }

        public static void TryBringExistingUIToFront()
        {
            try
            {
                int myPid = Process.GetCurrentProcess().Id;
                string myName = Process.GetCurrentProcess().ProcessName;
                foreach (var p in Process.GetProcessesByName(myName))
                {
                    if (p.Id == myPid) continue;
                    if (p.MainWindowHandle != IntPtr.Zero)
                    {
                        ShowWindow(p.MainWindowHandle, 9);
                        SetForegroundWindow(p.MainWindowHandle);
                        return;
                    }
                }
            }
            catch { }
        }
    }
}

// HeadsetTray —— 托盘小工具：一眼看出蓝牙耳机有没有连上电脑
// 依赖：Windows 自带 .NET Framework 4.x（无需安装任何运行库）
// 编译：运行同目录的 build.ps1
//
// 判断依据（Core Audio API）：
//   1) 当前默认播放设备是不是“耳机类”设备  -> 已连接，且正在使用
//   2) 有没有处于“活动”状态的耳机类音频端点 -> 已连接，但默认输出还不是它
//   3) 都没有                               -> 未连接耳机

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HeadsetTray
{
    internal enum HeadsetState
    {
        Disconnected = 0,       // 未连接耳机
        ConnectedInUse = 1,     // 已连接，且正在作为默认输出
        ConnectedNotDefault = 2 // 已连接，但默认输出不是它
    }

    internal sealed class Snapshot
    {
        public HeadsetState State;
        public string DefaultOutput = "";
        public string HeadsetName = "";
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (Mutex mtx = new Mutex(true, "HeadsetTray_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    return; // 已经开着一个了，直接退出
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayContext());
            }
        }
    }

    // ---------------- 音频探测 ----------------

    internal static class AudioProbe
    {
        private static readonly string[] HeadsetKeywords = new string[]
        {
            "耳机", "耳塞", "headphone", "headset", "earphone",
            "airpods", "buds", "tws", "freebuds", "bluetooth", "蓝牙"
        };

        public static bool IsHeadsetName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string lower = name.ToLowerInvariant();
            for (int i = 0; i < HeadsetKeywords.Length; i++)
            {
                if (lower.Contains(HeadsetKeywords[i])) return true;
            }
            return false;
        }

        public static Snapshot Take()
        {
            Snapshot s = new Snapshot();
            s.DefaultOutput = GetDefaultRenderName();

            // 默认输出就是耳机：已连接且正在使用
            if (IsHeadsetName(s.DefaultOutput))
            {
                s.State = HeadsetState.ConnectedInUse;
                s.HeadsetName = s.DefaultOutput;
                return s;
            }

            // 默认输出不是耳机，但系统里存在“活动”的耳机输出端点：连上了只是没切过去
            List<string> active = GetActiveRenderNames();
            for (int i = 0; i < active.Count; i++)
            {
                if (IsHeadsetName(active[i]))
                {
                    s.State = HeadsetState.ConnectedNotDefault;
                    s.HeadsetName = active[i];
                    return s;
                }
            }

            s.State = HeadsetState.Disconnected;
            return s;
        }

        private static string GetDefaultRenderName()
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            try
            {
                en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                int hr = en.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out dev);
                if (hr != 0 || dev == null) return "(无默认输出设备)";
                return GetFriendlyName(dev);
            }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (en != null) Marshal.ReleaseComObject(en);
            }
        }

        private static List<string> GetActiveRenderNames()
        {
            List<string> names = new List<string>();
            IMMDeviceEnumerator en = null;
            IMMDeviceCollection coll = null;
            try
            {
                en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                int hr = en.EnumAudioEndpoints(EDataFlow.eRender, 1 /* DEVICE_STATE_ACTIVE */, out coll);
                if (hr != 0 || coll == null) return names;
                uint count;
                coll.GetCount(out count);
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice d = null;
                    try
                    {
                        if (coll.Item(i, out d) == 0 && d != null)
                        {
                            names.Add(GetFriendlyName(d));
                        }
                    }
                    finally
                    {
                        if (d != null) Marshal.ReleaseComObject(d);
                    }
                }
            }
            finally
            {
                if (coll != null) Marshal.ReleaseComObject(coll);
                if (en != null) Marshal.ReleaseComObject(en);
            }
            return names;
        }

        private static readonly Guid PKEY_Fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
        private const uint PKEY_FriendlyName_Pid = 14;

        private static string GetFriendlyName(IMMDevice dev)
        {
            IPropertyStore store = null;
            try
            {
                int hr = dev.OpenPropertyStore(0 /* STGM_READ */, out store);
                if (hr != 0 || store == null) return "(未知设备)";
                PROPERTYKEY key;
                key.fmtid = PKEY_Fmtid;
                key.pid = PKEY_FriendlyName_Pid;
                PROPVARIANT pv;
                hr = store.GetValue(ref key, out pv);
                if (hr != 0) return "(未知设备)";
                string name = null;
                try
                {
                    if (pv.vt == 31 /* VT_LPWSTR */ && pv.p != IntPtr.Zero)
                    {
                        name = Marshal.PtrToStringUni(pv.p);
                    }
                }
                finally
                {
                    PropVariantClear(ref pv);
                }
                return string.IsNullOrEmpty(name) ? "(未知设备)" : name;
            }
            finally
            {
                if (store != null) Marshal.ReleaseComObject(store);
            }
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        // ---------------- Core Audio COM 定义 ----------------

        internal enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
        internal enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr pClient);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr pClient);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint pcDevices);
            [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams,
                                       [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            [PreserveSig] int GetState(out int pdwState);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        // x64 下 PROPVARIANT 为 24 字节；只需读取 vt 与联合体里的指针
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr p;
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out uint cProps);
            [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
            [PreserveSig] int SetValue(IntPtr key, IntPtr pv);
            [PreserveSig] int Commit();
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }
    }

    // ---------------- 开机自启动（当前用户的 Run 注册表项，不需要管理员权限） ----------------

    internal static class AutoStart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "HeadsetTray";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (k == null) return false;
                    object v = k.GetValue(ValueName);
                    return v != null && v.ToString().Length > 0;
                }
            }
            catch
            {
                return false;
            }
        }

        public static void Enable()
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (k != null) k.SetValue(ValueName, "\"" + Application.ExecutablePath + "\"");
            }
        }

        public static void Disable()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k != null) k.DeleteValue(ValueName, false);
            }
        }
    }

    // ---------------- 图标加载 ----------------
    // 图标文件由 build.ps1 用 Windows 自带的“Segoe Fluent Icons”矢量字形渲染成多尺寸 .ico，
    // 再作为内嵌资源编译进 exe：绿色耳机 = 已连接并使用中；橙色耳机 = 已连接但非默认输出；灰色喇叭 = 未连接

    internal static class IconFactory
    {
        public static Icon Create(int state)
        {
            string name;
            if (state == 1) name = "icon_green.ico";
            else if (state == 2) name = "icon_amber.ico";
            else name = "icon_gray.ico";
            using (System.IO.Stream s = typeof(IconFactory).Assembly.GetManifestResourceStream(name))
            {
                if (s == null) return SystemIcons.Application;
                // 按系统托盘实际需要的尺寸（随显示缩放变化）从多尺寸 .ico 里挑最合适的一帧
                return new Icon(s, SystemInformation.SmallIconSize);
            }
        }
    }

    // ---------------- 托盘界面 ----------------

    internal sealed class TrayContext : ApplicationContext
    {
        private readonly NotifyIcon tray;
        private readonly System.Windows.Forms.Timer timer;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem statusItem;
        private readonly ToolStripMenuItem outputItem;
        private readonly ToolStripMenuItem autoStartItem;
        private readonly Icon[] icons = new Icon[3];
        private int lastState = -1;
        private string lastDefault = "";
        private string lastHeadset = "";
        private string lastKnownHeadset = "";   // 上一次连上的耳机名，断开时用它来显示“耳机 (xx) 已断开”

        private const string AppRegKey = @"Software\HeadsetTray";
        private const string LastHeadsetValue = "LastHeadset";

        public TrayContext()
        {
            lastKnownHeadset = LoadLastHeadset();

            icons[0] = IconFactory.Create(0);
            icons[1] = IconFactory.Create(1);
            icons[2] = IconFactory.Create(2);

            statusItem = new ToolStripMenuItem("正在检测…");
            statusItem.Enabled = false;
            outputItem = new ToolStripMenuItem("");
            outputItem.Enabled = false;

            autoStartItem = MakeItem("开机自动启动", delegate { ToggleAutoStart(); });

            menu = new ContextMenuStrip();
            menu.Items.Add(statusItem);
            menu.Items.Add(outputItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(autoStartItem);
            menu.Items.Add(MakeItem("打开蓝牙设置", delegate { OpenSettings("ms-settings:bluetooth"); }));
            menu.Items.Add(MakeItem("打开声音设置", delegate { OpenSettings("ms-settings:sound"); }));
            menu.Items.Add(MakeItem("立即刷新", delegate { Check(true); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(MakeItem("退出", delegate { ExitApp(); }));
            menu.Opening += delegate { autoStartItem.Checked = AutoStart.IsEnabled(); };

            tray = new NotifyIcon();
            tray.Icon = icons[0];
            tray.Text = "耳机连接提示";
            tray.ContextMenuStrip = menu;
            tray.MouseClick += TrayMouseClick;
            tray.Visible = true;

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 1200;
            timer.Tick += delegate { Check(false); };
            timer.Start();

            Check(false);
        }

        private static ToolStripMenuItem MakeItem(string text, EventHandler onClick)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Click += onClick;
            return item;
        }

        private void TrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Check(true);
        }

        private void Check(bool manual)
        {
            Snapshot s;
            try
            {
                s = AudioProbe.Take();
            }
            catch (Exception ex)
            {
                tray.Text = Truncate("检测出错：" + ex.Message, 63);
                return;
            }

            bool changed = ((int)s.State != lastState)
                           || s.DefaultOutput != lastDefault
                           || s.HeadsetName != lastHeadset;

            if (changed)
            {
                tray.Icon = icons[(int)s.State];
                tray.Text = Truncate(BuildTooltip(s), 63);
                statusItem.Text = "状态：" + StateText(s.State);
                outputItem.Text = Truncate("默认输出：" + s.DefaultOutput, 60);
            }

            // 记住连上过的耳机名称（写进注册表，程序重启后断开通知里也还有设备名）
            if (!string.IsNullOrEmpty(s.HeadsetName) && s.HeadsetName != lastKnownHeadset)
            {
                lastKnownHeadset = s.HeadsetName;
                SaveLastHeadset(lastKnownHeadset);
            }

            if (manual)
            {
                ShowStatusToast(s);
            }
            else if (lastState != -1 && (int)s.State != lastState)
            {
                ShowStatusToast(s);
            }

            lastState = (int)s.State;
            lastDefault = s.DefaultOutput;
            lastHeadset = s.HeadsetName;
        }

        // 通知内容固定两行：
        //   第一行（标题）：耳机 (设备名)   例如  耳机 (vivo TWS 5)
        //   第二行（正文）：已连接 / 已断开
        private void ShowStatusToast(Snapshot s)
        {
            bool disconnected = s.State == HeadsetState.Disconnected;
            string device = disconnected ? lastKnownHeadset : s.HeadsetName;
            if (string.IsNullOrEmpty(device)) device = "耳机";
            string stateText = disconnected ? "已断开" : "已连接";
            tray.ShowBalloonTip(3000, device, stateText, ToolTipIcon.Info);
        }

        private static string LoadLastHeadset()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(AppRegKey, false))
                {
                    if (k == null) return "";
                    object v = k.GetValue(LastHeadsetValue);
                    return v == null ? "" : v.ToString();
                }
            }
            catch
            {
                return "";
            }
        }

        private static void SaveLastHeadset(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(AppRegKey))
                {
                    if (k != null) k.SetValue(LastHeadsetValue, name);
                }
            }
            catch { }
        }

        private static string StateText(HeadsetState st)
        {
            if (st == HeadsetState.ConnectedInUse) return "已连接耳机（正在使用）";
            if (st == HeadsetState.ConnectedNotDefault) return "已连接耳机（但不是默认输出）";
            return "未连接耳机";
        }

        private static string BuildTooltip(Snapshot s)
        {
            if (s.State == HeadsetState.ConnectedInUse)
                return "已连接耳机（正在使用）：" + s.HeadsetName;
            if (s.State == HeadsetState.ConnectedNotDefault)
                return "耳机已连接（未作为默认输出）：" + s.HeadsetName;
            return "未连接耳机 · 当前输出：" + s.DefaultOutput;
        }

        private static string Truncate(string text, int max)
        {
            if (text == null) return "";
            if (text.Length <= max) return text;
            return text.Substring(0, max - 1) + "…";
        }

        private void ToggleAutoStart()
        {
            try
            {
                if (AutoStart.IsEnabled())
                {
                    AutoStart.Disable();
                    tray.ShowBalloonTip(2500, "耳机连接提示", "已关闭开机自动启动。", ToolTipIcon.Info);
                }
                else
                {
                    AutoStart.Enable();
                    tray.ShowBalloonTip(2500, "耳机连接提示", "已开启开机自动启动，下次开机会自动运行。", ToolTipIcon.Info);
                }
            }
            catch (Exception ex)
            {
                tray.ShowBalloonTip(2500, "耳机连接提示", "设置开机自启失败：" + ex.Message, ToolTipIcon.Warning);
            }
        }

        private static void OpenSettings(string uri)
        {
            try { Process.Start(uri); }
            catch { }
        }

        private void ExitApp()
        {
            timer.Stop();
            tray.Visible = false;
            tray.Dispose();
            ExitThread();
        }
    }
}

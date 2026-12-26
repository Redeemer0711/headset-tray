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
        public bool Muted;                     // 当前默认输出是否被静音
        public int VolumePercent = 100;        // 当前默认输出音量（静音时记为 0，和系统音量面板一致）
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
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            try
            {
                en = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                int hr = en.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out dev);
                if (hr == 0 && dev != null)
                {
                    s.DefaultOutput = GetFriendlyName(dev);
                    ReadVolume(dev, s);
                }
                else
                {
                    s.DefaultOutput = "(无默认输出设备)";
                }
            }
            catch
            {
                if (string.IsNullOrEmpty(s.DefaultOutput)) s.DefaultOutput = "(无默认输出设备)";
            }
            finally
            {
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (en != null) Marshal.ReleaseComObject(en);
            }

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

        private static void ReadVolume(IMMDevice dev, Snapshot s)
        {
            object o = null;
            try
            {
                Guid iid = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A"); // IID_IAudioEndpointVolume
                int hr = dev.Activate(ref iid, 23, IntPtr.Zero, out o);
                if (hr != 0 || o == null) return;
                IAudioEndpointVolume v = (IAudioEndpointVolume)o;
                float scalar;
                bool mute;
                if (v.GetMasterVolumeLevelScalar(out scalar) != 0) return;
                v.GetMute(out mute);
                int pct = (int)Math.Round(scalar * 100f);
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                s.Muted = mute;
                s.VolumePercent = mute ? 0 : pct;
            }
            catch { }
            finally
            {
                if (o != null) Marshal.ReleaseComObject(o);
            }
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr p);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr p);
            [PreserveSig] int GetChannelCount(out uint n);
            [PreserveSig] int SetMasterVolumeLevel(float l, ref Guid g);
            [PreserveSig] int SetMasterVolumeLevelScalar(float l, ref Guid g);
            [PreserveSig] int GetMasterVolumeLevel(out float l);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float l);
            [PreserveSig] int SetChannelVolumeLevel(uint c, float l, ref Guid g);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint c, float l, ref Guid g);
            [PreserveSig] int GetChannelVolumeLevel(uint c, out float l);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint c, out float l);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid g);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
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

        // 如果用户已经开启过开机自启，但 exe 被改名或挪了位置，自动把启动项路径改成当前位置
        public static void SyncPathIfEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (k == null) return;
                    object v = k.GetValue(ValueName);
                    if (v == null) return;
                    string want = "\"" + Application.ExecutablePath + "\"";
                    if (!string.Equals(v.ToString(), want, StringComparison.OrdinalIgnoreCase))
                    {
                        Enable();
                    }
                }
            }
            catch { }
        }
    }

    // ---------------- 图标加载 ----------------
    // 图标文件由 build.ps1 用 Windows 自带的“Segoe Fluent Icons”矢量字形渲染成多尺寸 .ico，
    // 再作为内嵌资源编译进 exe：绿色耳机 = 已连接并使用中；橙色耳机 = 已连接但非默认输出；
    // 灰色喇叭 = 未连接；静音（或音量为 0）时喇叭带叉 / 耳机右下角带静音角标，未连接时喇叭声波随音量档位变化

    internal static class IconFactory
    {
        public static Icon Create(HeadsetState state, bool muted, int volumePercent)
        {
            string name;
            if (state == HeadsetState.ConnectedInUse)
            {
                name = muted ? "icon_green_mute.ico" : "icon_green.ico";
            }
            else if (state == HeadsetState.ConnectedNotDefault)
            {
                name = muted ? "icon_amber_mute.ico" : "icon_amber.ico";
            }
            else
            {
                if (muted || volumePercent <= 0) name = "icon_gray_mute.ico";
                else if (volumePercent <= 33) name = "icon_gray_low.ico";
                else if (volumePercent <= 66) name = "icon_gray_mid.ico";
                else name = "icon_gray.ico";
            }
            using (System.IO.Stream s = typeof(IconFactory).Assembly.GetManifestResourceStream(name))
            {
                if (s == null) return SystemIcons.Application;
                // 按系统托盘实际需要的尺寸（随显示缩放变化）从多尺寸 .ico 里挑最合适的一帧
                return new Icon(s, SystemInformation.SmallIconSize);
            }
        }
    }

    // ---------------- 自绘通知弹窗（右下角卡片，不抢焦点，自动收起） ----------------
    // 比系统气泡通知好看、样式自己说了算：
    //   · 深色 / 浅色主题自动跟随 Windows
    //   · 左侧 vivo TWS 5 官网透明底产品效果图（高清原图内嵌进 exe，预缩放后按像素 1:1 绘制）
    //   · 右侧两行：第一行设备名（粗体），第二行状态文字
    //   · 淡入 → 停留 5 秒 → 淡出，没有倒计时条；点一下也可以立刻关掉
    //   · 不抢键盘焦点

    internal sealed class ToastForm : Form
    {
        private enum Phase { In, Hold, Out }

        private readonly System.Windows.Forms.Timer anim;
        private readonly float scale;
        private Phase phase = Phase.Hold;
        private DateTime phaseStart;
        private double opacity;
        private int targetX, targetY;
        private string titleText = "";
        private string stateText = "";
        private int colorState;
        private bool dwmBorderOk;
        private static Bitmap productSource;
        private static bool productSourceTried;
        private Bitmap productScaled;
        private int productScaledW, productScaledH;

        private const int WidthDip = 352;
        private const int HeightDip = 84;
        private const int MarginDip = 18;
        private const int RadiusDip = 12;
        private const int EnterMs = 220;
        private const int HoldMs = 5000;
        private const int ExitMs = 260;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public ToastForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(43, 43, 43);

            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                scale = g.DpiX / 96f;
            }
            Width = (int)Math.Round(WidthDip * scale);
            Height = (int)Math.Round(HeightDip * scale);

            anim = new System.Windows.Forms.Timer();
            anim.Interval = 15;
            anim.Tick += AnimTick;
            MouseClick += delegate { if (phase != Phase.Out) BeginClose(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE：弹出时不抢焦点
                cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW：不出现在 Alt+Tab
                cp.ExStyle |= 0x00000008;   // WS_EX_TOPMOST：盖在别的窗口上面
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW：带一点阴影
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) // WM_MOUSEACTIVATE
            {
                m.Result = (IntPtr)3; // MA_NOACTIVATE
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Win11：窗口圆角和描边都交给 DWM 画（圆角和描边天然严丝合缝）；
            // 旧版系统不支持这些属性时，用同一条圆角路径做 Region + 自己描边兜底
            dwmBorderOk = false;
            try
            {
                int pref = 2; // DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND
                int hr1 = DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));

                Color bc = IsLightTheme() ? Color.FromArgb(220, 220, 220) : Color.FromArgb(76, 76, 76);
                int cref = bc.R | (bc.G << 8) | (bc.B << 16); // COLORREF = 0x00BBGGRR
                int hr2 = DwmSetWindowAttribute(Handle, 34, ref cref, sizeof(int)); // DWMWA_BORDER_COLOR

                dwmBorderOk = (hr1 == 0 && hr2 == 0);
            }
            catch
            {
                dwmBorderOk = false;
            }
            if (!dwmBorderOk)
            {
                int r = (int)Math.Round(RadiusDip * scale);
                using (GraphicsPath gp = RoundPathF(new RectangleF(0, 0, Width, Height), r))
                {
                    Region = new Region(gp);
                }
            }
        }

        // colorState：0 未连接（灰） / 1 已连接（绿） / 2 已连接但非默认输出（橙）
        public void ShowToast(string title, string state, int colorState)
        {
            titleText = title ?? "";
            stateText = state ?? "";
            this.colorState = colorState;

            Screen scr = Screen.FromPoint(Cursor.Position);
            Rectangle wa = scr.WorkingArea;
            int margin = (int)Math.Round(MarginDip * scale);
            targetX = wa.Right - Width - margin;
            targetY = wa.Bottom - Height - margin;

            if (!Visible)
            {
                Location = new Point(targetX, targetY);
                opacity = 0;
                Opacity = 0;
                phase = Phase.In;
                phaseStart = DateTime.UtcNow;
                Show();
                anim.Start();
                Invalidate();
            }
            else
            {
                // 正在显示时又来一条：刷新文字并重新计时
                phase = Phase.Hold;
                phaseStart = DateTime.UtcNow;
                opacity = 1;
                Opacity = 1;
                Location = new Point(targetX, targetY);
                anim.Start();
                Invalidate();
            }
        }

        private void BeginClose()
        {
            phase = Phase.Out;
            phaseStart = DateTime.UtcNow;
            anim.Start();
        }

        private void AnimTick(object sender, EventArgs e)
        {
            double t = (DateTime.UtcNow - phaseStart).TotalMilliseconds;

            if (phase == Phase.In)
            {
                // 淡入
                double p = Math.Min(1.0, t / EnterMs);
                opacity = p;
                Opacity = Math.Max(0, Math.Min(1, opacity));
                if (p >= 1)
                {
                    phase = Phase.Hold;
                    phaseStart = DateTime.UtcNow;
                    Opacity = 1;
                }
            }
            else if (phase == Phase.Hold)
            {
                Opacity = 1;
                if (t >= HoldMs) BeginClose();
            }
            else
            {
                // 淡出
                double p = Math.Min(1.0, t / ExitMs);
                Opacity = Math.Max(0, 1 - p);
                if (p >= 1)
                {
                    anim.Stop();
                    Hide();
                }
            }
        }

        private static bool IsLightTheme()
        {
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0);
                return v != null && Convert.ToInt32(v) != 0;
            }
            catch
            {
                return false;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            float s = scale;
            bool light = IsLightTheme();

            Color bg = light ? Color.FromArgb(250, 250, 250) : Color.FromArgb(43, 43, 43);
            Color border = light ? Color.FromArgb(220, 220, 220) : Color.FromArgb(76, 76, 76);
            Color titleCol = light ? Color.FromArgb(26, 26, 26) : Color.White;
            Color stateCol;
            Color gFrom, gTo;

            if (colorState == 1)
            {
                stateCol = light ? Color.FromArgb(21, 128, 61) : Color.FromArgb(74, 222, 128);
                gFrom = Color.FromArgb(45, 212, 160);
                gTo = Color.FromArgb(5, 150, 105);
            }
            else if (colorState == 2)
            {
                stateCol = light ? Color.FromArgb(180, 105, 0) : Color.FromArgb(255, 185, 0);
                gFrom = Color.FromArgb(255, 201, 74);
                gTo = Color.FromArgb(224, 144, 10);
            }
            else
            {
                stateCol = light ? Color.FromArgb(220, 38, 38) : Color.FromArgb(255, 77, 79);
                gFrom = Color.FromArgb(154, 160, 170);
                gTo = Color.FromArgb(104, 110, 122);
            }

            using (SolidBrush bgb = new SolidBrush(bg))
            {
                g.FillRectangle(bgb, ClientRectangle);
            }

            // 细描边（Win11 下由 DWM 按窗口圆角描边，这里就不再重复画，避免内外圆角对不上）
            if (!dwmBorderOk)
            {
                RectangleF full = new RectangleF(1f * s, 1f * s, Width - 2f * s, Height - 2f * s);
                using (GraphicsPath path = RoundPathF(full, RadiusDip * s))
                using (Pen pen = new Pen(border, Math.Max(1f, 1f * s)))
                {
                    g.DrawPath(pen, path);
                }
            }

            // 左侧：vivo TWS 5 官网透明底产品效果图（先按目标像素缩好，再 1:1 贴图，清晰不糊）
            float iconH = 58 * s;
            int ih = Math.Max(1, (int)Math.Round(iconH));
            Bitmap prod = GetScaledProduct(ih);
            float iconX = 14 * s;
            float textX;
            if (prod != null)
            {
                int ix = (int)Math.Round(iconX);
                int iy = (int)Math.Round((Height - prod.Height) / 2f);
                g.DrawImageUnscaled(prod, ix, iy);
                textX = ix + prod.Width + 14 * s;
            }
            else
            {
                // 图片资源万一缺失时退回原来的矢量徽章兜底
                float badge = 44 * s;
                RectangleF br = new RectangleF(iconX, (Height - badge) / 2f, badge, badge);
                DrawBadge(g, br, gFrom, gTo);
                textX = iconX + badge + 14 * s;
            }

            // 右侧两行文字（用 GDI TextRenderer 画，比 DrawString 锐利）
            float textW = Width - textX - 16 * s;
            TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;

            using (Font fTitle = new Font("Microsoft YaHei UI", 15.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                Rectangle tr = new Rectangle((int)Math.Round(textX), (int)Math.Round(16 * s),
                    (int)Math.Round(textW), (int)Math.Round(26 * s));
                TextRenderer.DrawText(g, titleText, fTitle, tr, titleCol, flags);
            }
            using (Font fState = new Font("Microsoft YaHei UI", 13.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                Rectangle sr = new Rectangle((int)Math.Round(textX), (int)Math.Round(43 * s),
                    (int)Math.Round(textW), (int)Math.Round(24 * s));
                TextRenderer.DrawText(g, stateText, fState, sr, stateCol, flags);
            }
        }

        // 从 exe 内嵌资源读取 vivo TWS 5 透明底效果图（也兼容同目录 PNG 文件）
        private static Bitmap LoadProductSource()
        {
            if (productSourceTried) return productSource;
            productSourceTried = true;
            try
            {
                System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
                using (System.IO.Stream st = asm.GetManifestResourceStream("earbuds_vivo_tws5.png"))
                {
                    if (st != null)
                    {
                        productSource = CopyArgbBitmap(st);
                        return productSource;
                    }
                }
            }
            catch { }
            try
            {
                string local = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "earbuds_vivo_tws5.png");
                if (System.IO.File.Exists(local))
                {
                    using (System.IO.Stream st = new System.IO.FileStream(local, System.IO.FileMode.Open, System.IO.FileAccess.Read))
                    {
                        productSource = CopyArgbBitmap(st);
                    }
                }
            }
            catch { }
            return productSource;
        }

        private static Bitmap CopyArgbBitmap(System.IO.Stream st)
        {
            using (Bitmap tmp = new Bitmap(st))
            {
                Bitmap b = new Bitmap(tmp.Width, tmp.Height, PixelFormat.Format32bppPArgb);
                using (Graphics bg = Graphics.FromImage(b))
                {
                    bg.Clear(Color.Transparent);
                    bg.DrawImageUnscaled(tmp, 0, 0);
                }
                return b;
            }
        }

        // 用高质量双三次插值按原图宽高比预先缩到实际屏幕像素尺寸，之后每次重绘都 1:1 贴图
        private Bitmap GetScaledProduct(int h)
        {
            Bitmap src = LoadProductSource();
            if (src == null) return null;
            int w = Math.Max(1, (int)Math.Round(h * (double)src.Width / src.Height));
            if (productScaled != null && productScaledW == w && productScaledH == h) return productScaled;
            if (productScaled != null) { productScaled.Dispose(); productScaled = null; }

            Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (Graphics bg = Graphics.FromImage(b))
            {
                bg.Clear(Color.Transparent);
                bg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                bg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                bg.SmoothingMode = SmoothingMode.HighQuality;
                bg.CompositingQuality = CompositingQuality.HighQuality;
                using (ImageAttributes ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    bg.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
            }
            productScaled = b;
            productScaledW = w;
            productScaledH = h;
            return productScaled;
        }

        // 把圆角渐变徽章和白色耳机图形按 4 倍尺寸画好再缩小，高分屏下边缘锐利
        private static void DrawBadge(Graphics g, RectangleF br, Color gFrom, Color gTo)
        {
            int w = (int)Math.Round(br.Width);
            int h = (int)Math.Round(br.Height);
            if (w <= 0 || h <= 0) return;
            const int ss = 4;

            using (Bitmap big = new Bitmap(w * ss, h * ss, PixelFormat.Format32bppPArgb))
            using (Graphics bg = Graphics.FromImage(big))
            {
                bg.SmoothingMode = SmoothingMode.AntiAlias;
                bg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                bg.Clear(Color.Transparent);

                float W = big.Width;
                float H = big.Height;
                RectangleF full = new RectangleF(0, 0, W, H);
                using (GraphicsPath bp = RoundPathF(full, W * 0.25f))
                using (LinearGradientBrush lb = new LinearGradientBrush(full, gFrom, gTo, 55f))
                {
                    bg.FillPath(lb, bp);
                }

                // 矢量耳机图形（设计稿 100×100，占徽章宽度 60%）
                float u = W / 100f * 0.60f;
                float ox = (W - 100f * u) / 2f;
                float oy = (H - 100f * u) / 2f;

                using (Pen pen = new Pen(Color.White, 8.6f * u))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;

                    using (GraphicsPath band = new GraphicsPath())
                    {
                        band.AddLine(ox + 22 * u, oy + 62 * u, ox + 22 * u, oy + 46 * u);
                        band.AddArc(ox + 22 * u, oy + 18 * u, 56 * u, 56 * u, 180f, 180f);
                        band.AddLine(ox + 78 * u, oy + 46 * u, ox + 78 * u, oy + 62 * u);
                        bg.DrawPath(pen, band);
                    }
                    using (GraphicsPath cupL = RoundPathF(new RectangleF(ox + 16 * u, oy + 53 * u, 20 * u, 31 * u), 6 * u))
                    {
                        bg.DrawPath(pen, cupL);
                    }
                    using (GraphicsPath cupR = RoundPathF(new RectangleF(ox + 64 * u, oy + 53 * u, 20 * u, 31 * u), 6 * u))
                    {
                        bg.DrawPath(pen, cupR);
                    }
                }

                using (ImageAttributes ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    InterpolationMode old = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(big, new Rectangle((int)Math.Round(br.X), (int)Math.Round(br.Y), w, h),
                        0, 0, big.Width, big.Height, GraphicsUnit.Pixel, ia);
                    g.InterpolationMode = old;
                }
            }
        }

        private static GraphicsPath RoundPathF(RectangleF r, float radius)
        {
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // ---------------- 托盘界面 ----------------

    internal sealed class TrayContext : ApplicationContext
    {
        private readonly NotifyIcon tray;
        private readonly ToastForm toast;
        private readonly System.Windows.Forms.Timer timer;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem statusItem;
        private readonly ToolStripMenuItem outputItem;
        private readonly ToolStripMenuItem volumeItem;
        private readonly ToolStripMenuItem autoStartItem;
        private readonly Dictionary<string, Icon> iconCache = new Dictionary<string, Icon>();
        private int lastState = -1;
        private string lastDefault = "";
        private string lastHeadset = "";
        private bool lastMuted;
        private int lastVolume = -1;
        private string lastKnownHeadset = "";   // 上一次连上的耳机名，断开时用它来显示“耳机 (xx) 已断开”

        private const string AppRegKey = @"Software\HeadsetTray";
        private const string LastHeadsetValue = "LastHeadset";

        public TrayContext()
        {
            lastKnownHeadset = LoadLastHeadset();
            AutoStart.SyncPathIfEnabled();

            statusItem = new ToolStripMenuItem("正在检测…");
            statusItem.Enabled = false;
            outputItem = new ToolStripMenuItem("");
            outputItem.Enabled = false;
            volumeItem = new ToolStripMenuItem("");
            volumeItem.Enabled = false;

            autoStartItem = MakeItem("开机自动启动", delegate { ToggleAutoStart(); });

            menu = new ContextMenuStrip();
            menu.Items.Add(statusItem);
            menu.Items.Add(outputItem);
            menu.Items.Add(volumeItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(autoStartItem);
            menu.Items.Add(MakeItem("打开蓝牙设置", delegate { OpenSettings("ms-settings:bluetooth"); }));
            menu.Items.Add(MakeItem("打开声音设置", delegate { OpenSettings("ms-settings:sound"); }));
            menu.Items.Add(MakeItem("立即刷新", delegate { Check(true); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(MakeItem("退出", delegate { ExitApp(); }));
            menu.Opening += delegate { autoStartItem.Checked = AutoStart.IsEnabled(); };

            tray = new NotifyIcon();
            tray.Icon = GetIcon(HeadsetState.Disconnected, false, 100);
            tray.Text = "耳机状态助手";
            tray.ContextMenuStrip = menu;
            tray.MouseClick += TrayMouseClick;
            tray.Visible = true;

            toast = new ToastForm();

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 500;   // 每 0.5 秒同步一次连接状态和系统音量/静音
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

            bool stateChanged = (int)s.State != lastState;
            bool changed = stateChanged
                           || s.DefaultOutput != lastDefault
                           || s.HeadsetName != lastHeadset
                           || s.Muted != lastMuted
                           || s.VolumePercent != lastVolume;

            if (changed)
            {
                tray.Icon = GetIcon(s.State, s.Muted, s.VolumePercent);
                tray.Text = Truncate(BuildTooltip(s), 63);
                statusItem.Text = "状态：" + StateText(s.State);
                outputItem.Text = Truncate("默认输出：" + s.DefaultOutput, 60);
                volumeItem.Text = VolumeText(s);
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
            lastMuted = s.Muted;
            lastVolume = s.VolumePercent;
        }

        private Icon GetIcon(HeadsetState st, bool muted, int vol)
        {
            string key = ((int)st).ToString() + "_" + (muted ? "1" : "0") + "_" + (vol < 34 ? "L" : (vol < 67 ? "M" : "H"));
            Icon ic;
            if (iconCache.TryGetValue(key, out ic)) return ic;
            ic = IconFactory.Create(st, muted, vol);
            iconCache[key] = ic;
            return ic;
        }

        private static string VolumeText(Snapshot s)
        {
            return s.Muted ? "音量：0%（已静音）" : ("音量：" + s.VolumePercent + "%");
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
            toast.ShowToast(device, stateText, (int)s.State);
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
            string vol = " · " + VolumeText(s).Replace("：", " ");
            if (s.State == HeadsetState.ConnectedInUse)
                return "已连接耳机（正在使用）：" + s.HeadsetName + vol;
            if (s.State == HeadsetState.ConnectedNotDefault)
                return "耳机已连接（未作为默认输出）：" + s.HeadsetName + vol;
            return "未连接耳机 · 当前输出：" + s.DefaultOutput + vol;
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
                    toast.ShowToast("耳机状态助手", "已关闭开机自动启动", 0);
                }
                else
                {
                    AutoStart.Enable();
                    toast.ShowToast("耳机状态助手", "已开启，下次开机会自动运行", 1);
                }
            }
            catch (Exception ex)
            {
                toast.ShowToast("耳机状态助手", "设置开机自启失败：" + ex.Message, 2);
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
            if (toast != null) { toast.Hide(); toast.Dispose(); }
            tray.Visible = false;
            tray.Dispose();
            ExitThread();
        }
    }
}
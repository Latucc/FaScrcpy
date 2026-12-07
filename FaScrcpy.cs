using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FaScrcpy
{
    static class AppPaths
    {
        public static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        public static readonly string Tools = Path.Combine(BaseDir, "scrcpy");
        public static readonly string Adb = Path.Combine(Tools, "adb.exe");
        public static readonly string ScrcpyExe = Path.Combine(Tools, "scrcpy.exe");
        public static readonly string ConfigFile = Path.Combine(BaseDir, "config.json");
        public static readonly string LogFile = Path.Combine(BaseDir, "hotkey.log");
    }

    static class Metrics
    {
        public static float Scale = 1f;

        public static int Px(int v)
        {
            return (int)Math.Round(v * Scale);
        }

        public static void Init()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                Scale = g.DpiX / 96f;
        }
    }

    static class Native
    {
        public const int WH_KEYBOARD_LL = 13;
        public const int LLKHF_ALTDOWN = 0x20;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SYSKEYDOWN = 0x0104;
        public const int WM_SYSKEYUP = 0x0105;
        public const int VK_LMENU = 0xA4;
        public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool QueryFullProcessImageName(IntPtr hProcess, uint flags, StringBuilder name, ref uint size);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    }

    static class Theme
    {
        public static Color Bg;
        public static Color Field;
        public static Color Border;
        public static Color Hover;
        public static Color Pressed;
        public static Color RowBorder;
        public static Color Text;
        public static Color Muted;
        public static Color Accent;
        public static Color StatusColor;
        public static bool Dark { get; private set; }
        public static event Action Changed;

        static Theme()
        {
            Dark = DetectDark();
            ApplyColors();
        }

        static bool DetectDark()
        {
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
                return v is int && (int)v == 0;
            }
            catch
            {
                return false;
            }
        }

        public static void Refresh()
        {
            bool dark = DetectDark();
            if (dark == Dark)
                return;
            Dark = dark;
            ApplyColors();
            Action h = Changed;
            if (h != null)
                h();
        }

        static void ApplyColors()
        {
            if (Dark)
            {
                Bg = C(0x20, 0x21, 0x24);
                Field = C(0x29, 0x2A, 0x2D);
                Border = C(0x3C, 0x40, 0x43);
                Hover = C(0x35, 0x36, 0x3A);
                Pressed = C(0x3C, 0x40, 0x43);
                RowBorder = C(0x3C, 0x40, 0x43);
                Text = C(0xE8, 0xEA, 0xED);
                Muted = C(0x5F, 0x63, 0x68);
                Accent = C(0x8A, 0xB4, 0xF8);
                StatusColor = C(0x9A, 0xA0, 0xA6);
            }
            else
            {
                Bg = C(0xF6, 0xF7, 0xF9);
                Field = C(0xFF, 0xFF, 0xFF);
                Border = C(0xDA, 0xDC, 0xE0);
                Hover = C(0xF1, 0xF3, 0xF4);
                Pressed = C(0xE8, 0xEA, 0xED);
                RowBorder = C(0xE6, 0xE9, 0xEF);
                Text = C(0x20, 0x21, 0x24);
                Muted = C(0xB0, 0xB3, 0xB8);
                Accent = C(0x1A, 0x73, 0xE8);
                StatusColor = C(0x9A, 0xA0, 0xA6);
            }
        }

        static Color C(int r, int g, int b)
        {
            return Color.FromArgb(r, g, b);
        }
    }

    abstract class ThemedControl : Control
    {
        protected ThemedControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Theme.Changed += OnThemeEvent;
        }

        void OnThemeEvent()
        {
            BackColor = Theme.Bg;
            OnThemeChanged();
            Invalidate();
        }

        protected virtual void OnThemeChanged()
        {
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Theme.Changed -= OnThemeEvent;
            base.Dispose(disposing);
        }

        protected int Px(int v)
        {
            return Metrics.Px(v);
        }

        protected static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    class RoundedButton : ThemedControl
    {
        bool _hover;
        bool _pressed;

        public RoundedButton()
        {
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei UI", 9.75F);
            TabStop = false;
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            int tw = TextRenderer.MeasureText(Text, Font).Width;
            return new Size(tw + Px(34), Px(36));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Color fill = !Enabled ? Theme.Field : (_pressed ? Theme.Pressed : (_hover ? Theme.Hover : Theme.Field));
            using (GraphicsPath path = RoundedRect(r, Px(16)))
            {
                using (SolidBrush b = new SolidBrush(fill))
                    g.FillPath(b, path);
                using (Pen p = new Pen(Theme.Border))
                    g.DrawPath(p, path);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height),
                Enabled ? Theme.Text : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _pressed = true;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _pressed = false;
            Invalidate();
            if (e.Button != MouseButtons.Left)
                return;
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            DeviceSection.RouteWheel(this, e.Delta);
        }
    }

    class RoundedInput : ThemedControl
    {
        readonly TextBox _tb = new TextBox();
        string _cue = "";

        public event EventHandler EnterPressed;

        public RoundedInput()
        {
            Cursor = Cursors.IBeam;
            _tb.BorderStyle = BorderStyle.None;
            _tb.Font = new Font("Microsoft YaHei UI", 9.75F);
            _tb.BackColor = Theme.Field;
            _tb.ForeColor = Theme.Text;
            _tb.KeyDown += OnBoxKeyDown;
            _tb.GotFocus += OnBoxFocusChanged;
            _tb.LostFocus += OnBoxFocusChanged;
            Controls.Add(_tb);
        }

        void OnBoxKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter)
                return;
            e.SuppressKeyPress = true;
            EventHandler h = EnterPressed;
            if (h != null)
                h(this, EventArgs.Empty);
        }

        void OnBoxFocusChanged(object sender, EventArgs e)
        {
            Invalidate();
        }

        public override string Text
        {
            get { return _tb.Text; }
            set { _tb.Text = value; }
        }

        public string Cue
        {
            get { return _cue; }
            set
            {
                _cue = value ?? "";
                ApplyCue();
            }
        }

        public void FocusText()
        {
            _tb.Focus();
            _tb.SelectionStart = 0;
            _tb.SelectionLength = 0;
        }

        void ApplyCue()
        {
            if (_tb.IsHandleCreated && _cue.Length > 0)
                Native.SendMessage(_tb.Handle, 0x1501, IntPtr.Zero, _cue);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyCue();
            PlaceTextBox();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            PlaceTextBox();
        }

        protected override void OnThemeChanged()
        {
            _tb.BackColor = Theme.Field;
            _tb.ForeColor = Theme.Text;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _tb.Focus();
            base.OnMouseDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            DeviceSection.RouteWheel(this, e.Delta);
        }

        void PlaceTextBox()
        {
            int x = Px(17);
            int h = _tb.PreferredHeight;
            _tb.SetBounds(x, Math.Max(0, (Height - h) / 2), Math.Max(0, Width - x * 2), h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath path = RoundedRect(r, Px(16)))
            {
                using (SolidBrush b = new SolidBrush(Theme.Field))
                    g.FillPath(b, path);
                using (Pen p = new Pen(_tb.Focused ? Theme.Accent : Theme.Border))
                    g.DrawPath(p, path);
            }
        }
    }

    class DeviceRow : ThemedControl
    {
        bool _hover;
        public bool Gray;
        public Action ShellAction;
        public Action LeftClick;

        public DeviceRow(string text, bool gray)
        {
            Text = text;
            Gray = gray;
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei UI", 9.75F);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath path = RoundedRect(r, Px(16)))
            {
                using (SolidBrush b = new SolidBrush(Theme.Field))
                    g.FillPath(b, path);
                using (Pen p = new Pen(_hover ? Theme.Accent : Theme.RowBorder))
                    g.DrawPath(p, path);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(Px(18), 0, Math.Max(0, Width - Px(20)), Height),
                Gray ? Theme.Muted : Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                Action sh = ShellAction;
                if (sh != null)
                    sh();
            }
            else if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location))
            {
                Action lc = LeftClick;
                if (lc != null)
                    lc();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            DeviceSection.RouteWheel(this, e.Delta);
        }
    }

    class RowItem : Panel
    {
        public readonly DeviceRow Row;
        public readonly RoundedButton SetBtn;
        public readonly RoundedButton OffBtn;

        public RowItem(string label, bool gray)
        {
            BackColor = Theme.Bg;
            Row = new DeviceRow(label, gray);
            SetBtn = new RoundedButton();
            SetBtn.Text = "设置";
            OffBtn = new RoundedButton();
            OffBtn.Text = "断开";
            Controls.Add(Row);
            Controls.Add(SetBtn);
            Controls.Add(OffBtn);
        }

        int Px(int v)
        {
            return Metrics.Px(v);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int sp = Px(6);
            int h = Px(36);
            int w1 = SetBtn.GetPreferredSize(Size.Empty).Width;
            int w2 = OffBtn.GetPreferredSize(Size.Empty).Width;
            Row.SetBounds(0, 0, Math.Max(0, Width - w1 - w2 - sp * 2), h);
            SetBtn.SetBounds(Row.Right + sp, 0, w1, h);
            OffBtn.SetBounds(SetBtn.Right + sp, 0, w2, h);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            DeviceSection.RouteWheel(this, e.Delta);
        }
    }

    class DeviceSection : Panel
    {
        readonly List<RowItem> _rows = new List<RowItem>();
        int _scroll;

        public DeviceSection()
        {
            DoubleBuffered = true;
            BackColor = Theme.Bg;
        }

        public int ContentHeight
        {
            get
            {
                int n = _rows.Count;
                return n == 0 ? 0 : n * Px(36) + (n - 1) * Px(6);
            }
        }

        public IEnumerable<RowItem> Rows
        {
            get { return _rows; }
        }

        int Px(int v)
        {
            return Metrics.Px(v);
        }

        public void AddRow(RowItem row)
        {
            _rows.Add(row);
            Controls.Add(row);
            ClampScroll();
            LayoutRows();
        }

        public void ClearRows()
        {
            SuspendLayout();
            for (int i = _rows.Count - 1; i >= 0; i--)
            {
                RowItem r = _rows[i];
                _rows.RemoveAt(i);
                Controls.Remove(r);
                r.Dispose();
            }
            _scroll = 0;
            ResumeLayout();
            LayoutRows();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Bg;
            foreach (RowItem r in _rows)
                r.BackColor = Theme.Bg;
            Invalidate();
        }

        void ClampScroll()
        {
            int max = Math.Max(0, ContentHeight - Height);
            if (_scroll > max)
                _scroll = max;
        }

        void LayoutRows()
        {
            SuspendLayout();
            int y = -_scroll;
            int sp = Px(6);
            int h = Px(36);
            foreach (RowItem r in _rows)
            {
                r.SetBounds(0, y, Width, h);
                y += h + sp;
            }
            ResumeLayout();
        }

        void ScrollTo(int delta)
        {
            int max = Math.Max(0, ContentHeight - Height);
            int v = _scroll - delta;
            if (v < 0)
                v = 0;
            if (v > max)
                v = max;
            if (v == _scroll)
                return;
            _scroll = v;
            LayoutRows();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ClampScroll();
            LayoutRows();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollTo(e.Delta / 120 * (Px(36) + Px(6)));
        }

        public static void RouteWheel(Control c, int delta)
        {
            Control p = c.Parent;
            while (p != null)
            {
                DeviceSection s = p as DeviceSection;
                if (s != null)
                {
                    s.ScrollTo(delta / 120 * (s.Px(36) + s.Px(6)));
                    return;
                }
                p = p.Parent;
            }
        }
    }

    class ThemedLabel : Label
    {
        readonly bool _primary;

        public ThemedLabel(bool primary)
        {
            _primary = primary;
            AutoSize = false;
            AutoEllipsis = true;
            TextAlign = ContentAlignment.MiddleLeft;
            Font = new Font("Microsoft YaHei UI", 9F);
            ForeColor = primary ? Theme.Text : Theme.StatusColor;
            BackColor = Theme.Bg;
            Theme.Changed += OnThemeEvent;
        }

        void OnThemeEvent()
        {
            ForeColor = _primary ? Theme.Text : Theme.StatusColor;
            BackColor = Theme.Bg;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Theme.Changed -= OnThemeEvent;
            base.Dispose(disposing);
        }
    }

    class Dev
    {
        public string Serial;
        public string State;
        public string Model;

        public Dev(string serial, string state, string model)
        {
            Serial = serial;
            State = state;
            Model = model;
        }
    }

    class DeviceCfg
    {
        public bool Wireless;
        public string Name = "";
        public string Cmd;
    }

    static class Adb
    {
        public static string Run(int timeoutMs, params string[] args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(AppPaths.Adb);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = AppPaths.Tools;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            psi.Arguments = JoinArgs(args);
            try
            {
                using (Process p = Process.Start(psi))
                {
                    Task<string> o = p.StandardOutput.ReadToEndAsync();
                    Task<string> er = p.StandardError.ReadToEndAsync();
                    if (!Task.WaitAll(new Task[] { o, er }, timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        return "";
                    }
                    return o.Result + er.Result;
                }
            }
            catch
            {
                return "";
            }
        }

        static string JoinArgs(string[] args)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < args.Length; i++)
            {
                if (i > 0)
                    sb.Append(' ');
                sb.Append(Quote(args[i]));
            }
            return sb.ToString();
        }

        public static string Quote(string s)
        {
            if (s.Length > 0 && s.IndexOf(' ') < 0 && s.IndexOf('\t') < 0 && s.IndexOf('"') < 0)
                return s;
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        public static string[] SplitWs(string s)
        {
            if (string.IsNullOrEmpty(s))
                return new string[0];
            return s.Trim().Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }

        public static List<Dev> ParseDevices()
        {
            string o = Run(15000, "devices", "-l");
            List<Dev> list = new List<Dev>();
            string[] lines = o.Replace("\r\n", "\n").Split('\n');
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                    continue;
                string[] parts = Regex.Split(line, "\\s+");
                if (parts.Length < 2)
                    continue;
                string model = "";
                for (int j = 2; j < parts.Length; j++)
                    if (parts[j].StartsWith("model:"))
                        model = parts[j].Substring(6).Replace('_', ' ');
                list.Add(new Dev(parts[0], parts[1], model.Length > 0 ? model : parts[0]));
            }
            return list;
        }

        public static string DefaultPrefix()
        {
            try
            {
                using (Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect("8.8.8.8", 80);
                    string ip = ((IPEndPoint)s.LocalEndPoint).Address.ToString();
                    string[] p = ip.Split('.');
                    return p[0] + "." + p[1] + "." + p[2] + ".";
                }
            }
            catch
            {
                return "172.16.22.";
            }
        }

        static readonly Regex HostRe = new Regex(@"^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(:(\d{1,5}))?$");

        public static bool ValidHost(string text)
        {
            Match m = HostRe.Match(text);
            if (!m.Success)
                return false;
            for (int i = 1; i <= 4; i++)
                if (int.Parse(m.Groups[i].Value) > 255)
                    return false;
            return true;
        }
    }

    class AskDialog : Form
    {
        readonly RoundedInput _input;
        readonly RoundedButton _cancel;
        readonly RoundedButton _ok;

        public string Value
        {
            get { return _input.Text; }
        }

        public AskDialog(Form owner, string title, string value)
        {
            Text = title;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Theme.Bg;
            if (owner != null)
                Icon = owner.Icon;
            _input = new RoundedInput();
            _input.Text = value;
            _cancel = new RoundedButton();
            _cancel.Text = "取消";
            _cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            _ok = new RoundedButton();
            _ok.Text = "确认";
            _ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(_input);
            Controls.Add(_cancel);
            Controls.Add(_ok);
            ClientSize = new Size(340, 112);
        }

        int Px(int v)
        {
            return Metrics.Px(v);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ClientSize = new Size(Px(340), Px(112));
            LayoutDialog();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _input.FocusText();
        }

        void LayoutDialog()
        {
            int m = Px(16);
            int rowH = Px(36);
            int sp = Px(12);
            int bsp = Px(6);
            int w = ClientSize.Width;
            _input.SetBounds(m, m, w - m * 2, rowH);
            int w1 = _cancel.GetPreferredSize(Size.Empty).Width;
            int w2 = _ok.GetPreferredSize(Size.Empty).Width;
            int y = m + rowH + sp;
            _ok.SetBounds(w - m - w2, y, w2, rowH);
            _cancel.SetBounds(w - m - w2 - bsp - w1, y, w1, rowH);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter)
            {
                DialogResult = DialogResult.OK;
                Close();
                return true;
            }
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    class DeviceSettingsDialog : Form
    {
        readonly ThemedLabel _lblName;
        readonly ThemedLabel _lblCmd;
        readonly RoundedInput _name;
        readonly RoundedInput _cmd;
        readonly RoundedButton _del;
        readonly RoundedButton _cancel;
        readonly RoundedButton _ok;

        public bool Deleted { get; private set; }

        public string NameValue
        {
            get { return _name.Text; }
        }

        public string CmdValue
        {
            get { return _cmd.Text; }
        }

        public DeviceSettingsDialog(Form owner, string name, string cmd)
        {
            Text = "设置";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Theme.Bg;
            if (owner != null)
                Icon = owner.Icon;
            _lblName = new ThemedLabel(true);
            _lblName.Text = "重命名";
            _lblCmd = new ThemedLabel(true);
            _lblCmd.Text = "命令";
            _name = new RoundedInput();
            _name.Text = name;
            _cmd = new RoundedInput();
            _cmd.Text = cmd;
            _cmd.Cue = "0=不带参数，空=跟随全局";
            _del = new RoundedButton();
            _del.Text = "删除";
            _del.Click += (s, e) => { Deleted = true; DialogResult = DialogResult.OK; Close(); };
            _cancel = new RoundedButton();
            _cancel.Text = "取消";
            _cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
            _ok = new RoundedButton();
            _ok.Text = "确认";
            _ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
            Controls.Add(_lblName);
            Controls.Add(_lblCmd);
            Controls.Add(_name);
            Controls.Add(_cmd);
            Controls.Add(_del);
            Controls.Add(_cancel);
            Controls.Add(_ok);
            ClientSize = new Size(340, 158);
        }

        int Px(int v)
        {
            return Metrics.Px(v);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ClientSize = new Size(Px(340), Px(158));
            LayoutDialog();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _name.FocusText();
        }

        void LayoutDialog()
        {
            int m = Px(16);
            int rowH = Px(36);
            int labelW = Px(48);
            int gap = Px(8);
            int sp = Px(10);
            int bsp = Px(12);
            int w = ClientSize.Width;
            int fieldX = m + labelW + gap;
            int fieldW = w - fieldX - m;
            int y = m;
            _lblName.SetBounds(m, y, labelW, rowH);
            _name.SetBounds(fieldX, y, fieldW, rowH);
            y += rowH + sp;
            _lblCmd.SetBounds(m, y, labelW, rowH);
            _cmd.SetBounds(fieldX, y, fieldW, rowH);
            y += rowH + bsp;
            int w1 = _del.GetPreferredSize(Size.Empty).Width;
            int w2 = _cancel.GetPreferredSize(Size.Empty).Width;
            int w3 = _ok.GetPreferredSize(Size.Empty).Width;
            _del.SetBounds(m, y, w1, rowH);
            _ok.SetBounds(w - m - w3, y, w3, rowH);
            _cancel.SetBounds(_ok.Left - Px(6) - w2, y, w2, rowH);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter)
            {
                DialogResult = DialogResult.OK;
                Close();
                return true;
            }
            if (keyData == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    class MainForm : Form
    {
        static readonly Dictionary<int, string> Hotkeys = new Dictionary<int, string>
        {
            { 0x5A, "z" }, { 0x58, "x" }, { 0x41, "a" }, { 0x53, "s" }
        };

        string _prefix = Adb.DefaultPrefix();
        string _cmd = "";
        readonly Dictionary<string, DeviceCfg> _cfg = new Dictionary<string, DeviceCfg>();
        List<Dev> _devices = new List<Dev>();
        readonly Dictionary<string, bool> _screen = new Dictionary<string, bool>();
        readonly Dictionary<int, string> _procs = new Dictionary<int, string>();
        readonly Dictionary<int, bool> _fgCache = new Dictionary<int, bool>();
        readonly RoundedInput _edit;
        readonly RoundedButton _btnCmd;
        readonly RoundedButton _btnAdb;
        readonly DeviceSection _list;
        readonly ThemedLabel _status;
        readonly Timer _timer;
        string _sig;
        int _statusToken;
        bool _polling;
        bool _connecting;
        bool _running;
        bool _shelling;
        IntPtr _hook;
        Native.HookProc _hookProc;

        public MainForm()
        {
            Text = "FaScrcpy";
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Theme.Bg;
            Icon appIcon = LoadAppIcon();
            if (appIcon != null)
                Icon = appIcon;
            LoadConfig();
            _edit = new RoundedInput();
            _edit.Text = _prefix;
            _edit.EnterPressed += (s, e) => AddDevice();
            _btnCmd = new RoundedButton();
            _btnCmd.Text = "命令";
            _btnCmd.Click += (s, e) => SetGlobalCmd();
            _btnAdb = new RoundedButton();
            _btnAdb.Text = "重启";
            _btnAdb.Click += (s, e) => RestartAdb();
            _list = new DeviceSection();
            _status = new ThemedLabel(false);
            Controls.Add(_edit);
            Controls.Add(_btnCmd);
            Controls.Add(_btnAdb);
            Controls.Add(_list);
            Controls.Add(_status);
            _timer = new Timer();
            _timer.Interval = 2000;
            _timer.Tick += (s, e) => RefreshDevices();
            Theme.Changed += ApplyTheme;
            Shown += OnShownHandler;
        }

        int Px(int v)
        {
            return Metrics.Px(v);
        }

        static Icon LoadAppIcon()
        {
            try
            {
                using (Stream s = typeof(MainForm).Assembly.GetManifestResourceStream("FaScrcpy.icon.ico"))
                {
                    if (s != null)
                        return new Icon(s);
                }
            }
            catch
            {
            }
            string[] files = new string[]
            {
                Path.Combine(AppPaths.BaseDir, "icon.ico"),
                Path.Combine(AppPaths.BaseDir, "py", "icon.ico")
            };
            foreach (string f in files)
            {
                try
                {
                    if (File.Exists(f))
                        return new Icon(f);
                }
                catch
                {
                }
            }
            return null;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ClientSize = new Size(Px(400), Px(700));
            LayoutUi();
            ApplyTitleBar();
        }

        void OnShownHandler(object sender, EventArgs e)
        {
            RefreshDevices();
            InstallHook();
            SetStatus("快捷键已启用", 4000);
            _timer.Start();
        }

        void ApplyTheme()
        {
            BackColor = Theme.Bg;
            _list.ApplyTheme();
            ApplyTitleBar();
            Invalidate(true);
        }

        void ApplyTitleBar()
        {
            if (!IsHandleCreated)
                return;
            int v = Theme.Dark ? 1 : 0;
            int r = Native.DwmSetWindowAttribute(Handle, 20, ref v, 4);
            if (r != 0)
                Native.DwmSetWindowAttribute(Handle, 19, ref v, 4);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x001A && m.LParam != IntPtr.Zero)
            {
                string s = Marshal.PtrToStringAuto(m.LParam);
                if (s != null && s.IndexOf("ImmersiveColorSet", StringComparison.Ordinal) >= 0)
                    Theme.Refresh();
            }
            base.WndProc(ref m);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutUi();
        }

        void LayoutUi()
        {
            if (!IsHandleCreated)
                return;
            int m = Px(16);
            int sp = Px(6);
            int rowH = Px(36);
            int gap = Px(8);
            int statusH = Px(22);
            int w = ClientSize.Width;
            int b1 = _btnCmd.GetPreferredSize(Size.Empty).Width;
            int b2 = _btnAdb.GetPreferredSize(Size.Empty).Width;
            _edit.SetBounds(m, m, Math.Max(0, w - m * 2 - b1 - b2 - sp * 2), rowH);
            _btnCmd.SetBounds(_edit.Right + sp, m, b1, rowH);
            _btnAdb.SetBounds(_btnCmd.Right + sp, m, b2, rowH);
            int listTop = m + rowH + gap;
            int avail = ClientSize.Height - listTop - statusH - Px(10);
            int listH = Math.Min(_list.ContentHeight, Math.Max(0, avail));
            _list.SetBounds(m, listTop, Math.Max(0, w - m * 2), listH);
            _status.Padding = new Padding(Px(6), 0, 0, 0);
            _status.SetBounds(0, ClientSize.Height - statusH, w, statusH);
        }

        void LoadConfig()
        {
            try
            {
                string text = File.ReadAllText(AppPaths.ConfigFile, Encoding.UTF8);
                Dictionary<string, object> data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);
                if (data == null)
                    return;
                object v;
                if (data.TryGetValue("cmd", out v))
                    _cmd = ((v as string) ?? "").Trim();
                if (data.TryGetValue("devices", out v))
                {
                    Dictionary<string, object> devs = v as Dictionary<string, object>;
                    if (devs == null)
                        return;
                    foreach (KeyValuePair<string, object> kv in devs)
                    {
                        Dictionary<string, object> dv = kv.Value as Dictionary<string, object>;
                        if (dv == null)
                            continue;
                        DeviceCfg c = new DeviceCfg();
                        object t;
                        if (dv.TryGetValue("wireless", out t))
                            c.Wireless = t is bool && (bool)t;
                        if (dv.TryGetValue("name", out t))
                            c.Name = ((t as string) ?? "").Trim();
                        if (dv.TryGetValue("cmd", out t))
                        {
                            string cs = t as string;
                            c.Cmd = cs == null ? null : cs.Trim();
                        }
                        _cfg[kv.Key] = c;
                    }
                }
            }
            catch
            {
            }
        }

        void SaveConfig()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n  \"cmd\": ").Append(JsonStr(_cmd)).Append(",\n  \"devices\": {");
                bool first = true;
                foreach (KeyValuePair<string, DeviceCfg> kv in _cfg)
                {
                    if (!first)
                        sb.Append(',');
                    first = false;
                    sb.Append("\n    ").Append(JsonStr(kv.Key)).Append(": {\n      \"wireless\": ")
                      .Append(kv.Value.Wireless ? "true" : "false")
                      .Append(",\n      \"name\": ").Append(JsonStr(kv.Value.Name))
                      .Append(",\n      \"cmd\": ").Append(kv.Value.Cmd == null ? "null" : JsonStr(kv.Value.Cmd))
                      .Append("\n    }");
                }
                sb.Append(first ? "}\n}" : "\n  }\n}");
                File.WriteAllText(AppPaths.ConfigFile, sb.ToString(), new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        static string JsonStr(string s)
        {
            StringBuilder sb = new StringBuilder("\"");
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (ch < 0x20)
                            sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else
                            sb.Append(ch);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        DeviceCfg Entry(string key, bool wireless)
        {
            DeviceCfg e;
            if (!_cfg.TryGetValue(key, out e))
            {
                e = new DeviceCfg();
                e.Wireless = wireless;
                _cfg[key] = e;
            }
            return e;
        }

        void Prune(string key)
        {
            DeviceCfg e;
            if (_cfg.TryGetValue(key, out e) && !e.Wireless && e.Name.Length == 0 && e.Cmd == null)
                _cfg.Remove(key);
        }

        void RestartAdb()
        {
            _prefix = Adb.DefaultPrefix();
            _edit.Text = _prefix;
            SetStatus("正在重启 ADB…");
            RunCmds(new string[][] { new string[] { "kill-server" }, new string[] { "start-server" } }, "ADB 已重启");
        }

        void RunCmds(string[][] cmds, string msg)
        {
            if (_running)
                return;
            _running = true;
            Task.Factory.StartNew(() =>
            {
                foreach (string[] c in cmds)
                    Adb.Run(20000, c);
                return msg;
            }).ContinueWith(t => Ui(() =>
            {
                _running = false;
                SetStatus(t.Result);
                _sig = null;
                RefreshDevices();
            }));
        }

        void AddDevice()
        {
            string text = _edit.Text.Trim();
            if (Regex.IsMatch(text, @"^\d{1,3}$"))
                text = _prefix + text;
            if (!Adb.ValidHost(text))
            {
                SetStatus("请输入完整 IP 或末段数字");
                return;
            }
            Entry(text.Split(':')[0], true).Wireless = true;
            _edit.Text = _prefix;
            SaveConfig();
            _sig = null;
            RefreshDevices();
        }

        void RemoveDevice(string key, bool wireless, string serial)
        {
            _cfg.Remove(key);
            SaveConfig();
            _sig = null;
            if (wireless && serial != null && serial.Length > 0)
                RunCmds(new string[][] { new string[] { "disconnect", serial } }, "已移除 " + key);
            else
            {
                SetStatus("已移除 " + key);
                RefreshDevices();
            }
        }

        void DeviceSettings(string key, string def, bool wireless, string serial)
        {
            DeviceCfg entry;
            _cfg.TryGetValue(key, out entry);
            string cur = entry != null ? entry.Cmd : null;
            string initial = entry != null ? entry.Name : "";
            if (initial.Length == 0)
                initial = def;
            DeviceSettingsDialog dlg = new DeviceSettingsDialog(this, initial, cur == "" ? "0" : (cur ?? ""));
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;
            if (dlg.Deleted)
            {
                RemoveDevice(key, wireless, serial);
                return;
            }
            string name = dlg.NameValue.Trim();
            string text = dlg.CmdValue.Trim();
            DeviceCfg e = Entry(key, wireless);
            e.Name = name == def ? "" : name;
            if (text == "0")
                e.Cmd = "";
            else if (text.Length > 0)
                e.Cmd = text;
            else
                e.Cmd = null;
            Prune(key);
            SaveConfig();
            _sig = null;
            RefreshDevices();
        }

        void DisconnectDevice(string key, string serial)
        {
            if (serial == null || serial.Length == 0)
                return;
            RunCmds(new string[][] { new string[] { "disconnect", serial } }, "已断开 " + key);
        }

        void OpenShell(string key, bool wireless, string serial)
        {
            if (serial != null && serial.Length > 0)
            {
                SpawnShell(serial);
                return;
            }
            if (!wireless)
            {
                SetStatus("设备未就绪，无法打开 shell");
                return;
            }
            if (_shelling)
                return;
            _shelling = true;
            SetStatus("正在连接 " + key + "…");
            Task.Factory.StartNew(() =>
            {
                Adb.Run(5000, "connect", key);
                foreach (Dev d in Adb.ParseDevices())
                    if (d.State == "device" && d.Serial.Split(':')[0] == key)
                        return d.Serial;
                return "";
            }).ContinueWith(t => Ui(() =>
            {
                _shelling = false;
                string found = t.Status == TaskStatus.RanToCompletion ? t.Result : "";
                if (found.Length > 0)
                    SpawnShell(found);
                else
                    SetStatus("连接失败，无法打开 shell");
                _sig = null;
                RefreshDevices();
            }));
        }

        void SpawnShell(string serial)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe",
                    "/k \"" + AppPaths.Adb + "\" -s " + serial + " shell");
                psi.UseShellExecute = true;
                psi.WorkingDirectory = AppPaths.Tools;
                Process.Start(psi);
                SetStatus("已打开 " + serial + " 的 shell");
            }
            catch (Exception ex)
            {
                SetStatus("打开失败：" + ex.Message);
            }
        }

        void SetGlobalCmd()
        {
            AskDialog dlg = new AskDialog(this, "命令", _cmd);
            if (dlg.ShowDialog(this) != DialogResult.OK)
                return;
            _cmd = dlg.Value.Trim();
            SaveConfig();
            _sig = null;
            RefreshDevices();
        }

        void Launch(string key, string serial)
        {
            if (!File.Exists(AppPaths.ScrcpyExe))
            {
                SetStatus("未找到 scrcpy.exe");
                return;
            }
            DeviceCfg entry;
            _cfg.TryGetValue(key, out entry);
            string c = entry != null ? entry.Cmd : null;
            string cmd;
            if (c == null)
                cmd = _cmd;
            else if (c == "")
                cmd = "";
            else
                cmd = c;
            try
            {
                List<string> args = new List<string>();
                args.Add("-s");
                args.Add(serial);
                if (cmd.IndexOf("--mouse-bind", StringComparison.Ordinal) < 0)
                    args.Add("--mouse-bind=bhsh:++++");
                string[] extra = Adb.SplitWs(cmd);
                args.AddRange(extra);
                StringBuilder line = new StringBuilder();
                foreach (string a in args)
                {
                    if (line.Length > 0)
                        line.Append(' ');
                    line.Append(Adb.Quote(a));
                }
                ProcessStartInfo psi = new ProcessStartInfo(AppPaths.ScrcpyExe);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = AppPaths.Tools;
                psi.Arguments = line.ToString();
                Process p = Process.Start(psi);
                _procs[p.Id] = serial;
                if (Array.IndexOf(extra, "-S") >= 0 || Array.IndexOf(extra, "--turn-screen-off") >= 0)
                    _screen[serial] = false;
                SetStatus(("已启动，" + key + " " + cmd).TrimEnd());
            }
            catch (Exception ex)
            {
                SetStatus("启动失败：" + ex.Message);
            }
        }

        void ConnectAndLaunch(string key)
        {
            if (_connecting)
                return;
            _connecting = true;
            SetStatus("正在连接 " + key + "…");
            Task.Factory.StartNew(() =>
            {
                Adb.Run(5000, "connect", key);
                return Adb.ParseDevices();
            }).ContinueWith(t => Ui(() =>
            {
                _connecting = false;
                if (t.Status != TaskStatus.RanToCompletion)
                    return;
                List<Dev> devices = t.Result;
                _sig = null;
                Rebuild(devices);
                string keyIp = key.Split(':')[0];
                string serial = null;
                foreach (Dev d in devices)
                {
                    if (d.State == "device" && d.Serial.Split(':')[0] == keyIp)
                    {
                        serial = d.Serial;
                        break;
                    }
                }
                if (serial != null)
                    Launch(keyIp, serial);
                else
                    SetStatus("连接失败：" + key);
            }));
        }

        void OnShortcut(string action, int pid)
        {
            string serial;
            if (!_procs.TryGetValue(pid, out serial) || string.IsNullOrEmpty(serial))
                serial = AnySerial();
            if (string.IsNullOrEmpty(serial))
                return;
            if (action == "z")
                KeyEvent(serial, 187);
            else if (action == "x")
                KeyEvent(serial, 3);
            else if (action == "s")
            {
                KeyEvent(serial, 26);
                bool on;
                _screen.TryGetValue(serial, out on);
                _screen[serial] = !on;
            }
            else
            {
                bool on;
                if (!_screen.TryGetValue(serial, out on))
                    on = true;
                KeyEvent(serial, on ? 223 : 224);
                _screen[serial] = !on;
            }
        }

        void KeyEvent(string serial, int keycode)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(AppPaths.Adb);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = AppPaths.Tools;
                psi.Arguments = "-s " + Adb.Quote(serial) + " shell input keyevent " + keycode;
                Process.Start(psi);
            }
            catch
            {
            }
        }

        string AnySerial()
        {
            foreach (Dev d in _devices)
                if (d.State == "device")
                    return d.Serial;
            return null;
        }

        void RefreshDevices()
        {
            if (_polling)
                return;
            _polling = true;
            Task.Factory.StartNew(() => Adb.ParseDevices()).ContinueWith(t => Ui(() =>
            {
                _polling = false;
                if (t.Status != TaskStatus.RanToCompletion)
                    return;
                OnPolled(t.Result);
            }));
        }

        void OnPolled(List<Dev> devices)
        {
            _devices = devices;
            string sig = Signature(devices);
            if (sig == _sig)
                return;
            _sig = sig;
            Rebuild(devices);
        }

        string Signature(List<Dev> devices)
        {
            StringBuilder sb = new StringBuilder();
            foreach (Dev d in devices)
                sb.Append(d.Serial).Append('|').Append(d.State).Append('|').Append(d.Model).Append('\n');
            sb.Append(_cmd).Append('\n');
            foreach (KeyValuePair<string, DeviceCfg> kv in _cfg)
            {
                sb.Append(kv.Key).Append('|')
                  .Append(kv.Value.Wireless ? '1' : '0').Append('|')
                  .Append(kv.Value.Name).Append('|')
                  .Append(kv.Value.Cmd == null ? "<null>" : kv.Value.Cmd).Append('\n');
            }
            return sb.ToString();
        }

        void Rebuild(List<Dev> devices)
        {
            SuspendLayout();
            _list.SuspendLayout();
            _list.ClearRows();
            Dictionary<string, bool> live = new Dictionary<string, bool>();
            foreach (Dev d in devices)
                live[IpPart(d.Serial)] = true;
            foreach (Dev d in devices)
                if (d.Serial.IndexOf(':') < 0)
                    AddRow(d.Serial, d.Model, d.State != "device", d.State == "device" ? d.Serial : null, false);
            foreach (Dev d in devices)
                if (d.Serial.IndexOf(':') >= 0)
                {
                    string k = IpPart(d.Serial);
                    AddRow(k, k, d.State != "device", d.State == "device" ? d.Serial : null, true);
                }
            foreach (KeyValuePair<string, DeviceCfg> kv in _cfg)
                if (kv.Value.Wireless && !live.ContainsKey(kv.Key))
                    AddRow(kv.Key, kv.Key, true, null, true);
            _list.ResumeLayout();
            ResumeLayout();
            LayoutUi();
        }

        static string IpPart(string serial)
        {
            return serial.Split(':')[0];
        }

        void AddRow(string key, string def, bool gray, string serial, bool wireless)
        {
            DeviceCfg entry;
            string label = _cfg.TryGetValue(key, out entry) && entry.Name.Length > 0 ? entry.Name : def;
            RowItem item = new RowItem(label, gray);
            string k = key;
            string s = serial;
            string d = def;
            bool w = wireless;
            item.Row.LeftClick = () =>
            {
                if (s != null)
                    Launch(k, s);
                else if (w)
                    ConnectAndLaunch(k);
            };
            item.Row.ShellAction = () => OpenShell(k, w, s);
            item.SetBtn.Click += (o, e) => DeviceSettings(k, d, w, s);
            item.OffBtn.Enabled = w && s != null;
            item.OffBtn.Click += (o, e) => DisconnectDevice(k, s);
            _list.AddRow(item);
        }

        void Ui(Action a)
        {
            if (IsDisposed || !IsHandleCreated)
                return;
            try
            {
                BeginInvoke(a);
            }
            catch (InvalidOperationException)
            {
            }
        }

        void SetStatus(string msg)
        {
            SetStatus(msg, 0);
        }

        void SetStatus(string msg, int timeoutMs)
        {
            _status.Text = msg;
            int token = ++_statusToken;
            if (timeoutMs > 0)
            {
                Task.Delay(timeoutMs).ContinueWith(t => Ui(() =>
                {
                    if (token == _statusToken)
                        _status.Text = "";
                }));
            }
        }

        void InstallHook()
        {
            try
            {
                File.WriteAllText(AppPaths.LogFile, "", new UTF8Encoding(false));
            }
            catch
            {
            }
            _hookProc = HookCallback;
            _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _hookProc, IntPtr.Zero, 0);
            LogLine("hook installed: " + (_hook != IntPtr.Zero));
        }

        IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                int msg = wParam.ToInt32();
                if (code >= 0 && (msg == Native.WM_KEYDOWN || msg == Native.WM_KEYUP ||
                                  msg == Native.WM_SYSKEYDOWN || msg == Native.WM_SYSKEYUP))
                {
                    Native.KBDLLHOOKSTRUCT kb = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                    string action;
                    if (Hotkeys.TryGetValue((int)kb.vkCode, out action))
                    {
                        int pid = ScrcpyForegroundPid();
                        bool alt = (kb.flags & Native.LLKHF_ALTDOWN) != 0 ||
                                   (Native.GetAsyncKeyState(Native.VK_LMENU) & 0x8000) != 0;
                        bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
                        LogLine(string.Format("vk={0:X2} flags={1:X2} pid={2} alt={3} down={4}",
                            kb.vkCode, kb.flags, pid, alt, down));
                        if (pid != 0 && alt)
                        {
                            if (down)
                            {
                                string act = action;
                                int p = pid;
                                Ui(() => OnShortcut(act, p));
                            }
                            return (IntPtr)1;
                        }
                    }
                }
                return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        int ScrcpyForegroundPid()
        {
            IntPtr hwnd = Native.GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
                return 0;
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0)
                return 0;
            int p = (int)pid;
            bool known;
            if (!_fgCache.TryGetValue(p, out known))
            {
                known = ProcessName(pid).ToLowerInvariant() == "scrcpy.exe";
                _fgCache[p] = known;
            }
            return known ? p : 0;
        }

        static string ProcessName(uint pid)
        {
            IntPtr h = Native.OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero)
                return "";
            try
            {
                StringBuilder sb = new StringBuilder(260);
                uint size = 260;
                if (Native.QueryFullProcessImageName(h, 0, sb, ref size))
                    return Path.GetFileName(sb.ToString());
                return "";
            }
            finally
            {
                Native.CloseHandle(h);
            }
        }

        static void LogLine(string text)
        {
            try
            {
                File.AppendAllText(AppPaths.LogFile, DateTime.Now.ToString("HH:mm:ss ") + text + "\n", new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _timer.Stop();
            if (_hook != IntPtr.Zero)
            {
                Native.UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Theme.Changed -= ApplyTheme;
            base.Dispose(disposing);
        }
    }

    static class Program
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

        [STAThread]
        static void Main()
        {
            try { Native.SetProcessDPIAware(); }
            catch { }
            Metrics.Init();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { SetCurrentProcessExplicitAppUserModelID("FaScrcpy"); }
            catch { }
            Application.Run(new MainForm());
        }
    }
}

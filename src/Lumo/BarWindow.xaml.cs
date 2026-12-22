using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Forms = System.Windows.Forms;
using MenuItem = System.Windows.Controls.MenuItem;
using Image = System.Windows.Controls.Image;

namespace Lumo
{
    public partial class BarWindow : Window
    {
        IntPtr _hwnd;
        HwndSource _source;
        BarStyle _st;
        StackPanel _panel;
        readonly List<Slot> _slots = new List<Slot>();
        static readonly Dictionary<string, ImageSource> IconCache = new Dictionary<string, ImageSource>();
        readonly DispatcherTimer _saveTimer;
        bool _introDone;
        DateTime _lastWheel = DateTime.MinValue;
        int _taskbarCreatedMsg;
        bool _rendering;
        double _mouseX = double.NaN;
        public const string InternalFormat = "LumoItemId";

        class Slot
        {
            public BarItem Item;
            public Grid Root;
            public Grid IconHost;
            public UIElement Img;
            public Border Highlight;
            public ScaleTransform Scale, ClickScale;
            public RotateTransform Rot, ClickRot;
            public TranslateTransform Move, ClickMove;
            public double Mag = 1, MagTarget = 1;
            public bool Hovered;
        }

        static AppSettings S => App.Settings;

        public BarWindow()
        {
            InitializeComponent();
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); App.SaveSettings(); };

            MouseRightButtonUp += OnEmptyRightClick;
            PreviewMouseWheel += OnWheel;
            DragOver += OnDragOver;
            DragEnter += OnDragOver;
            DragLeave += (s, e) => { DropMarker.Visibility = Visibility.Collapsed; SetDropFolder(null); };
            Drop += OnDrop;
            ItemsHost.MouseMove += (s, e) => { _mouseX = e.GetPosition(ItemsHost).X; if (_st?.Hover == HoverAnim.Magnify) StartRendering(); };
            ItemsHost.MouseLeave += (s, e) => { _mouseX = double.NaN; if (_st?.Hover == HoverAnim.Magnify) StartRendering(); };
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, e) => Dispatcher.BeginInvoke(new Action(() => { ForgetWindowState(); ApplySettings(false); }));
            IsVisibleChanged += (s, e) => { if (IsVisible) ForgetWindowState(); };
            DpiChanged += (s, e) => Dispatcher.BeginInvoke(new Action(() => PositionWindow()), DispatcherPriority.Background);
        }

        /// <summary>Esquece o que já foi aplicado na janela, para reaplicar tudo na próxima vez.</summary>
        void ForgetWindowState() { _accentKey = null; _lastCornerPref = -1; _rgnClearedFor = (-1, -1); _lastRect = default; }

        void SaveSoon() { _saveTimer.Stop(); _saveTimer.Start(); }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            _source = HwndSource.FromHwnd(_hwnd);
            _source.CompositionTarget.BackgroundColor = Colors.Transparent;
            _source.AddHook(WndProc);
            _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");

            long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex |= Native.WS_EX_TOOLWINDOW;
            ex &= ~Native.WS_EX_APPWINDOW;
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));

            int v = 1;
            Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, 4);
            v = Native.DWMWCP_DONOTROUND;
            Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref v, 4);
            v = Native.DWMWA_COLOR_NONE;
            Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_BORDER_COLOR, ref v, 4);

            ApplySettings();
            PlayIntro();
            ContentRendered += (s2, e2) => ScheduleRegion();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int RegisterWindowMessage(string msg);

        [DllImport("user32.dll")]
        static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_WINDOWPOSCHANGING && S.Layer == BarLayer.DesktopOnly)
            {
                // Fica logo acima da área de trabalho. Não usa "o fundo de tudo": depois do
                // "Mostrar área de trabalho" o Windows sobe a área de trabalho para a frente e a barra
                // ficaria escondida atrás dela ao rolar ou clicar.
                var pos = Marshal.PtrToStructure<Native.WINDOWPOS>(lParam);
                var host = Native.FindDesktopHost();
                if (host != IntPtr.Zero)
                {
                    var above = GetWindow(host, 3 /*GW_HWNDPREV*/);
                    // pula as janelas do próprio Lumo (ex.: a pasta aberta) e a própria barra
                    if (above == _hwnd) pos.flags |= Native.SWP_NOZORDER;
                    else
                    {
                        pos.hwndInsertAfter = above == IntPtr.Zero ? IntPtr.Zero /*HWND_TOP*/ : above;
                        pos.flags &= ~Native.SWP_NOZORDER;
                    }
                }
                else
                {
                    pos.hwndInsertAfter = Native.HWND_BOTTOM;
                    pos.flags &= ~Native.SWP_NOZORDER;
                }
                Marshal.StructureToPtr(pos, lParam, false);
            }
            else if (msg == Native.WM_SETTINGCHANGE && wParam.ToInt32() == 0x2F /*SPI_SETWORKAREA*/)
            {
                Dispatcher.BeginInvoke(new Action(PositionWindow));
            }
            else if (_taskbarCreatedMsg != 0 && msg == _taskbarCreatedMsg)
            {
                // Explorer reiniciou: refaz o vínculo com a área de trabalho
                Dispatcher.BeginInvoke(new Action(ApplyLayer), DispatcherPriority.Background);
            }
            return IntPtr.Zero;
        }

        // ------------------------------------------------------------------ aplicar configurações

        public void ApplySettings() => ApplySettings(true);

        public void ApplySettings(bool rebuild)
        {
            if (_hwnd == IntPtr.Zero) return;
            S.EnsureRows();
            _st = S.EffectiveStyle(S.CurrentRow);
            if (rebuild || _panel == null)
            {
                var p = BuildPanel(S.CurrentRow);
                SetPanel(p, 0);
            }
            UpdateDots(0);
            ApplyLook();
            PositionWindow();
            ApplyBackdrop();
            ApplyLayer();
            PreloadFolderIcons();
            if (App.Current != null) App.Current.UpdateTray();
        }

        Thickness ContentPadding => new Thickness(_st.Padding, 0, _st.Padding, 0);

        double DotScaleF => Math.Clamp(S.DotScale, 50, 300) / 100.0;
        double DotsWidth => (S.ShowRowDots && S.Rows.Count > 1) ? Math.Max(14, Math.Ceiling(7 * DotScaleF) + 8) : 0;

        double RowContentWidth(int rowIndex)
        {
            var st = S.EffectiveStyle(rowIndex);
            double w = 0;
            foreach (var it in S.Rows[rowIndex].Items)
                w += it.Kind == ItemKind.Divider ? st.DividerWidth : st.IconSize + st.IconSpacing;
            if (S.Rows[rowIndex].Items.Count == 0) w = 340;
            return w + st.Padding * 2;
        }

        double RowAutoHeight(int rowIndex)
        {
            var st = S.EffectiveStyle(rowIndex);
            return st.IconSize + st.Padding * 2;
        }

        Size BarSize()
        {
            double w, h;
            // Linhas vazias não contam para a largura (só a linha atual, se ela estiver vazia)
            IEnumerable<int> rows = S.SameWidthAllRows
                ? Enumerable.Range(0, S.Rows.Count).Where(i => i == S.CurrentRow || S.Rows[i].Items.Count > 0).ToList()
                : new List<int> { S.CurrentRow };
            if (S.WidthMode == SizeMode.Fixed) w = S.FixedWidth;
            else w = Math.Max(S.MinWidth, rows.Max(RowContentWidth) + DotsWidth);
            if (S.HeightMode == SizeMode.Fixed) h = S.FixedHeight;
            else h = Math.Max(S.MinHeight, rows.Max(RowAutoHeight));
            return new Size(Math.Max(40, w), Math.Max(24, h));
        }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(System.Drawing.Point pt, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr hmon, int type, out uint dpiX, out uint dpiY);

        public static Forms.Screen TargetScreen()
        {
            var scr = Forms.Screen.AllScreens.FirstOrDefault(x => x.DeviceName == S.Monitor);
            return scr ?? Forms.Screen.PrimaryScreen;
        }

        double _scale = 1;
        int _pxW, _pxH;
        (int, int, int, int) _lastRect;
        int _lastCornerPref = -1;
        (int, int) _rgnClearedFor = (-1, -1);
        string _accentKey;

        public void PositionWindow()
        {
            if (_hwnd == IntPtr.Zero || _st == null) return;
            var scr = TargetScreen();
            var wa = scr.WorkingArea;
            double scale = 1;
            try
            {
                var mon = MonitorFromPoint(new System.Drawing.Point(wa.Left + wa.Width / 2, wa.Top + wa.Height / 2), 2);
                if (GetDpiForMonitor(mon, 0, out uint dx, out _) == 0) scale = dx / 96.0;
            }
            catch { scale = VisualTreeHelper.GetDpi(this).DpiScaleX; }
            _scale = scale;

            var size = BarSize();
            int pxW = (int)Math.Round(size.Width * scale);
            int pxH = (int)Math.Round(size.Height * scale);
            // A barra nunca passa de 98% da largura da tela; se os atalhos não couberem, eles diminuem um pouco.
            int maxW = (int)Math.Floor(wa.Width * 0.98);
            pxW = Math.Min(pxW, maxW);
            FitPanel(pxW / scale);
            pxH = Math.Min(pxH, wa.Height);
            int x = wa.Left + (int)Math.Round((wa.Width - pxW) * Math.Clamp(S.PositionX, 0, 100) / 100.0);
            int y = wa.Top + (int)Math.Round((wa.Height - pxH) * Math.Clamp(S.PositionY, 0, 100) / 100.0);

            // Só mexe na janela quando a posição ou o tamanho mudam de verdade:
            // reposicionar a cada troca de linha fazia o Windows recompor o fundo à toa.
            var rect = (x, y, pxW, pxH);
            if (rect != _lastRect)
            {
                Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, pxW, pxH, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                _lastRect = rect;
            }
            _pxW = pxW; _pxH = pxH;
            ApplyRegion();
            ScheduleRegion();
        }

        void FitPanel(double actualDip)
        {
            if (_panel == null) return;
            double f = 1;
            double content = RowContentWidth(S.CurrentRow) - _st.Padding * 2;
            double room = actualDip - DotsWidth - _st.Padding * 2;
            if (content > 0 && room > 0 && content > room + 0.5) f = Math.Clamp(room / content, 0.3, 1);
            _panel.LayoutTransform = f < 0.999 ? new ScaleTransform(f, f) : null;
        }

        double RadiusPx()
        {
            double max = Math.Min(_pxW, _pxH) / 2.0;
            return max * Math.Clamp(_st.CornerRoundness, 0, 100) / 100.0;
        }

        DispatcherTimer _rgnTimer;

        // O WPF pode limpar a região logo depois de mostrar/redimensionar a janela,
        // então ela é reaplicada um pouco depois.
        void ScheduleRegion()
        {
            Dispatcher.BeginInvoke(new Action(ApplyRegion), DispatcherPriority.ApplicationIdle);
            if (_rgnTimer == null)
            {
                _rgnTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                _rgnTimer.Tick += (s, e) => { _rgnTimer.Stop(); ApplyRegion(); };
            }
            _rgnTimer.Stop(); _rgnTimer.Start();
        }

        bool UsesBlur => _st != null && _st.Theme != BarTheme.Transparent && _st.Theme != BarTheme.Solid;

        // Com efeito de desfoque o Windows 11 só recorta os cantos pelo próprio DWM
        // (reto, pequeno 4px ou padrão 8px). Sem desfoque, qualquer arredondamento funciona.
        public static int BlurCornerMode(int pct) => pct <= 0 ? Native.DWMWCP_DONOTROUND : pct <= 20 ? 3 : 2;

        void ApplyRegion()
        {
            if (_pxW <= 0 || _hwnd == IntPtr.Zero) return;
            // Tirar a região força o Windows a redesenhar a janela inteira; faz isso só quando o tamanho muda.
            if (_rgnClearedFor != (_pxW, _pxH))
            {
                Native.SetWindowRgn(_hwnd, IntPtr.Zero, true);
                _rgnClearedFor = (_pxW, _pxH);
            }
            CornerRadius cr;
            int pref;
            if (UsesBlur)
            {
                pref = BlurCornerMode(_st.CornerRoundness);
                cr = new CornerRadius(pref == 2 ? 8 : pref == 3 ? 4 : 0);
            }
            else
            {
                pref = Native.DWMWCP_DONOTROUND;
                cr = new CornerRadius(RadiusPx() / _scale);
            }
            if (pref != _lastCornerPref)
            {
                Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4);
                _lastCornerPref = pref;
            }
            Tint.CornerRadius = cr; Noise.CornerRadius = cr; Sheen.CornerRadius = cr; Outline.CornerRadius = cr;
        }

        public static Color ParseColor(string hex, Color fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fallback; }
        }

        static ImageBrush _noiseBrush;
        static ImageBrush NoiseBrush()
        {
            if (_noiseBrush != null) return _noiseBrush;
            int n = 128; var px = new byte[n * n * 4]; var rnd = new Random(7);
            for (int i = 0; i < n * n; i++)
            {
                byte v = (byte)rnd.Next(256);
                px[i * 4] = v; px[i * 4 + 1] = v; px[i * 4 + 2] = v; px[i * 4 + 3] = 255;
            }
            var bmp = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, n * 4);
            bmp.Freeze();
            _noiseBrush = new ImageBrush(bmp) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, n, n), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
            _noiseBrush.Freeze();
            return _noiseBrush;
        }

        /// <summary>Cor dos detalhes por cima da barra (divisor, destaque, contorno): escura quando a barra é clara.</summary>
        static Color Ink(BarStyle st, byte a)
        {
            var c = ParseColor(Theme.BarColor(st.BackgroundColor), Color.FromRgb(32, 32, 32));
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
            bool light = lum > 0.6 && (st.Theme == BarTheme.Solid || st.Transparency < 70);
            return light ? Color.FromArgb((byte)Math.Min(255, a * 1.1), 0, 0, 0) : Color.FromArgb(a, 255, 255, 255);
        }

        void ApplyLook()
        {
            var c = ParseColor(Theme.BarColor(_st.BackgroundColor), Color.FromRgb(32, 32, 32));
            // Transparência: curva não linear para o controle ter efeito visível em toda a faixa
            // (uma camada escura por cima do desfoque cobre muito rápido se for linear).
            double t = Math.Clamp(_st.Transparency, 0, 100) / 100.0;
            if (_st.Theme == BarTheme.Mica) t *= 0.8;
            else if (_st.Theme == BarTheme.MicaAlt) { t *= 0.65; c = Color.FromRgb((byte)(c.R * 0.8), (byte)(c.G * 0.8), (byte)(c.B * 0.8)); }
            byte a;
            if (_st.Theme == BarTheme.Solid) a = 255;
            else if (_st.Theme == BarTheme.Transparent) a = (byte)Math.Round(255 * (1 - t));
            else a = (byte)Math.Round(255 * Math.Pow(1 - t, 2.2));
            Tint.Background = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));

            Noise.Background = _st.Theme == BarTheme.Frosted ? NoiseBrush() : null;
            Noise.Opacity = 0.07;

            if (_st.Theme == BarTheme.Glass)
            {
                var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                g.GradientStops.Add(new GradientStop(Color.FromArgb(0x38, 255, 255, 255), 0));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(0x08, 255, 255, 255), 0.5));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 255, 255, 255), 1));
                Sheen.Background = g;
            }
            else Sheen.Background = null;

            Outline.BorderBrush = _st.ShowBorder
                ? new SolidColorBrush(Ink(_st, (byte)Math.Round(255 * Math.Clamp(_st.BorderOpacity, 0, 100) / 100.0)))
                : null;

            // Texto do aviso em cor legível
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
            EmptyHint.Foreground = (lum > 0.6 && a > 140) ? Brushes.Black : Brushes.White;

            ContentGrid.Margin = new Thickness(Math.Max(4, _st.Padding - (DotsWidth > 0 ? 6 : 0)), 0, _st.Padding, 0);
            DotsColumn.Width = new GridLength(DotsWidth);
        }

        void ApplyBackdrop()
        {
            if (_hwnd == IntPtr.Zero) return;
            var c = ParseColor(Theme.BarColor(_st.BackgroundColor), Color.FromRgb(32, 32, 32));
            uint bgr = (uint)(c.B << 16 | c.G << 8 | c.R);
            // Reaplicar o desfoque faz o Windows descartar e recriar o fundo desfocado: por um quadro
            // a barra fica sem fundo e o que está atrás (ex.: neve animada) aparece. Só reaplica se mudou.
            string key = UsesBlur ? "blur:" + bgr : "off";
            if (key != _accentKey)
            {
                if (UsesBlur) Native.SetAccent(_hwnd, Native.AccentState.EnableAcrylicBlurBehind, 0x01000000 | bgr);
                else Native.SetAccent(_hwnd, Native.AccentState.Disabled, 0);
                _accentKey = key;
            }
            ScheduleRegion();
        }

        public void ApplyLayer()
        {
            if (_hwnd == IntPtr.Zero) return;
            if (S.Layer == BarLayer.AlwaysOnTop)
            {
                Native.SetWindowLongPtr(_hwnd, Native.GWLP_HWNDPARENT, IntPtr.Zero);
                Topmost = true;
                Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            else
            {
                Topmost = false;
                Native.SetWindowPos(_hwnd, Native.HWND_NOTOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                var host = Native.FindDesktopHost();
                Native.SetWindowLongPtr(_hwnd, Native.GWLP_HWNDPARENT, host);
                Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
        }

        // ------------------------------------------------------------------ animações utilitárias

        double SpeedFactor => 1.6 - 1.1 * Math.Clamp(_st?.AnimSpeed ?? 50, 0, 100) / 100.0;
        Duration Dur(double ms) => new Duration(TimeSpan.FromMilliseconds(Math.Max(1, ms * SpeedFactor)));
        double K => Math.Clamp(_st?.HoverIntensity ?? 50, 0, 100) / 100.0;

        static void Anim(Animatable target, DependencyProperty dp, double to, Duration d, IEasingFunction ease = null)
        {
            var a = new DoubleAnimation(to, d) { EasingFunction = ease ?? new CubicEase { EasingMode = EasingMode.EaseOut } };
            target.BeginAnimation(dp, a, HandoffBehavior.SnapshotAndReplace);
        }

        static void AnimEl(UIElement target, DependencyProperty dp, double to, Duration d, IEasingFunction ease = null)
        {
            var a = new DoubleAnimation(to, d) { EasingFunction = ease ?? new CubicEase { EasingMode = EasingMode.EaseOut } };
            target.BeginAnimation(dp, a, HandoffBehavior.SnapshotAndReplace);
        }

        static DoubleAnimationUsingKeyFrames Keys(double totalMs, params (double t, double v)[] frames)
        {
            var k = new DoubleAnimationUsingKeyFrames { Duration = new Duration(TimeSpan.FromMilliseconds(totalMs)) };
            foreach (var f in frames)
                k.KeyFrames.Add(new EasingDoubleKeyFrame(f.v, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(totalMs * f.t)), new SineEase { EasingMode = EasingMode.EaseInOut }));
            return k;
        }

        void PlayIntro()
        {
            if (_introDone) return;
            _introDone = true;
            var d = new Duration(TimeSpan.FromMilliseconds(450));
            switch (S.Intro)
            {
                case IntroAnim.Fade:
                    Root.Opacity = 0; AnimEl(Root, OpacityProperty, 1, d); break;
                case IntroAnim.SlideDown:
                    Root.Opacity = 0; RootMove.Y = -24; AnimEl(Root, OpacityProperty, 1, d); Anim(RootMove, TranslateTransform.YProperty, 0, d); break;
                case IntroAnim.SlideUp:
                    Root.Opacity = 0; RootMove.Y = 24; AnimEl(Root, OpacityProperty, 1, d); Anim(RootMove, TranslateTransform.YProperty, 0, d); break;
                case IntroAnim.Pop:
                    Root.Opacity = 0; RootScale.ScaleX = RootScale.ScaleY = 0.85;
                    AnimEl(Root, OpacityProperty, 1, d);
                    Anim(RootScale, ScaleTransform.ScaleXProperty, 1, d, new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut });
                    Anim(RootScale, ScaleTransform.ScaleYProperty, 1, d, new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut });
                    break;
            }
        }

        // ------------------------------------------------------------------ construir linha

        StackPanel BuildPanel(int rowIndex)
        {
            var st = S.EffectiveStyle(rowIndex);
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent };
            panel.HorizontalAlignment = S.Align switch { ItemAlign.Left => HorizontalAlignment.Left, ItemAlign.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
            panel.Tag = new List<Slot>();
            foreach (var item in S.Rows[rowIndex].Items)
            {
                if (item.Kind == ItemKind.Divider) panel.Children.Add(BuildDivider(item, st));
                else
                {
                    var slot = BuildSlot(item, st);
                    ((List<Slot>)panel.Tag).Add(slot);
                    panel.Children.Add(slot.Root);
                }
            }
            return panel;
        }

        void SetPanel(StackPanel p, int dir)
        {
            var old = _panel;
            _panel = p;
            _slots.Clear();
            _slots.AddRange((List<Slot>)p.Tag);
            ItemsHost.Children.Add(p);
            EmptyHint.Visibility = S.Rows[S.CurrentRow].Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (old == null) return;
            if (dir == 0 || S.RowTransition == RowTransition.None)
            {
                ItemsHost.Children.Remove(old);
                return;
            }

            double h = Math.Max(30, ActualHeight);
            var d = Dur(300);
            old.IsHitTestVisible = false;
            if (S.RowTransition == RowTransition.Slide)
            {
                var to = new TranslateTransform(); old.RenderTransform = to;
                var tn = new TranslateTransform(0, dir * h); p.RenderTransform = tn;
                Anim(to, TranslateTransform.YProperty, -dir * h, d);
                Anim(tn, TranslateTransform.YProperty, 0, d);
            }
            p.Opacity = 0;
            AnimEl(p, OpacityProperty, 1, d);
            var fade = new DoubleAnimation(0, d);
            fade.Completed += (s, e) => ItemsHost.Children.Remove(old);
            old.BeginAnimation(OpacityProperty, fade);
        }

        FrameworkElement BuildDivider(BarItem item, BarStyle st)
        {
            var g = new Grid { Width = st.DividerWidth, Background = Brushes.Transparent, Tag = item };
            switch (st.DividerStyle)
            {
                case DividerStyle.Line:
                    g.Children.Add(new Rectangle { Width = 1, Height = st.IconSize * 0.62, Fill = new SolidColorBrush(Ink(st, 0x55)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                    break;
                case DividerStyle.Dot:
                    g.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = new SolidColorBrush(Ink(st, 0x88)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                    break;
            }
            g.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                var cm = NewMenu();
                cm.Items.Add(Mi("Remover divisor", SymbolRegular.Delete24, () => RemoveItem(item)));
                cm.Items.Add(new Separator());
                AddCommonMenuItems(cm);
                cm.IsOpen = true;
            };
            return g;
        }

        Slot BuildSlot(BarItem item, BarStyle st)
        {
            var slot = new Slot { Item = item };
            double size = st.IconSize;
            var root = new Grid { Width = size + st.IconSpacing, Background = Brushes.Transparent, Tag = item, Cursor = Cursors.Hand };
            double hl = size + Math.Min(st.IconSpacing, 12);
            var highlight = new Border
            {
                Width = hl, Height = hl, CornerRadius = new CornerRadius(hl * 0.22),
                Background = new SolidColorBrush(Ink(st, 0x22)),
                Opacity = 0, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            root.Children.Add(highlight);

            var host = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5) };
            slot.Scale = new ScaleTransform(); slot.ClickScale = new ScaleTransform();
            slot.Rot = new RotateTransform(); slot.ClickRot = new RotateTransform();
            slot.Move = new TranslateTransform(); slot.ClickMove = new TranslateTransform();
            var tg = new TransformGroup();
            tg.Children.Add(slot.ClickScale); tg.Children.Add(slot.Scale); tg.Children.Add(slot.Rot); tg.Children.Add(slot.ClickRot);
            tg.Children.Add(slot.Move); tg.Children.Add(slot.ClickMove);
            host.RenderTransform = tg;

            UIElement visual;
            if (item.IsFolder)
            {
                // a pasta fica um pouco maior que os ícones, como no Menu Iniciar
                double fs = Math.Round(size * 1.12);
                host.Width = host.Height = fs;
                root.Width = Math.Max(root.Width, fs);
                visual = BuildFolderTile(item, fs);
                host.Children.Add(visual);
            }
            else
            {
            var img = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            img.Source = GetIcon(item.Path, (int)size);
            visual = img;
            if (img.Source == null)
            {
                host.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(size * 0.22), Background = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)),
                    Child = new System.Windows.Controls.TextBlock { Text = string.IsNullOrEmpty(item.Name) ? "?" : item.Name.Substring(0, 1).ToUpper(), FontSize = size * 0.45, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                });
            }
            host.Children.Add(img);
            }
            root.Children.Add(host);

            slot.Root = root; slot.IconHost = host; slot.Img = visual; slot.Highlight = highlight;

            string tip = item.IsFolder ? FolderName(item) : string.IsNullOrWhiteSpace(item.Name) ? IconLoader.DisplayName(item.Path) : item.Name;
            if (S.ShowTooltips)
            {
                root.MouseEnter += (s, e) => ShowTipSoon(root, tip);
                root.MouseLeave += (s, e) => HideTip(false);
                root.PreviewMouseDown += (s, e) => HideTip(true);
            }

            Point down = new Point(); bool pressed = false;
            root.MouseEnter += (s, e) => HoverIn(slot);
            root.MouseLeave += (s, e) => { pressed = false; HoverOut(slot); };
            root.MouseMove += (s, e) =>
            {
                if (_st.Hover == HoverAnim.Tilt) TiltMove(slot, e.GetPosition(root));
                if (pressed && e.LeftButton == MouseButtonState.Pressed)
                {
                    var p = e.GetPosition(this);
                    if (Math.Abs(p.X - down.X) > 6 || Math.Abs(p.Y - down.Y) > 6)
                    {
                        pressed = false;
                        HoverOut(slot);
                        var data = new DataObject(InternalFormat, item.Id);
                        root.Opacity = 0.4;
                        try { DragDrop.DoDragDrop(root, data, DragDropEffects.Move); } catch { }
                        root.Opacity = 1;
                        DropMarker.Visibility = Visibility.Collapsed;
                    }
                }
            };
            root.MouseLeftButtonDown += (s, e) => { pressed = true; down = e.GetPosition(this); e.Handled = true; };
            root.MouseLeftButtonUp += (s, e) =>
            {
                if (!pressed) return;
                pressed = false; e.Handled = true;
                PlayClick(slot);
                if (item.IsFolder) ToggleFolder(item);
                else Launch(item, false);
            };
            root.MouseRightButtonUp += (s, e) => { e.Handled = true; if (item.IsFolder) ShowFolderMenu(item); else ShowItemMenu(slot); };
            return slot;
        }

        // ------------------------------------------------------------------ nome ao passar o mouse
        // Caixinha própria (o ToolTip padrão tem margens de sombra que tiram ela do centro).

        System.Windows.Controls.Primitives.Popup _tip;
        System.Windows.Controls.TextBlock _tipText;
        DispatcherTimer _tipTimer;
        FrameworkElement _tipTarget;
        const double TipGap = 4;

        System.Windows.Controls.Border _tipBox;
        TranslateTransform _tipMove;

        void ColorTip()
        {
            _tipText.Foreground = Theme.IsLight ? new SolidColorBrush(Color.FromRgb(0x2E, 0x2E, 0x2E)) : Brushes.White;
            _tipBox.Background = new SolidColorBrush(Theme.IsLight ? Color.FromRgb(0xF9, 0xF9, 0xF9) : Color.FromRgb(0x2B, 0x2B, 0x2B));
            _tipBox.BorderThickness = new Thickness(Theme.IsLight ? 1 : 0);
            _tipBox.BorderBrush = new SolidColorBrush(Color.FromArgb(0x1F, 0, 0, 0));
        }

        void EnsureTip()
        {
            if (_tip != null) return;
            _tipText = new System.Windows.Controls.TextBlock { FontSize = 12, Foreground = Brushes.White, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI") };
            _tipMove = new TranslateTransform();
            // igual à dica do Windows 11: grafite, sem borda, cantos levemente arredondados
            _tipBox = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B)),
                CornerRadius = new CornerRadius(4), Padding = new Thickness(8), Child = _tipText, Opacity = 0,
                RenderTransform = _tipMove
            };
            _tip = new System.Windows.Controls.Primitives.Popup
            {
                AllowsTransparency = true, Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
                PlacementTarget = this, StaysOpen = true, IsHitTestVisible = false, Focusable = false,
                Child = _tipBox
            };
            _tipTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
            _tipTimer.Tick += (s, e) => { _tipTimer.Stop(); FadeTipOut(); };
        }

        static DoubleAnimation Ease(double to, double ms) => new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };

        System.Windows.Controls.TextBlock _tipMeasureText;
        Border _tipMeasure;

        /// <summary>Tamanho que a caixinha vai ter com este nome (medido numa cópia fora da tela,
        /// sem depender do nome que está aparecendo agora).</summary>
        Size TipSize(string text)
        {
            if (_tipMeasure == null)
            {
                _tipMeasureText = new System.Windows.Controls.TextBlock { FontSize = _tipText.FontSize, FontFamily = _tipText.FontFamily };
                _tipMeasure = new Border { Padding = _tipBox.Padding, Child = _tipMeasureText };
            }
            _tipMeasureText.Text = text;
            // fora da tela o WPF não refaz a medida sozinho: força, senão volta a largura do nome anterior
            _tipMeasureText.InvalidateMeasure();
            _tipMeasure.InvalidateMeasure();
            _tipMeasure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return _tipMeasure.DesiredSize;
        }

        /// <summary>Posição (DIP, relativa à barra) do canto da caixinha centralizada no ícone.</summary>
        (double x, double y) TipSpot(FrameworkElement target, string text)
        {
            var sz = TipSize(text);
            double cx = target.TranslatePoint(new Point(target.ActualWidth / 2, 0), this).X;
            bool up = S.PositionY > 50;
            return (cx - sz.Width / 2, up ? -TipGap - sz.Height : ActualHeight + TipGap);
        }

        void ShowTipSoon(FrameworkElement target, string text)
        {
            EnsureTip();
            _tipTimer.Stop();
            bool visible = _tip.IsOpen && _tipBox.Opacity > 0.05;
            _tipTarget = target;
            if (!visible)
            {
                // aparece: sobe 4 px e acende
                _tipText.BeginAnimation(OpacityProperty, null); _tipText.Opacity = 1;
                ColorTip();
                _tipText.Text = text;
                var (x, y) = TipSpot(target, text);
                _tip.BeginAnimation(System.Windows.Controls.Primitives.Popup.HorizontalOffsetProperty, null);
                _tip.HorizontalOffset = x; _tip.VerticalOffset = y;
                _tipBox.BeginAnimation(OpacityProperty, null); _tipBox.Opacity = 0;
                _tipMove.Y = S.PositionY > 50 ? 4 : -4;
                _tip.IsOpen = true;
                _tipBox.BeginAnimation(OpacityProperty, Ease(1, 170));
                _tipMove.BeginAnimation(TranslateTransform.YProperty, Ease(0, 200));
                return;
            }
            // troca de ícone: a caixinha desliza até o novo ícone; o nome antigo some antes do novo aparecer
            _tipBox.BeginAnimation(OpacityProperty, Ease(1, 100));
            // posição final já calculada com a largura do nome novo
            var (nx, ny) = TipSpot(target, text);
            _tip.VerticalOffset = ny;
            _tip.BeginAnimation(System.Windows.Controls.Primitives.Popup.HorizontalOffsetProperty, Ease(nx, 140));
            // caixa e nome andam juntos: o nome troca na hora, sem a caixa ficar vazia
            _tipText.BeginAnimation(OpacityProperty, null); _tipText.Opacity = 1;
            _tipText.Text = text;
        }

        void FadeTipOut()
        {
            var a = Ease(0, 140);
            a.Completed += (s, e) => { if (_tipBox.Opacity < 0.05 && !_tipTimer.IsEnabled) _tip.IsOpen = false; };
            _tipBox.BeginAnimation(OpacityProperty, a);
        }

        void HideTip(bool now)
        {
            if (_tip == null) return;
            _tipTimer.Stop();
            if (now)
            {
                _tipBox.BeginAnimation(OpacityProperty, null);
                _tipBox.Opacity = 0;
                _tip.IsOpen = false;
            }
            else _tipTimer.Start();
        }

        /// <summary>Distância (DIP) do topo do atalho até a borda de baixo da barra.</summary>
        double BarBottomIn(FrameworkElement target)
        {
            try { return ActualHeight - target.TranslatePoint(new Point(0, 0), this).Y; } catch { return target.ActualHeight; }
        }

        /// <summary>Distância (DIP) do topo da barra até o topo do atalho.</summary>
        double BarTopIn(FrameworkElement target)
        {
            try { return target.TranslatePoint(new Point(0, 0), this).Y; } catch { return 0; }
        }

        ImageSource GetIcon(string path, int size)
        {
            return IconLoader.Cached(path);
        }

        // ------------------------------------------------------------------ hover

        void HoverIn(Slot s)
        {
            s.Hovered = true;
            if (_st.HoverHighlight) AnimEl(s.Highlight, OpacityProperty, 1, Dur(140));
            double k = K;
            switch (_st.Hover)
            {
                case HoverAnim.Lift:
                    Anim(s.Move, TranslateTransform.YProperty, -(2 + 12 * k), Dur(220), new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut });
                    break;
                case HoverAnim.Zoom:
                    Anim(s.Scale, ScaleTransform.ScaleXProperty, 1 + 0.4 * k, Dur(200));
                    Anim(s.Scale, ScaleTransform.ScaleYProperty, 1 + 0.4 * k, Dur(200));
                    break;
                case HoverAnim.Magnify:
                    StartRendering();
                    break;
                case HoverAnim.Bounce:
                    {
                        double h = -(6 + 14 * k);
                        s.Move.BeginAnimation(TranslateTransform.YProperty, Keys(650 * SpeedFactor, (0.3, h), (0.55, 0), (0.75, h * 0.35), (1, 0)));
                    }
                    break;
                case HoverAnim.Wiggle:
                    {
                        double a = 4 + 10 * k;
                        s.Rot.BeginAnimation(RotateTransform.AngleProperty, Keys(500 * SpeedFactor, (0.15, a), (0.35, -a), (0.55, a * 0.6), (0.75, -a * 0.4), (1, 0)));
                    }
                    break;
                case HoverAnim.Glow:
                    {
                        var fx = new DropShadowEffect { ShadowDepth = 0, Color = Colors.White, BlurRadius = 0, Opacity = 0.95 };
                        s.Img.Effect = fx;
                        Anim(fx, DropShadowEffect.BlurRadiusProperty, 8 + 22 * k, Dur(220));
                        Anim(s.Scale, ScaleTransform.ScaleXProperty, 1 + 0.08 * k, Dur(220));
                        Anim(s.Scale, ScaleTransform.ScaleYProperty, 1 + 0.08 * k, Dur(220));
                    }
                    break;
                case HoverAnim.Pulse:
                    {
                        var a = new DoubleAnimation(1, 1 + 0.15 * k, Dur(480)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
                        s.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                        s.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
                    }
                    break;
                case HoverAnim.Tilt:
                    Anim(s.Move, TranslateTransform.YProperty, -(2 + 6 * k), Dur(160));
                    Anim(s.Scale, ScaleTransform.ScaleXProperty, 1 + 0.06 * k, Dur(160));
                    Anim(s.Scale, ScaleTransform.ScaleYProperty, 1 + 0.06 * k, Dur(160));
                    break;
            }
        }

        void HoverOut(Slot s)
        {
            s.Hovered = false;
            AnimEl(s.Highlight, OpacityProperty, 0, Dur(200));
            var d = Dur(260);
            if (_st.Hover != HoverAnim.Bounce) Anim(s.Move, TranslateTransform.YProperty, 0, d);
            if (_st.Hover != HoverAnim.Magnify)
            {
                Anim(s.Scale, ScaleTransform.ScaleXProperty, 1, d);
                Anim(s.Scale, ScaleTransform.ScaleYProperty, 1, d);
            }
            if (_st.Hover != HoverAnim.Wiggle) Anim(s.Rot, RotateTransform.AngleProperty, 0, d);
            if (s.Img.Effect is DropShadowEffect fx)
            {
                var a = new DoubleAnimation(0, d);
                a.Completed += (o, e) => { if (!s.Hovered) s.Img.Effect = null; };
                fx.BeginAnimation(DropShadowEffect.BlurRadiusProperty, a);
            }
        }

        void TiltMove(Slot s, Point p)
        {
            double rx = (p.X / Math.Max(1, s.Root.ActualWidth)) * 2 - 1;
            Anim(s.Rot, RotateTransform.AngleProperty, rx * (4 + 10 * K), new Duration(TimeSpan.FromMilliseconds(90)));
        }

        void StartRendering()
        {
            if (_rendering) return;
            _rendering = true;
            CompositionTarget.Rendering += OnRender;
        }

        void OnRender(object sender, EventArgs e)
        {
            bool moving = false;
            double k = K;
            double lerp = Math.Clamp(0.12 + 0.3 * (_st.AnimSpeed / 100.0), 0.08, 0.5);
            foreach (var s in _slots)
            {
                double target = 1;
                if (!double.IsNaN(_mouseX) && _st.Hover == HoverAnim.Magnify && s.Root.IsLoaded)
                {
                    var c = s.Root.TranslatePoint(new Point(s.Root.ActualWidth / 2, 0), ItemsHost).X;
                    double range = (_st.IconSize + _st.IconSpacing) * 2.2;
                    double t = Math.Max(0, 1 - Math.Abs(_mouseX - c) / range);
                    t = t * t * (3 - 2 * t);
                    target = 1 + 0.7 * k * t;
                }
                s.MagTarget = target;
                s.Mag += (s.MagTarget - s.Mag) * lerp;
                if (Math.Abs(s.MagTarget - s.Mag) > 0.002) moving = true; else s.Mag = s.MagTarget;
                s.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                s.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                s.Scale.ScaleX = s.Scale.ScaleY = s.Mag;
                s.Move.BeginAnimation(TranslateTransform.YProperty, null);
                s.Move.Y = -(s.Mag - 1) * _st.IconSize * 0.3;
            }
            if (!moving && double.IsNaN(_mouseX))
            {
                CompositionTarget.Rendering -= OnRender;
                _rendering = false;
            }
        }

        // ------------------------------------------------------------------ clique

        void PlayClick(Slot s)
        {
            double f = SpeedFactor;
            switch (_st.Click)
            {
                case ClickAnim.Press:
                    {
                        var a = Keys(260 * f, (0.35, 0.82), (1, 1));
                        s.ClickScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                        s.ClickScale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
                    }
                    break;
                case ClickAnim.Bounce:
                    s.ClickMove.BeginAnimation(TranslateTransform.YProperty, Keys(800 * f, (0.2, -16), (0.4, 0), (0.6, -8), (0.8, 0), (0.9, -2), (1, 0)));
                    break;
                case ClickAnim.Ripple:
                    {
                        double size = _st.IconSize * 1.5;
                        var el = new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)), IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                        var sc = new ScaleTransform(0.1, 0.1); el.RenderTransform = sc;
                        s.Root.Children.Insert(1, el);
                        var d = Dur(450);
                        Anim(sc, ScaleTransform.ScaleXProperty, 1, d);
                        Anim(sc, ScaleTransform.ScaleYProperty, 1, d);
                        var fade = new DoubleAnimation(0, d);
                        fade.Completed += (o, e) => s.Root.Children.Remove(el);
                        el.BeginAnimation(OpacityProperty, fade);
                    }
                    break;
                case ClickAnim.Spin:
                    {
                        var a = new DoubleAnimation(0, 360, Dur(520)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
                        s.ClickRot.BeginAnimation(RotateTransform.AngleProperty, a);
                    }
                    break;
            }
        }

        public void Launch(BarItem item, bool admin)
        {
            try
            {
                bool isShell = item.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
                bool exists = isShell || File.Exists(item.Path) || Directory.Exists(item.Path);
                if (!exists)
                {
                    System.Windows.MessageBox.Show("Não encontrei este atalho:\n" + item.Path + "\n\nEle pode ter sido movido ou desinstalado.", "Lumo", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                    return;
                }
                var psi = new ProcessStartInfo(item.Path) { UseShellExecute = true };
                if (File.Exists(item.Path) && System.IO.Path.GetExtension(item.Path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                    psi.WorkingDirectory = System.IO.Path.GetDirectoryName(item.Path);
                if (admin) psi.Verb = "runas";
                Process.Start(psi);
            }
            catch (System.ComponentModel.Win32Exception) { /* cancelado pelo usuário (UAC) */ }
            catch (Exception ex) { App.Log(ex); }
        }

        // ------------------------------------------------------------------ linhas (rodinha do mouse)

        void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (S.Rows.Count < 2) return;
            if ((DateTime.Now - _lastWheel).TotalMilliseconds < 180) { e.Handled = true; return; }
            _lastWheel = DateTime.Now;
            int dir = e.Delta < 0 ? 1 : -1;
            int n = S.CurrentRow + dir;
            if (n < 0 || n >= S.Rows.Count) return;
            e.Handled = true;
            GoToRow(n, dir);
        }

        public void GoToRow(int n, int dir)
        {
            if (n < 0 || n >= S.Rows.Count) return;
            if (n == S.CurrentRow) { ApplySettings(true); return; }
            if (dir == 0) dir = n > S.CurrentRow ? 1 : -1;
            FolderWindow.Current?.BeginClose();
            S.CurrentRow = n;
            _st = S.EffectiveStyle(n);
            var p = BuildPanel(n);
            SetPanel(p, dir);
            UpdateDots(dir);
            ApplyLook();
            PositionWindow();
            ApplyBackdrop();
            SaveSoon();
        }

        static Geometry ShapeGeometry(DotShape shape)
        {
            // Geometrias numa caixa 0..10, centralizadas
            switch (shape)
            {
                case DotShape.Square: return new RectangleGeometry(new Rect(0, 0, 10, 10));
                case DotShape.RoundedSquare: return new RectangleGeometry(new Rect(0, 0, 10, 10), 2.8, 2.8);
                case DotShape.Diamond: return Geometry.Parse("M5,0 L10,5 L5,10 L0,5 Z");
                case DotShape.Triangle: return Geometry.Parse("M5,0.6 L10,9.4 L0,9.4 Z");
                case DotShape.Hexagon: return Geometry.Parse("M2.5,0.67 L7.5,0.67 L10,5 L7.5,9.33 L2.5,9.33 L0,5 Z");
                case DotShape.Star:
                    {
                        var sb = new System.Text.StringBuilder("M");
                        for (int k = 0; k < 10; k++)
                        {
                            double r = k % 2 == 0 ? 5 : 2.1, ang = -Math.PI / 2 + k * Math.PI / 5;
                            sb.Append(string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.###},{1:0.###} ", 5 + r * Math.Cos(ang), 5.3 + r * Math.Sin(ang)));
                            if (k == 0) sb.Append("L");
                        }
                        sb.Append("Z");
                        return Geometry.Parse(sb.ToString());
                    }
                default: return new EllipseGeometry(new Point(5, 5), 5, 5);
            }
        }

        static FrameworkElement MakeDot(DotShape shape, double size, Brush fill)
        {
            if (shape == DotShape.Pill)
                return new Rectangle { Width = size * 0.6, Height = size * 1.5, RadiusX = size * 0.3, RadiusY = size * 0.3, Fill = fill };
            return new System.Windows.Shapes.Path { Data = ShapeGeometry(shape), Stretch = Stretch.Uniform, Width = size, Height = size, Fill = fill };
        }

        void UpdateDots(int dir)
        {
            Dots.Children.Clear();
            Dots.UseLayoutRounding = false;
            Dots.SnapsToDevicePixels = false;
            if (DotsWidth <= 0) return;
            double h = Math.Max(Dots.ActualHeight, BarSize().Height);
            double sc = DotScaleF;
            double big = 7 * sc, small = 4.5 * sc;
            double cx = DotsWidth / 2.0, cy = h / 2.0;
            double gap = Math.Max(big + 4, Math.Min(Math.Max(14, big + 6), h / 4));
            var col = ParseColor(Theme.DotColor(S.DotColor), Colors.White);
            int cur = S.CurrentRow;
            var dotsGroup = new Canvas();
            for (int i = cur - 1; i <= cur + 1; i++)
            {
                if (i < 0 || i >= S.Rows.Count) continue;
                bool center = i == cur;
                double d = center ? big : small;
                var el = MakeDot(S.DotShape, d, new SolidColorBrush(Color.FromArgb(center ? (byte)0xF0 : (byte)0x80, col.R, col.G, col.B)));
                // centraliza cada forma no mesmo eixo vertical (cx) e na sua posição (cy)
                double w = el.Width, hh = el.Height;
                Canvas.SetLeft(el, cx - w / 2);
                Canvas.SetTop(el, cy + (i - cur) * gap - hh / 2);
                if (center && dir != 0)
                {
                    el.RenderTransformOrigin = new Point(0.5, 0.5);
                    var st = new ScaleTransform(0.65, 0.65); el.RenderTransform = st;
                    Anim(st, ScaleTransform.ScaleXProperty, 1, Dur(260), new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut });
                    Anim(st, ScaleTransform.ScaleYProperty, 1, Dur(260), new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut });
                }
                dotsGroup.Children.Add(el);
            }
            if (dir != 0)
            {
                var t = new TranslateTransform(0, dir * gap); dotsGroup.RenderTransform = t;
                Anim(t, TranslateTransform.YProperty, 0, Dur(260));
            }
            Dots.Children.Add(dotsGroup);
        }

        // ------------------------------------------------------------------ menus

        static ContextMenu NewMenu() => new ContextMenu();

        static MenuItem Mi(string text, SymbolRegular icon, Action click)
        {
            var mi = new MenuItem { Header = text, Icon = new SymbolIcon { Symbol = icon } };
            mi.Click += (s, e) => click();
            return mi;
        }

        void AddCommonMenuItems(ContextMenu cm)
        {
            cm.Items.Add(Mi("Adicionar aplicativo…", SymbolRegular.Add24, () => OpenPicker(-1)));
            cm.Items.Add(Mi("Adicionar divisor", SymbolRegular.DividerTall24, () => AddDivider(-1)));
            cm.Items.Add(Mi("Nova pasta", SymbolRegular.FolderAdd24, () => AddFolder(-1, null)));
            cm.Items.Add(Mi("Nova linha", SymbolRegular.RowTriple24, AddRow));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Configurações", SymbolRegular.Settings24, () => App.Current.OpenSettings()));
        }

        void OnEmptyRightClick(object sender, MouseButtonEventArgs e)
        {
            if (e.Handled) return;
            e.Handled = true;
            var cm = NewMenu();
            cm.Items.Add(Mi("Configurações", SymbolRegular.Settings24, () => App.Current.OpenSettings()));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Adicionar aplicativo…", SymbolRegular.Add24, () => OpenPicker(-1)));
            cm.Items.Add(Mi("Adicionar divisor", SymbolRegular.DividerTall24, () => AddDivider(-1)));
            cm.Items.Add(Mi("Nova pasta", SymbolRegular.FolderAdd24, () => AddFolder(-1, null)));
            cm.Items.Add(Mi("Nova linha", SymbolRegular.RowTriple24, AddRow));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Sair do Lumo", SymbolRegular.Dismiss24, () => App.Current.Quit()));
            cm.IsOpen = true;
        }

        void ShowItemMenu(Slot s)
        {
            var item = s.Item;
            var items = S.Rows[S.CurrentRow].Items;
            int idx = items.IndexOf(item);
            var cm = NewMenu();
            cm.Items.Add(Mi("Abrir", SymbolRegular.Open24, () => Launch(item, false)));
            cm.Items.Add(Mi("Executar como administrador", SymbolRegular.ShieldKeyhole24, () => Launch(item, true)));
            cm.Items.Add(Mi("Abrir local do arquivo", SymbolRegular.FolderOpen24, () => OpenLocation(item)));
            cm.Items.Add(new Separator());
            if (idx > 0) cm.Items.Add(Mi("Mover para a esquerda", SymbolRegular.ArrowLeft24, () => MoveItem(item, idx - 1)));
            if (idx < items.Count - 1) cm.Items.Add(Mi("Mover para a direita", SymbolRegular.ArrowRight24, () => MoveItem(item, idx + 1)));
            cm.Items.Add(Mi("Adicionar divisor depois", SymbolRegular.DividerTall24, () => AddDivider(idx + 1)));
            {
                var fm = new MenuItem { Header = "Colocar em uma pasta", Icon = new SymbolIcon { Symbol = SymbolRegular.Folder24 } };
                fm.Items.Add(Mi("Nova pasta", SymbolRegular.FolderAdd24, () => AddFolder(idx, item)));
                var folders = items.Where(x => x.IsFolder).ToList();
                if (folders.Count > 0) fm.Items.Add(new Separator());
                foreach (var f in folders)
                {
                    var target = f;
                    fm.Items.Add(Mi(FolderName(f), SymbolRegular.Folder24, () => MoveIntoFolder(item, target, -1)));
                }
                cm.Items.Add(fm);
            }
            if (S.Rows.Count > 1)
            {
                var mv = new MenuItem { Header = "Mover para outra linha", Icon = new SymbolIcon { Symbol = SymbolRegular.ArrowRight24 } };
                for (int i = 0; i < S.Rows.Count; i++)
                {
                    if (i == S.CurrentRow) continue;
                    int target = i;
                    var name = string.IsNullOrWhiteSpace(S.Rows[i].Name) ? "Linha " + (i + 1) : S.Rows[i].Name;
                    var sub = new MenuItem { Header = name };
                    sub.Click += (o, e) => MoveToRow(item, target);
                    mv.Items.Add(sub);
                }
                cm.Items.Add(mv);
            }
            cm.Items.Add(Mi("Remover da barra", SymbolRegular.Delete24, () => RemoveItem(item)));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Configurações", SymbolRegular.Settings24, () => App.Current.OpenSettings()));
            cm.IsOpen = true;
        }

        public static void OpenLocation(BarItem item)
        {
            try
            {
                string target = item.Path;
                if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) { Process.Start("explorer.exe", "shell:AppsFolder"); return; }
                if (System.IO.Path.GetExtension(target).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    var resolved = ShortcutResolver.Resolve(target);
                    if (!string.IsNullOrEmpty(resolved) && (File.Exists(resolved) || Directory.Exists(resolved))) target = resolved;
                }
                Process.Start("explorer.exe", "/select,\"" + target + "\"");
            }
            catch (Exception ex) { App.Log(ex); }
        }

        void OpenPicker(int index)
        {
            var w = new AppPickerWindow();
            if (w.ShowDialog() == true && w.SelectedPaths.Count > 0)
                AddPaths(w.SelectedPaths, index);
        }

        // ------------------------------------------------------------------ edição de itens

        List<BarItem> CurItems => S.Rows[S.CurrentRow].Items;

        public static string ImportPath(string path)
        {
            try
            {
                var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if ((ext == ".lnk" || ext == ".url") && File.Exists(path) && !path.StartsWith(Store.ShortcutsDir, StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(Store.ShortcutsDir);
                    var name = System.IO.Path.GetFileNameWithoutExtension(path);
                    var dest = System.IO.Path.Combine(Store.ShortcutsDir, name + ext);
                    int n = 2;
                    while (File.Exists(dest)) dest = System.IO.Path.Combine(Store.ShortcutsDir, name + " (" + n++ + ")" + ext);
                    File.Copy(path, dest);
                    return dest;
                }
            }
            catch (Exception ex) { App.Log(ex); }
            return path;
        }

        public void AddPaths(IEnumerable<string> paths, int index)
        {
            var list = CurItems;
            if (index < 0 || index > list.Count) index = list.Count;
            foreach (var p in paths)
            {
                var imported = ImportPath(p);
                list.Insert(index++, new BarItem { Kind = ItemKind.App, Path = imported, Name = AppPickerWindow.KnownName(p) ?? IconLoader.DisplayName(p) });
            }
            Changed();
        }

        public void AddDivider(int index)
        {
            var list = CurItems;
            if (index < 0 || index > list.Count) index = list.Count;
            list.Insert(index, new BarItem { Kind = ItemKind.Divider });
            Changed();
        }

        public void AddRow()
        {
            S.Rows.Add(new BarRow { Name = "Linha " + (S.Rows.Count + 1) });
            Changed();
            GoToRow(S.Rows.Count - 1, 1);
        }

        void RemoveItem(BarItem item)
        {
            S.ParentList(item)?.Remove(item);
            DeleteImportedIfUnused(item);
            if (item.IsFolder && item.Children != null) foreach (var c in item.Children.ToList()) { item.Children.Remove(c); DeleteImportedIfUnused(c); }
            Changed();
        }

        public static void DeleteImportedIfUnused(BarItem item)
        {
            try
            {
                if (item.Kind != ItemKind.App || !item.Path.StartsWith(Store.ShortcutsDir, StringComparison.OrdinalIgnoreCase)) return;
                bool used = S.AllItems().Any(i => i != item && i.Kind == ItemKind.App && string.Equals(i.Path, item.Path, StringComparison.OrdinalIgnoreCase));
                if (!used && File.Exists(item.Path)) File.Delete(item.Path);
            }
            catch { }
        }

        void MoveItem(BarItem item, int newIndex)
        {
            var list = CurItems;
            list.Remove(item);
            newIndex = Math.Clamp(newIndex, 0, list.Count);
            list.Insert(newIndex, item);
            Changed();
        }

        void MoveToRow(BarItem item, int row)
        {
            CurItems.Remove(item);
            S.Rows[row].Items.Add(item);
            Changed();
        }

        public void Changed()
        {
            ApplySettings(true);
            FolderWindow.Current?.Refresh();
            SaveSoon();
            SettingsWindow.NotifyExternalChange();
        }

        // ------------------------------------------------------------------ arrastar e soltar

        int DropIndex(DragEventArgs e, out double markerX)
        {
            var pos = e.GetPosition(ItemsHost);
            markerX = 0;
            if (_panel == null || _panel.Children.Count == 0)
            {
                markerX = ItemsHost.ActualWidth / 2;
                return 0;
            }
            int i = 0;
            foreach (FrameworkElement child in _panel.Children)
            {
                var left = child.TranslatePoint(new Point(0, 0), ItemsHost).X;
                if (pos.X < left + child.ActualWidth / 2) { markerX = left; return i; }
                i++;
            }
            var last = (FrameworkElement)_panel.Children[_panel.Children.Count - 1];
            markerX = last.TranslatePoint(new Point(last.ActualWidth, 0), ItemsHost).X;
            return _panel.Children.Count;
        }

        Slot _dropFolder;

        /// <summary>A pasta da barra que está embaixo do mouse (só no miolo do ícone), se o item arrastado pode entrar nela.</summary>
        Slot FolderUnder(DragEventArgs e)
        {
            if (e.Data.GetDataPresent(InternalFormat))
            {
                var dragged = S.AllItems().FirstOrDefault(x => x.Id == e.Data.GetData(InternalFormat) as string);
                if (dragged == null || dragged.Kind != ItemKind.App) return null;
            }
            foreach (var s in _slots)
            {
                if (!s.Item.IsFolder || !s.IconHost.IsLoaded) continue;
                var p = e.GetPosition(s.IconHost);
                double w = s.IconHost.ActualWidth, h = s.IconHost.ActualHeight;
                if (p.X >= w * 0.1 && p.X <= w * 0.9 && p.Y >= -h * 0.3 && p.Y <= h * 1.3) return s;
            }
            return null;
        }

        void SetDropFolder(Slot s)
        {
            if (_dropFolder == s) return;
            if (_dropFolder != null && !_dropFolder.Hovered) AnimEl(_dropFolder.Highlight, OpacityProperty, 0, Dur(150));
            _dropFolder = s;
            if (s != null) AnimEl(s.Highlight, OpacityProperty, 1, Dur(120));
        }

        void OnDragOver(object sender, DragEventArgs e)
        {
            bool internalDrag = e.Data.GetDataPresent(InternalFormat);
            if (!internalDrag && !e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
            e.Effects = internalDrag ? DragDropEffects.Move : DragDropEffects.Copy;
            var folder = FolderUnder(e);
            SetDropFolder(folder);
            if (folder != null) { DropMarker.Visibility = Visibility.Collapsed; e.Handled = true; return; }
            DropIndex(e, out double x);
            DropMarker.Height = Math.Max(16, _st.IconSize * 0.8);
            DropMarker.Margin = new Thickness(Math.Max(0, x - 1.5), 0, 0, 0);
            DropMarker.Visibility = Visibility.Visible;
            e.Handled = true;
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            DropMarker.Visibility = Visibility.Collapsed;
            var folder = FolderUnder(e);
            SetDropFolder(null);
            if (folder != null)
            {
                if (e.Data.GetDataPresent(InternalFormat))
                {
                    var dragged = S.AllItems().FirstOrDefault(x => x.Id == e.Data.GetData(InternalFormat) as string);
                    if (dragged != null && dragged != folder.Item) MoveIntoFolder(dragged, folder.Item, -1);
                }
                else if (e.Data.GetData(DataFormats.FileDrop) is string[] dropped && dropped.Length > 0)
                    AddPathsToFolder(folder.Item, dropped, -1);
                e.Handled = true;
                return;
            }
            int index = DropIndex(e, out _);
            if (e.Data.GetDataPresent(InternalFormat))
            {
                var id = e.Data.GetData(InternalFormat) as string;
                var item = S.AllItems().FirstOrDefault(x => x.Id == id);
                if (item != null)
                {
                    var from = S.ParentList(item);
                    if (from == CurItems)
                    {
                        int old = CurItems.IndexOf(item);
                        if (index > old) index--;
                        MoveItem(item, index);
                    }
                    else if (from != null)
                    {
                        // veio de dentro de uma pasta
                        from.Remove(item);
                        CurItems.Insert(Math.Clamp(index, 0, CurItems.Count), item);
                        Changed();
                    }
                }
            }
            else if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                AddPaths(files, index);
            }
            e.Handled = true;
        }
    }

}

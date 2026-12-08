using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;
using MenuItem = System.Windows.Controls.MenuItem;

namespace Lumo
{
    /// <summary>
    /// Painel que abre ao clicar numa pasta da barra. Sai de dentro do ícone da pasta e cresce
    /// até o tamanho final, abaixo da barra (ou acima, se não couber embaixo).
    /// </summary>
    public class FolderWindow : Window
    {
        public static FolderWindow Current { get; private set; }
        public static string LastClosedId;
        public static DateTime LastClosedAt;

        public BarItem Folder { get; }
        static AppSettings S => App.Settings;

        const double Pad = 12, CellW = 84, CellH = 88, HeaderH = 38, Gap = 8, IconSize = 40, MinWidth2 = 2 * CellW + 2 * Pad;
        const double OpenMs = 230, CloseMs = 150;

        IntPtr _hwnd;
        readonly Border _tint, _outline;
        Image _bgImage;
        Canvas _bgHost;
        Rect _band;   // área da tela fotografada (pixels)
        readonly Grid _content;
        readonly Grid _panel;
        readonly ScaleTransform _ps = new ScaleTransform();
        readonly TranslateTransform _pt = new TranslateTransform();
        Rect _win;            // janela (pixels): pasta + painel
        double _sc = 1;
        readonly WrapPanel _grid;
        readonly ScrollViewer _scroll;
        readonly TextBox _title;
        readonly Border _titleBg;
        int _cols;
        Rect _from, _to;      // pixels
        bool _closing, _animating, _shown;
        readonly Stopwatch _clock = new Stopwatch();
        bool _opening;
        Action _done;
        readonly bool _renameOnOpen;

        public static void Open(BarItem folder, bool rename = false)
        {
            if (folder == null || App.Bar == null) return;
            if (Current != null)
            {
                if (Current.Folder == folder && !Current._closing) { if (rename) Current.StartRename(); return; }
                Current.CloseNow();
            }
            var a = App.Bar.AnchorFor(folder);
            if (a == null) return;
            var w = new FolderWindow(folder, rename);
            Current = w;
            w.Start(a);
        }

        FolderWindow(BarItem folder, bool rename)
        {
            Folder = folder;
            _renameOnOpen = rename;
            WindowStyle = WindowStyle.None;
            // Sem o desfoque do Windows (ele pinta de preto o que fica fora do painel durante a animação).
            // O vidro desfocado é feito pelo próprio Lumo: uma foto do fundo, desfocada, sob a cor da pasta.
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            ShowActivated = true;
            Left = -6000; Top = -6000; Width = 10; Height = 10;
            AllowDrop = true;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            Foreground = Brushes.White;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            Title = BarWindow.FolderName(folder);

            var root = new Grid { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
            _tint = new Border { CornerRadius = new CornerRadius(8) };
            _outline = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), IsHitTestVisible = false };

            _content = new Grid { Opacity = 0 };
            _content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderH) });
            _content.RowDefinitions.Add(new RowDefinition());

            _title = new TextBox
            {
                Style = new Style(typeof(TextBox)),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = Brushes.White, CaretBrush = Brushes.White,
                FontSize = 14, FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(6, 0, 6, 0), MaxLength = 40,
                Text = BarWindow.FolderName(folder), IsReadOnly = true, Focusable = false
            };
            _titleBg = new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(Pad, 8, Pad, 2), Child = _title, Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent };
            // o nome só é editável pelo "Renomear" do botão direito
            _title.IsHitTestVisible = false;
            _title.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { EndRename(true); e.Handled = true; }
                else if (e.Key == Key.Escape) { EndRename(false); e.Handled = true; }
            };
            _title.LostKeyboardFocus += (s, e) => EndRename(true);
            _content.Children.Add(_titleBg);

            _grid = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent };
            _scroll = new ScrollViewer
            {
                Content = _grid,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                CanContentScroll = false, Focusable = false,
                Margin = new Thickness(Pad, 2, Pad - 4, Pad),
                Padding = new Thickness(0, 0, 4, 0)
            };
            Grid.SetRow(_scroll, 1);
            _content.Children.Add(_scroll);

            // O painel tem tamanho fixo; a animação só mexe na transformação e no recorte da janela
            // (nada de redimensionar a janela a cada quadro, que é o que travava).
            _panel = new Grid { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, RenderTransformOrigin = new Point(0, 0) };
            var tg = new TransformGroup(); tg.Children.Add(_ps); tg.Children.Add(_pt);
            _panel.RenderTransform = tg;
            _bgImage = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(_bgImage, BitmapScalingMode.HighQuality);
            _bgHost = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            _bgHost.Children.Add(_bgImage);
            _panel.Children.Add(_bgHost);
            _panel.Children.Add(_tint);
            _panel.Children.Add(_content);
            _panel.Children.Add(_outline);
            root.Children.Add(_panel);
            Content = root;

            Deactivated += (s, e) => { if (!_dragging) BeginClose(); };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && _title.IsReadOnly) { e.Handled = true; BeginClose(); } };
            DragOver += OnDragOver;
            DragEnter += OnDragOver;
            Drop += OnDrop;
            SourceInitialized += (s, e) => OnSourceReady();
        }

        void OnSourceReady()
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex |= Native.WS_EX_TOOLWINDOW; ex &= ~Native.WS_EX_APPWINDOW;
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
            int v = 1;
            Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, 4);
            v = Native.DWMWCP_DONOTROUND; // os cantos vêm do recorte da janela
            Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref v, 4);
            v = Native.DWMWA_COLOR_NONE;
            Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_BORDER_COLOR, ref v, 4);
        }

        // ------------------------------------------------------------------ cores

        void ApplyColors()
        {
            var c = BarWindow.ParseColor(Folder.FolderColor ?? FolderColors.Default, Colors.White);
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
            double mix = lum > 0.8 ? 0.10 : lum < 0.25 ? 0.5 : 0.24;
            byte R(byte a, byte b) => (byte)Math.Round(a + (b - a) * mix);
            var baseC = BarWindow.ParseColor(S.EffectiveStyle(S.CurrentRow).BackgroundColor, Color.FromRgb(0x20, 0x20, 0x20));
            _tintColor = Color.FromRgb(R(baseC.R, c.R), R(baseC.G, c.G), R(baseC.B, c.B));
            UpdateTint();
        }

        Color _tintColor = Color.FromRgb(0x1E, 0x1E, 0x1E);

        void UpdateTint()
        {
            // mesma transparência da barra, com um mínimo para o texto continuar legível
            var st = S.EffectiveStyle(S.CurrentRow);
            double t = Math.Clamp(st.Transparency, 0, 100) / 100.0;
            byte a = (byte)Math.Clamp(Math.Round(255 * Math.Pow(1 - t, 2.2)), 0x70, 0xD0);
            _tint.Background = new SolidColorBrush(Color.FromArgb(a, _tintColor.R, _tintColor.G, _tintColor.B));
        }


        // ------------------------------------------------------------------ conteúdo e tamanho

        List<BarItem> Apps => (Folder.Children ?? new List<BarItem>()).Where(x => x.Kind == ItemKind.App).ToList();

        /// <summary>Monta a grade e devolve o tamanho final em DIP.</summary>
        Size BuildContent(int maxVisibleRows)
        {
            ApplyColors();
            if (_title.IsReadOnly) _title.Text = BarWindow.FolderName(Folder);
            Title = BarWindow.FolderName(Folder);
            _grid.Children.Clear();
            var apps = Apps;
            int cells = Math.Max(1, apps.Count);
            _cols = Math.Min(cells, S.ColsFor(Folder));
            int rows = (int)Math.Ceiling(cells / (double)_cols);
            int vis = Math.Max(1, Math.Min(rows, Math.Min(S.RowsFor(Folder), maxVisibleRows)));
            bool scrolls = rows > vis;

            if (apps.Count == 0) _grid.Children.Add(AddCell());
            else foreach (var a in apps) _grid.Children.Add(AppCell(a));

            _grid.Width = _cols * CellW;
            double w = Math.Max(MinWidth2, _cols * CellW + Pad * 2 + (scrolls ? 6 : 0));
            double h = HeaderH + 2 + vis * CellH + Pad;
            _content.Width = w; _content.Height = h;
            _scroll.ScrollToTop();
            return new Size(w, h);
        }

        static readonly Color HoverColor = Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF);

        Border Cell(UIElement icon, string label)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(icon);
            sp.Children.Add(new TextBlock
            {
                Text = label, FontSize = 11.5, Opacity = 0.92, TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = TextAlignment.Center, MaxWidth = CellW - 12, Margin = new Thickness(0, 7, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            var b = new Border
            {
                Width = CellW - 4, Height = CellH - 4, Margin = new Thickness(2), CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent,
                Child = sp, Cursor = Cursors.Hand
            };
            // destaque com transição curta e suave
            var bg = new SolidColorBrush(HoverColor) { Opacity = 0 };
            b.Background = bg;
            b.MouseEnter += (s, e) => bg.BeginAnimation(Brush.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(120)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
            b.MouseLeave += (s, e) => bg.BeginAnimation(Brush.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
            return b;
        }

        Border AddCell()
        {
            var plus = new Border
            {
                Width = IconSize, Height = IconSize, CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)),
                Background = new SolidColorBrush(Color.FromArgb(0x10, 255, 255, 255)),
                Child = new SymbolIcon { Symbol = SymbolRegular.Add24, FontSize = 20, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            var cell = Cell(plus, "Adicionar");
            cell.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                var f = Folder;
                CloseNow();
                App.Bar?.PickAppsForFolder(f);
            };
            return cell;
        }

        bool _dragging;

        Border AppCell(BarItem item)
        {
            FrameworkElement icon;
            var src = IconLoader.Cached(item.Path);
            if (src != null)
            {
                var img = new Image { Source = src, Width = IconSize, Height = IconSize, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                icon = img;
            }
            else
            {
                icon = new Border
                {
                    Width = IconSize, Height = IconSize, CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)),
                    Child = new TextBlock { Text = string.IsNullOrEmpty(item.Name) ? "?" : item.Name.Substring(0, 1).ToUpper(), FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                };
            }
            var name = string.IsNullOrWhiteSpace(item.Name) ? IconLoader.DisplayName(item.Path) : item.Name;
            var cell = Cell(icon, name);
            cell.Tag = item;

            Point down = new Point(); bool pressed = false;
            cell.MouseLeftButtonDown += (s, e) => { pressed = true; down = e.GetPosition(this); e.Handled = true; };
            cell.MouseLeave += (s, e) => pressed = false;
            cell.MouseMove += (s, e) =>
            {
                if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
                var p = e.GetPosition(this);
                if (Math.Abs(p.X - down.X) < 6 && Math.Abs(p.Y - down.Y) < 6) return;
                pressed = false;
                _dragging = true;
                cell.Opacity = 0.4;
                try { DragDrop.DoDragDrop(cell, new DataObject(BarWindow.InternalFormat, item.Id), DragDropEffects.Move); } catch { }
                cell.Opacity = 1;
                _dragging = false;
                if (!IsActive && !_closing) BeginClose();
            };
            cell.MouseLeftButtonUp += (s, e) =>
            {
                if (!pressed) return;
                pressed = false; e.Handled = true;
                App.Bar?.Launch(item, false);
                BeginClose();
            };
            cell.MouseRightButtonUp += (s, e) => { e.Handled = true; ShowItemMenu(item); };
            return cell;
        }

        static MenuItem Mi(string text, SymbolRegular icon, Action click)
        {
            var mi = new MenuItem { Header = text, Icon = new SymbolIcon { Symbol = icon } };
            mi.Click += (s, e) => click();
            return mi;
        }

        void ShowItemMenu(BarItem item)
        {
            var cm = new ContextMenu();
            cm.Items.Add(Mi("Abrir", SymbolRegular.Open24, () => { App.Bar?.Launch(item, false); BeginClose(); }));
            cm.Items.Add(Mi("Executar como administrador", SymbolRegular.ShieldKeyhole24, () => { BeginClose(); App.Bar?.Launch(item, true); }));
            cm.Items.Add(Mi("Abrir local do arquivo", SymbolRegular.FolderOpen24, () => { BeginClose(); BarWindow.OpenLocation(item); }));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Tirar da pasta", SymbolRegular.FolderArrowUp24, () => App.Bar?.TakeOutOfFolder(item, Folder)));
            cm.Items.Add(Mi("Remover", SymbolRegular.Delete24, () =>
            {
                Folder.Children?.Remove(item);
                BarWindow.DeleteImportedIfUnused(item);
                App.Bar?.Changed();
            }));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Adicionar aplicativos…", SymbolRegular.Add24, () => { var f = Folder; CloseNow(); App.Bar?.PickAppsForFolder(f); }));
            cm.Items.Add(Mi("Renomear pasta", SymbolRegular.Rename24, StartRename));
            cm.Items.Add(BarWindow.FolderColorMenu(Folder));
            cm.Items.Add(BarWindow.FolderSizeMenu(Folder));
            cm.IsOpen = true;
        }

        // ------------------------------------------------------------------ renomear

        string _nameBefore;

        public void StartRename()
        {
            if (!_title.IsReadOnly) return;
            _nameBefore = _title.Text;
            _title.IsReadOnly = false; _title.Focusable = true; _title.IsHitTestVisible = true;
            _titleBg.Background = new SolidColorBrush(Color.FromArgb(0x1E, 255, 255, 255));
            _titleBg.BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, 0x4C, 0xC2, 0xFF));
            _title.Focus(); Keyboard.Focus(_title);
            _title.SelectAll();
        }

        void EndRename(bool save)
        {
            if (_title.IsReadOnly) return;
            _title.IsReadOnly = true;
            _titleBg.Background = Brushes.Transparent;
            _titleBg.BorderBrush = Brushes.Transparent;
            var t = _title.Text.Trim();
            if (save && t.Length > 0 && t != _nameBefore)
            {
                Folder.Name = t;
                App.Bar?.Changed();
            }
            else _title.Text = BarWindow.FolderName(Folder);
            _title.Focusable = false; _title.IsHitTestVisible = false;
            Keyboard.ClearFocus();
            Focus();
        }

        // ------------------------------------------------------------------ posição

        /// <summary>Calcula o retângulo final (pixels): centralizado na pasta, embaixo da barra
        /// ou em cima dela, sem sair da tela.</summary>
        Rect Place(BarWindow.FolderAnchor a)
        {
            double sc = a.Scale <= 0 ? 1 : a.Scale;
            var size = BuildContent(AppSettings.MaxFolderRows);
            double gap = Gap * sc;
            var wa = a.WorkArea;
            double below = wa.Bottom - (a.Bar.Bottom + gap);
            double above = (a.Bar.Top - gap) - wa.Top;
            double h = size.Height * sc;
            bool down;
            if (h <= below) down = true;
            else if (h <= above) down = false;
            else
            {
                // não cabe inteira em nenhum dos lados: usa o lado com mais espaço e rola
                down = below >= above;
                double room = (down ? below : above) / sc;
                int fit = (int)Math.Floor((room - HeaderH - 2 - Pad) / CellH);
                size = BuildContent(Math.Max(1, fit));
                h = size.Height * sc;
            }
            double w = size.Width * sc;

            double cx = a.Tile.Left + a.Tile.Width / 2;
            double x = cx - w / 2;
            // perto da borda: a lateral da pasta vira a parede
            if (x < wa.Left) x = a.Tile.Left;
            else if (x + w > wa.Right) x = a.Tile.Right - w;
            x = Math.Max(wa.Left, Math.Min(x, wa.Right - w));
            double y = down ? a.Bar.Bottom + gap : a.Bar.Top - gap - h;
            y = Math.Max(wa.Top, Math.Min(y, wa.Bottom - h));
            return new Rect(Math.Round(x), Math.Round(y), Math.Round(w), Math.Round(h));
        }

        /// <summary>A janela fica sempre do tamanho final do painel; durante a animação ela é recortada.</summary>
        void LayoutWindow()
        {
            _win = _to;
            SetRect(_win);
            _panel.Width = _content.Width; _panel.Height = _content.Height;
            _panel.Margin = new Thickness(0);
            _panel.Clip = new RectangleGeometry(new Rect(0, 0, _content.Width, _content.Height), 8, 8);
            _bgHost.Width = _content.Width; _bgHost.Height = _content.Height;
            if (!_band.IsEmpty)
            {
                Canvas.SetLeft(_bgImage, (_band.X - _to.X) / _sc);
                Canvas.SetTop(_bgImage, (_band.Y - _to.Y) / _sc);
                _bgImage.Width = _band.Width / _sc; _bgImage.Height = _band.Height / _sc;
            }
        }

        /// <summary>Desenha o painel ocupando o retângulo r (pixels) e recorta a janela nele.
        /// A parte que cairia fora da janela (em cima da barra) simplesmente não aparece.</summary>
        void Frame(Rect r)
        {
            _ps.ScaleX = Math.Max(0.01, r.Width / _to.Width);
            _ps.ScaleY = Math.Max(0.01, r.Height / _to.Height);
            _pt.X = (r.X - _to.X) / _sc;
            _pt.Y = (r.Y - _to.Y) / _sc;
        }

        /// <summary>Painel parado no tamanho final: sem recorte, cantos do próprio Windows 11.</summary>
        void FrameFinal()
        {
            _ps.ScaleX = _ps.ScaleY = 1;
            _pt.X = _pt.Y = 0;
        }

        /// <summary>Fotografa a faixa da tela onde a pasta abre e desfoca (vidro fosco feito pelo Lumo).</summary>
        void CaptureBackdrop(BarWindow.FolderAnchor a)
        {
            try
            {
                var wa = a.WorkArea;
                double maxH = (HeaderH + 2 + AppSettings.MaxFolderRows * CellH + Pad) * _sc + 2;
                bool down = _to.Top >= a.Bar.Bottom;
                double top = down ? _to.Top : Math.Max(wa.Top, _to.Bottom - maxH);
                double bottom = down ? Math.Min(wa.Bottom, _to.Top + maxH) : _to.Bottom;
                var band = new Rect(wa.Left, top, wa.Width, Math.Max(1, bottom - top));
                int w = (int)band.Width, h = (int)band.Height;
                if (w < 2 || h < 2) return;
                using var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                    g.CopyFromScreen((int)band.X, (int)band.Y, 0, 0, new System.Drawing.Size(w, h));
                var hbm = bmp.GetHbitmap();
                BitmapSource src;
                try { src = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
                finally { DeleteObject(hbm); }
                // reduz bastante e desfoca: fica leve e com cara de acrílico
                const double k = 0.125;
                var small = new TransformedBitmap(src, new ScaleTransform(k, k));
                int sw = small.PixelWidth, sh = small.PixelHeight, pad = 8;
                var dv = new DrawingVisual { Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 6, KernelType = System.Windows.Media.Effects.KernelType.Gaussian } };
                using (var dc = dv.RenderOpen())
                {
                    // bordas repetidas para o desfoque não escurecer os cantos
                    dc.DrawImage(small, new Rect(-pad, -pad, sw + pad * 2, sh + pad * 2));
                    dc.DrawImage(small, new Rect(0, 0, sw, sh));
                }
                var rtb = new RenderTargetBitmap(sw, sh, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();
                _bgImage.Source = rtb;
                _band = band;
            }
            catch (Exception ex) { App.Log(ex); _band = Rect.Empty; }
        }

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr h);

        void SetRect(Rect r)
        {
            if (_hwnd == IntPtr.Zero) return;
            Native.SetWindowPos(_hwnd, IntPtr.Zero, (int)Math.Round(r.X), (int)Math.Round(r.Y), Math.Max(1, (int)Math.Round(r.Width)), Math.Max(1, (int)Math.Round(r.Height)), Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        // ------------------------------------------------------------------ abrir / fechar

        void Start(BarWindow.FolderAnchor a)
        {
            _from = a.Tile;
            _sc = a.Scale <= 0 ? 1 : a.Scale;
            _tint.Opacity = 0; _outline.Opacity = 0; _bgHost.Opacity = 0;
            _to = Place(a);
            CaptureBackdrop(a);            // antes de a janela aparecer
            Show();
            LayoutWindow();
            Frame(_from);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_closing) return;
                _shown = true;
                _tint.Opacity = 1; _outline.Opacity = 1; _bgHost.Opacity = 1;
                Activate();
                Animate(true, () => { FrameFinal(); if (_renameOnOpen) StartRename(); });
            }), DispatcherPriority.Render);
        }

        /// <summary>Atualiza depois de uma mudança (apps, cor, tamanho), sem animar.</summary>
        public void Refresh()
        {
            if (_closing) return;
            if (!S.AllItems().Contains(Folder)) { CloseNow(); return; }
            var a = App.Bar?.AnchorFor(Folder);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_closing) return;
                a = App.Bar?.AnchorFor(Folder) ?? a;
                if (a == null) { CloseNow(); return; }
                double off = _scroll.VerticalOffset;
                _from = a.Tile;
                _to = Place(a);
                _scroll.ScrollToVerticalOffset(off);
                _sc = a.Scale <= 0 ? 1 : a.Scale;
                LayoutWindow();
                if (!_animating) { FrameFinal(); _content.Opacity = 1; }
            }), DispatcherPriority.ApplicationIdle);
        }

        public void BeginClose()
        {
            if (_closing) return;
            _closing = true;
            LastClosedId = Folder.Id; LastClosedAt = DateTime.Now;
            if (!_shown) { CloseNow(); return; }
            var a = App.Bar?.AnchorFor(Folder);
            if (a != null && a.Tile.Width > 0) _from = a.Tile;
            Animate(false, CloseNow);
        }

        public void CloseNow()
        {
            _closing = true;
            StopAnim();
            if (Current == this) Current = null;
            LastClosedId = Folder.Id; LastClosedAt = DateTime.Now;
            try { Close(); } catch { }
        }

        void Animate(bool open, Action done)
        {
            _opening = open;
            _done = done;
            _clock.Restart();
            if (!_animating)
            {
                _animating = true;
                CompositionTarget.Rendering += OnFrame;
            }
        }

        void StopAnim()
        {
            if (!_animating) return;
            _animating = false;
            CompositionTarget.Rendering -= OnFrame;
        }

        static double Lerp(double a, double b, double t) => a + (b - a) * t;

        void OnFrame(object sender, EventArgs e)
        {
            double dur = _opening ? OpenMs : CloseMs;
            double t = Math.Min(1, _clock.Elapsed.TotalMilliseconds / dur);
            // abrir: desacelera no fim (como os painéis do Windows 11); fechar: acelera para dentro da pasta
            double k = _opening ? 1 - Math.Pow(1 - t, 4) : 1 - (t * t * (3 - 2 * t));
            var r = new Rect(Lerp(_from.X, _to.X, k), Lerp(_from.Y, _to.Y, k), Lerp(_from.Width, _to.Width, k), Lerp(_from.Height, _to.Height, k));
            Frame(r);
            _content.Opacity = _opening ? Math.Clamp((t - 0.15) / 0.55, 0, 1) : Math.Clamp(1 - t / 0.55, 0, 1);
            if (t >= 1)
            {
                StopAnim();
                var d = _done; _done = null;
                d?.Invoke();
            }
        }

        // ------------------------------------------------------------------ arrastar e soltar

        int IndexAt(DragEventArgs e)
        {
            var p = e.GetPosition(_grid);
            int n = Apps.Count;
            if (_cols <= 0) return n;
            int row = Math.Max(0, (int)(p.Y / CellH));
            int col = Math.Clamp((int)Math.Round(p.X / CellW), 0, _cols);
            return Math.Clamp(row * _cols + col, 0, n);
        }

        void OnDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(BarWindow.InternalFormat))
            {
                var it = S.AllItems().FirstOrDefault(x => x.Id == e.Data.GetData(BarWindow.InternalFormat) as string);
                e.Effects = it != null && it.Kind == ItemKind.App ? DragDropEffects.Move : DragDropEffects.None;
            }
            else e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            int index = IndexAt(e);
            if (e.Data.GetDataPresent(BarWindow.InternalFormat))
            {
                var it = S.AllItems().FirstOrDefault(x => x.Id == e.Data.GetData(BarWindow.InternalFormat) as string);
                if (it != null) App.Bar?.MoveIntoFolder(it, Folder, index);
            }
            else if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                App.Bar?.AddPathsToFolder(Folder, files, index);
        }

        protected override void OnClosed(EventArgs e)
        {
            StopAnim();
            if (Current == this) Current = null;
            base.OnClosed(e);
        }
    }
}

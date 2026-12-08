using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using MenuItem = System.Windows.Controls.MenuItem;
using Image = System.Windows.Controls.Image;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Lumo
{
    // Pastas de aplicativos na barra
    public partial class BarWindow
    {
        public static string FolderName(BarItem f) => string.IsNullOrWhiteSpace(f.Name) ? "Pasta" : f.Name;

        public static Brush FolderFill(string hex)
        {
            var c = ParseColor(hex ?? FolderColors.Default, Colors.White);
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
            byte a = lum > 0.8 ? (byte)0x30 : lum < 0.25 ? (byte)0xA0 : (byte)0x78;
            return new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
        }

        /// <summary>Miniatura da pasta: até 4 ícones em 2x2; com 5 ou mais, 3 ícones e "+N".</summary>
        FrameworkElement BuildFolderTile(BarItem f, double size)
        {
            var tile = new Border
            {
                Width = size, Height = size,
                CornerRadius = new CornerRadius(size * 0.24),
                Background = FolderFill(f.FolderColor),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x3A, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true
            };
            var apps = (f.Children ?? new List<BarItem>()).Where(x => x.Kind == ItemKind.App).ToList();
            if (apps.Count == 0)
            {
                tile.Child = new SymbolIcon { Symbol = SymbolRegular.Folder24, FontSize = size * 0.46, Opacity = 0.85, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                return tile;
            }

            double pad = Math.Max(2, size * 0.15), gap = Math.Max(1, size * 0.08);
            double cell = Math.Max(4, (size - 2 - pad * 2 - gap) / 2);
            bool plus = apps.Count > 4 && cell >= 9;
            int shown = plus ? 3 : Math.Min(4, apps.Count);

            var g = new Grid { Margin = new Thickness(pad), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
            g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(gap) }); g.RowDefinitions.Add(new RowDefinition());
            int iconPx = (int)Math.Max(16, Math.Ceiling(cell * Math.Max(1, _scale)));
            for (int i = 0; i < shown; i++)
            {
                var src = GetIcon(apps[i].Path, iconPx);
                FrameworkElement el;
                if (src != null)
                {
                    var img = new Image { Source = src, Stretch = Stretch.Uniform, Width = cell, Height = cell };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    el = img;
                }
                else
                {
                    var n = string.IsNullOrEmpty(apps[i].Name) ? "?" : apps[i].Name.Substring(0, 1).ToUpper();
                    el = new Border { Width = cell, Height = cell, CornerRadius = new CornerRadius(cell * 0.22), Background = new SolidColorBrush(Color.FromArgb(0x55, 255, 255, 255)), Child = new TextBlock { Text = n, FontSize = Math.Max(6, cell * 0.5), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                }
                Grid.SetColumn(el, (i % 2) * 2); Grid.SetRow(el, (i / 2) * 2);
                g.Children.Add(el);
            }
            if (plus)
            {
                var more = new Border
                {
                    Width = cell, Height = cell, CornerRadius = new CornerRadius(cell * 0.3),
                    Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
                    Child = new TextBlock
                    {
                        Text = "+" + (apps.Count - 3), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold,
                        FontSize = Math.Max(5, cell * (apps.Count - 3 >= 10 ? 0.42 : 0.52)),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    }
                };
                Grid.SetColumn(more, 2); Grid.SetRow(more, 2);
                g.Children.Add(more);
            }
            tile.Child = g;
            return tile;
        }

        bool _preloading;

        /// <summary>Lê os ícones de dentro das pastas aos poucos, quando o PC está ocioso,
        /// para a pasta abrir na hora.</summary>
        void PreloadFolderIcons()
        {
            if (_preloading) return;
            _preloading = true;
            void Next()
            {
                var path = S.Rows.SelectMany(r => r.Items).Where(x => x.IsFolder && x.Children != null)
                    .SelectMany(x => x.Children).Select(x => x.Path).FirstOrDefault(p => !string.IsNullOrEmpty(p) && !IconLoader.IsCached(p));
                if (path == null) { _preloading = false; return; }
                IconLoader.Cached(path);
                Dispatcher.BeginInvoke(new Action(Next), DispatcherPriority.ApplicationIdle);
            }
            Dispatcher.BeginInvoke(new Action(Next), DispatcherPriority.ApplicationIdle);
        }

        // ------------------------------------------------------------------ abrir / posição

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        public sealed class FolderAnchor
        {
            public Rect Tile;      // ícone da pasta, em pixels da tela
            public Rect Bar;       // barra inteira, em pixels
            public Rect WorkArea;  // área útil do monitor, em pixels
            public double Scale;   // pixels por DIP
        }

        public FolderAnchor AnchorFor(BarItem f)
        {
            try
            {
                var slot = _slots.FirstOrDefault(s => s.Item == f);
                if (slot == null || !slot.IconHost.IsLoaded || PresentationSource.FromVisual(slot.IconHost) == null) return null;
                var a = slot.IconHost.PointToScreen(new Point(0, 0));
                var b = slot.IconHost.PointToScreen(new Point(slot.IconHost.ActualWidth, slot.IconHost.ActualHeight));
                GetWindowRect(_hwnd, out var r);
                var wa = TargetScreen().WorkingArea;
                return new FolderAnchor
                {
                    Tile = new Rect(new Point(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new Point(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y))),
                    Bar = new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top),
                    WorkArea = new Rect(wa.Left, wa.Top, wa.Width, wa.Height),
                    Scale = _scale
                };
            }
            catch (Exception ex) { App.Log(ex); return null; }
        }

        public void ToggleFolder(BarItem f)
        {
            if (FolderWindow.Current != null && FolderWindow.Current.Folder == f) { FolderWindow.Current.BeginClose(); return; }
            // clicar na pasta aberta fecha ela (o clique tira o foco e já começou a fechar)
            if (FolderWindow.LastClosedId == f.Id && (DateTime.Now - FolderWindow.LastClosedAt).TotalMilliseconds < 350) return;
            FolderWindow.Open(f);
        }

        void OpenFolderLater(BarItem f, bool rename = false)
        {
            Dispatcher.BeginInvoke(new Action(() => FolderWindow.Open(f, rename)), DispatcherPriority.ApplicationIdle);
        }

        // ------------------------------------------------------------------ edição

        static string NextFolderName()
        {
            var names = new HashSet<string>(S.AllItems().Where(x => x.IsFolder).Select(FolderName), StringComparer.OrdinalIgnoreCase);
            if (!names.Contains("Pasta")) return "Pasta";
            int n = 2;
            while (names.Contains("Pasta " + n)) n++;
            return "Pasta " + n;
        }

        public void AddFolder(int index, BarItem withItem)
        {
            var list = CurItems;
            var f = new BarItem { Kind = ItemKind.Folder, Name = NextFolderName(), Children = new List<BarItem>(), FolderColor = FolderColors.Default };
            if (withItem != null && list.Contains(withItem))
            {
                index = list.IndexOf(withItem);
                list.Remove(withItem);
                f.Children.Add(withItem);
            }
            if (index < 0 || index > list.Count) index = list.Count;
            list.Insert(index, f);
            Changed();
            OpenFolderLater(f, withItem == null);
        }

        public void MoveIntoFolder(BarItem item, BarItem folder, int index)
        {
            if (item == null || folder == null || item == folder || item.Kind != ItemKind.App) return;
            folder.Children ??= new List<BarItem>();
            var from = S.ParentList(item);
            int old = from == folder.Children ? from.IndexOf(item) : -1;
            from?.Remove(item);
            if (old >= 0 && index > old) index--;
            if (index < 0 || index > folder.Children.Count) index = folder.Children.Count;
            folder.Children.Insert(index, item);
            Changed();
        }

        public void TakeOutOfFolder(BarItem item, BarItem folder)
        {
            if (folder?.Children == null || !folder.Children.Remove(item)) return;
            var list = S.ParentList(folder) ?? CurItems;
            list.Insert(list.IndexOf(folder) + 1, item);
            Changed();
        }

        public void AddPathsToFolder(BarItem folder, IEnumerable<string> paths, int index)
        {
            folder.Children ??= new List<BarItem>();
            if (index < 0 || index > folder.Children.Count) index = folder.Children.Count;
            foreach (var p in paths)
            {
                var imported = ImportPath(p);
                folder.Children.Insert(index++, new BarItem { Kind = ItemKind.App, Path = imported, Name = AppPickerWindow.KnownName(p) ?? IconLoader.DisplayName(p) });
            }
            Changed();
        }

        public void PickAppsForFolder(BarItem folder)
        {
            var w = new AppPickerWindow();
            if (w.ShowDialog() == true && w.SelectedPaths.Count > 0)
            {
                AddPathsToFolder(folder, w.SelectedPaths, -1);
                OpenFolderLater(folder);
            }
        }

        void Ungroup(BarItem folder)
        {
            var list = S.ParentList(folder);
            if (list == null) return;
            int i = list.IndexOf(folder);
            list.RemoveAt(i);
            list.InsertRange(i, folder.Children ?? new List<BarItem>());
            Changed();
        }

        async void RemoveFolder(BarItem folder)
        {
            int n = folder.Children?.Count ?? 0;
            if (n > 0)
            {
                var mb = new Wpf.Ui.Controls.MessageBox
                {
                    Title = "Remover pasta",
                    Content = "Remover \"" + FolderName(folder) + "\" e os " + n + " atalhos dentro dela?",
                    PrimaryButtonText = "Remover",
                    CloseButtonText = "Cancelar"
                };
                if (await mb.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return;
            }
            RemoveItem(folder);
        }

        public static void SetFolderColor(BarItem f, string hex)
        {
            f.FolderColor = hex;
            App.Bar?.Changed();
        }

        public static void SetFolderSize(BarItem f, int cols, int rows)
        {
            f.FolderCols = cols; f.FolderRows = rows;
            App.Bar?.Changed();
        }

        // ------------------------------------------------------------------ menus

        static FrameworkElement ColorDot(string hex) => new System.Windows.Shapes.Ellipse
        {
            Width = 14, Height = 14,
            Fill = new SolidColorBrush(ParseColor(hex, Colors.White)),
            Stroke = new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)), StrokeThickness = 1
        };

        public static MenuItem FolderColorMenu(BarItem f)
        {
            var m = new MenuItem { Header = "Cor da pasta", Icon = new SymbolIcon { Symbol = SymbolRegular.Color24 } };
            foreach (var (hex, name) in FolderColors.All)
            {
                var h = hex;
                var mi = new MenuItem { Header = name, Icon = ColorDot(hex), IsCheckable = true, IsChecked = string.Equals(f.FolderColor ?? FolderColors.Default, hex, StringComparison.OrdinalIgnoreCase) };
                mi.Click += (s, e) => SetFolderColor(f, h);
                m.Items.Add(mi);
            }
            return m;
        }

        public static MenuItem FolderSizeMenu(BarItem f)
        {
            var m = new MenuItem { Header = "Tamanho da pasta", Icon = new SymbolIcon { Symbol = SymbolRegular.Grid24 } };
            bool isDefault = f.FolderCols == 0 && f.FolderRows == 0;
            var def = new MenuItem { Header = "Usar padrão (" + S.FolderCols + " × " + S.FolderRows + ")", IsCheckable = true, IsChecked = isDefault };
            def.Click += (s, e) => SetFolderSize(f, 0, 0);
            m.Items.Add(def);
            m.Items.Add(new Separator());
            var cols = new MenuItem { Header = "Colunas (largura)" };
            for (int i = 1; i <= AppSettings.MaxFolderCols; i++)
            {
                int v = i;
                var mi = new MenuItem { Header = v.ToString(), IsCheckable = true, IsChecked = !isDefault && S.ColsFor(f) == v };
                mi.Click += (s, e) => SetFolderSize(f, v, S.RowsFor(f));
                cols.Items.Add(mi);
            }
            var rows = new MenuItem { Header = "Linhas (altura)" };
            for (int i = 1; i <= AppSettings.MaxFolderRows; i++)
            {
                int v = i;
                var mi = new MenuItem { Header = v.ToString(), IsCheckable = true, IsChecked = !isDefault && S.RowsFor(f) == v };
                mi.Click += (s, e) => SetFolderSize(f, S.ColsFor(f), v);
                rows.Items.Add(mi);
            }
            m.Items.Add(cols);
            m.Items.Add(rows);
            return m;
        }

        void ShowFolderMenu(BarItem f)
        {
            var items = CurItems;
            int idx = items.IndexOf(f);
            var cm = NewMenu();
            cm.Items.Add(Mi("Abrir", SymbolRegular.FolderOpen24, () => OpenFolderLater(f)));
            cm.Items.Add(Mi("Adicionar aplicativos…", SymbolRegular.Add24, () => PickAppsForFolder(f)));
            cm.Items.Add(Mi("Renomear", SymbolRegular.Rename24, () => OpenFolderLater(f, true)));
            cm.Items.Add(FolderColorMenu(f));
            cm.Items.Add(FolderSizeMenu(f));
            cm.Items.Add(new Separator());
            if (idx > 0) cm.Items.Add(Mi("Mover para a esquerda", SymbolRegular.ArrowLeft24, () => MoveItem(f, idx - 1)));
            if (idx >= 0 && idx < items.Count - 1) cm.Items.Add(Mi("Mover para a direita", SymbolRegular.ArrowRight24, () => MoveItem(f, idx + 1)));
            if (S.Rows.Count > 1)
            {
                var mv = new MenuItem { Header = "Mover para outra linha", Icon = new SymbolIcon { Symbol = SymbolRegular.ArrowRight24 } };
                for (int i = 0; i < S.Rows.Count; i++)
                {
                    if (i == S.CurrentRow) continue;
                    int target = i;
                    var name = string.IsNullOrWhiteSpace(S.Rows[i].Name) ? "Linha " + (i + 1) : S.Rows[i].Name;
                    var sub = new MenuItem { Header = name };
                    sub.Click += (o, e) => MoveToRow(f, target);
                    mv.Items.Add(sub);
                }
                cm.Items.Add(mv);
            }
            if ((f.Children?.Count ?? 0) > 0) cm.Items.Add(Mi("Desfazer pasta", SymbolRegular.FolderArrowUp24, () => Ungroup(f)));
            cm.Items.Add(Mi("Remover pasta", SymbolRegular.Delete24, () => RemoveFolder(f)));
            cm.Items.Add(new Separator());
            cm.Items.Add(Mi("Configurações", SymbolRegular.Settings24, () => App.Current.OpenSettings()));
            cm.IsOpen = true;
        }
    }
}

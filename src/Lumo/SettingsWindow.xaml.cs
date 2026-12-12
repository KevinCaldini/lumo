using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Forms = System.Windows.Forms;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;
using Button = Wpf.Ui.Controls.Button;

namespace Lumo
{
    public partial class SettingsWindow : FluentWindow
    {
        static SettingsWindow _instance;
        static AppSettings S => App.Settings;

        // -1 = design geral; >=0 = linha específica
        int _editRow = -1;
        string _page = "look";
        readonly DispatcherTimer _applyTimer;
        bool _rebuildPending;

        static readonly (string key, string title, SymbolRegular icon, string color)[] Pages =
        {
            ("look", "Aparência", SymbolRegular.PaintBrush24, "#FF9F43"),
            ("icons", "Ícones e espaçamento", SymbolRegular.Apps24, "#4CC2FF"),
            ("anim", "Animações", SymbolRegular.Sparkle24, "#C38CFF"),
            ("rows", "Linhas", SymbolRegular.RowTriple24, "#5FD4A0"),
            ("items", "Atalhos", SymbolRegular.AppFolder24, "#FFC83D"),
            ("folders", "Pastas", SymbolRegular.Folder24, "#F7B731"),
            ("layout", "Tamanho e posição", SymbolRegular.ResizeLarge24, "#60A5FA"),
            ("system", "Sistema", SymbolRegular.Settings24, "#9A9A9A"),
        };

        public SettingsWindow()
        {
            InitializeComponent();
            _instance = this;
            Action onTheme = () => Dispatcher.BeginInvoke(new Action(Build));
            Theme.Changed += onTheme;
            Closed += (s2, e2) => Theme.Changed -= onTheme;
            Closed += (s, e) => { if (_instance == this) _instance = null; App.SaveSettings(); };

            _applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            _applyTimer.Tick += (s, e) =>
            {
                _applyTimer.Stop();
                App.Bar?.ApplySettings(_rebuildPending);
                _rebuildPending = false;
                _saveTimer.Stop(); _saveTimer.Start();
            };
            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); App.SaveSettings(); };

            foreach (var p in Pages)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new SymbolIcon { Symbol = p.icon, Filled = true, FontSize = 20, Margin = new Thickness(0, 0, 14, 0), Foreground = new SolidColorBrush(BarWindow.ParseColor(p.color, Colors.White)) });
                sp.Children.Add(new TextBlock { Text = p.title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
                Nav.Items.Add(new ListBoxItem { Content = sp, Tag = p.key });
            }
            Nav.SelectionChanged += (s, e) =>
            {
                if (Nav.SelectedItem is ListBoxItem li) { _page = (string)li.Tag; Build(); Scroll.ScrollToTop(); }
            };
            Nav.SelectedIndex = 0;
        }

        readonly DispatcherTimer _saveTimer;

        public static void NotifyExternalChange()
        {
            if (_instance == null) return;
            if (_instance._page == "items" || _instance._page == "rows" || _instance._page == "folders") _instance.Dispatcher.BeginInvoke(new Action(_instance.Build));
        }

        void Apply(bool rebuild = true)
        {
            _rebuildPending |= rebuild;
            _applyTimer.Stop(); _applyTimer.Start();
        }

        // ------------------------------------------------------------------ helpers de estilo (geral x linha)

        T GetStyle<T>(string prop)
        {
            var p = typeof(BarStyle).GetProperty(prop);
            var st = _editRow < 0 ? S.Style : S.EffectiveStyle(_editRow);
            return (T)p.GetValue(st);
        }

        void SetStyle(string prop, object value)
        {
            var p = typeof(BarStyle).GetProperty(prop);
            if (_editRow < 0) p.SetValue(S.Style, value);
            else
            {
                var row = S.Rows[_editRow];
                if (!row.Overridden.Contains(prop))
                {
                    // começa a personalização a partir do valor geral atual
                    row.Overridden.Add(prop);
                }
                p.SetValue(row.Style, value);
            }
            Apply();
        }

        bool IsOverridden(string prop) => _editRow >= 0 && S.Rows[_editRow].Overridden.Contains(prop);

        void ResetProp(string prop)
        {
            if (_editRow < 0) return;
            S.Rows[_editRow].Overridden.Remove(prop);
            Apply();
            Build();
        }

        // ------------------------------------------------------------------ construtores de UI

        void Header(string text, string sub = null)
        {
            Page.Children.Add(new TextBlock { Text = text, FontSize = 28, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 4, 0, sub == null ? 18 : 4) });
            if (sub != null) Page.Children.Add(new TextBlock { Text = sub, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 0, 14) });
        }

        void SubHeader(string text)
        {
            Page.Children.Add(new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 22, 0, 8) });
        }

        CardControl Card(string title, string desc, SymbolRegular icon, UIElement control, string styleProp = null)
        {
            var head = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new TextBlock { Text = title, FontSize = 14 });
            if (styleProp != null && IsOverridden(styleProp))
            {
                var badge = new Border { Background = new SolidColorBrush(Color.FromArgb(0x40, 0x60, 0xA5, 0xFA)), CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                badge.Child = new TextBlock { Text = "personalizado nesta linha", FontSize = 11 };
                titleRow.Children.Add(badge);
            }
            head.Children.Add(titleRow);
            if (!string.IsNullOrEmpty(desc)) head.Children.Add(new TextBlock { Text = desc, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap });

            UIElement content = control;
            if (styleProp != null && IsOverridden(styleProp))
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                var reset = new Button { Icon = new SymbolIcon { Symbol = SymbolRegular.ArrowReset24 }, ToolTip = "Voltar ao design geral", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(6) };
                reset.Click += (s, e) => ResetProp(styleProp);
                sp.Children.Add(reset);
                sp.Children.Add(control);
                content = sp;
            }
            var card = new CardControl { Header = head, Icon = new SymbolIcon { Symbol = icon, FontSize = 20 }, Content = content, Margin = new Thickness(0, 0, 0, 3), MinHeight = 68, Padding = new Thickness(16, 12, 16, 12) };
            Page.Children.Add(card);
            return card;
        }

        UIElement SliderControl(double min, double max, double value, string suffix, Action<double> onChange, double step = 1)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var label = new TextBlock { Width = 58, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            var sl = new Slider { Minimum = min, Maximum = max, Value = value, Width = 220, IsSnapToTickEnabled = true, TickFrequency = step, VerticalAlignment = VerticalAlignment.Center };
            label.Text = Math.Round(value, 1) + suffix;
            sl.ValueChanged += (s, e) => { label.Text = Math.Round(sl.Value, 1) + suffix; onChange(sl.Value); };
            sp.Children.Add(label);
            sp.Children.Add(sl);
            return sp;
        }

        void StyleSlider(string title, string desc, SymbolRegular icon, string prop, int min, int max, string suffix)
        {
            Card(title, desc, icon, SliderControl(min, max, GetStyle<int>(prop), suffix, v => SetStyle(prop, (int)Math.Round(v))), prop);
        }

        ComboBox Combo<T>(IEnumerable<(T value, string label)> options, T current, Action<T> onChange)
        {
            var cb = new ComboBox { MinWidth = 220 };
            var opts = options.ToList();
            foreach (var o in opts) cb.Items.Add(o.label);
            cb.SelectedIndex = Math.Max(0, opts.FindIndex(o => EqualityComparer<T>.Default.Equals(o.value, current)));
            cb.SelectionChanged += (s, e) => { if (cb.SelectedIndex >= 0) onChange(opts[cb.SelectedIndex].value); };
            return cb;
        }

        void StyleCombo<T>(string title, string desc, SymbolRegular icon, string prop, IEnumerable<(T, string)> options, bool rebuildPage = false)
        {
            Card(title, desc, icon, Combo(options, GetStyle<T>(prop), v => { SetStyle(prop, v); if (rebuildPage || _editRow >= 0) Dispatcher.BeginInvoke(new Action(Build)); }), prop);
        }

        ToggleSwitch Toggle(bool value, Action<bool> onChange)
        {
            var t = new ToggleSwitch { IsChecked = value };
            t.Checked += (s, e) => onChange(true);
            t.Unchecked += (s, e) => onChange(false);
            return t;
        }

        void StyleToggle(string title, string desc, SymbolRegular icon, string prop)
        {
            Card(title, desc, icon, Toggle(GetStyle<bool>(prop), v => { SetStyle(prop, v); if (_editRow >= 0) Dispatcher.BeginInvoke(new Action(Build)); }), prop);
        }

        void EditTargetSelector()
        {
            var opts = new List<(int, string)> { (-1, "Design geral (todas as linhas)") };
            for (int i = 0; i < S.Rows.Count; i++) opts.Add((i, "Só a " + RowName(i)));
            var cb = Combo(opts, _editRow, v =>
            {
                _editRow = v;
                if (v >= 0 && v != S.CurrentRow) App.Bar?.GoToRow(v, 0);
                Dispatcher.BeginInvoke(new Action(Build));
            });
            var c = Card("Editando", _editRow < 0
                    ? "Mudanças aqui valem para todas as linhas que não foram personalizadas."
                    : "Só o que você mudar aqui fica diferente nesta linha. O resto continua seguindo o design geral.",
                SymbolRegular.Edit24, cb);
            c.Margin = new Thickness(0, 0, 0, 14);
        }

        static string RowName(int i) => string.IsNullOrWhiteSpace(S.Rows[i].Name) ? "Linha " + (i + 1) : S.Rows[i].Name;

        UIElement ColorControl(string current, Action<string> onChange)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            string[] swatches = { "#202020", "#000000", "#FFFFFF", "#1E3A8A", "#2563EB", "#0EA5E9", "#14B8A6", "#16A34A", "#CA8A04", "#EA580C", "#DC2626", "#DB2777", "#7C3AED" };
            var hex = new TextBox { Text = current, Width = 100, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var wrap = new WrapPanel { MaxWidth = 250, VerticalAlignment = VerticalAlignment.Center };
            foreach (var sw in swatches)
            {
                var b = new System.Windows.Controls.Button
                {
                    Width = 18, Height = 18, Margin = new Thickness(2), Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = sw, Padding = new Thickness(0), BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(Theme.Edge(0x60)),
                    Background = new SolidColorBrush(BarWindow.ParseColor(sw, Colors.Black)),
                    Template = SwatchTemplate()
                };
                var value = sw;
                b.Click += (s, e) => { hex.Text = value; };
                wrap.Children.Add(b);
            }
            hex.TextChanged += (s, e) =>
            {
                var t = hex.Text.Trim();
                if (!t.StartsWith("#")) t = "#" + t;
                if ((t.Length == 7 || t.Length == 9) && IsColor(t)) onChange(t.ToUpperInvariant());
            };
            var more = new Button { Content = "Mais...", Margin = new Thickness(8, 0, 0, 0) };
            more.Click += (s, e) =>
            {
                var c = BarWindow.ParseColor(hex.Text, Colors.Black);
                using var dlg = new Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B) };
                if (dlg.ShowDialog() == Forms.DialogResult.OK)
                    hex.Text = string.Format("#{0:X2}{1:X2}{2:X2}", dlg.Color.R, dlg.Color.G, dlg.Color.B);
            };
            sp.Children.Add(wrap);
            sp.Children.Add(hex);
            sp.Children.Add(more);
            return sp;
        }

        static ControlTemplate _swatch;
        static ControlTemplate SwatchTemplate()
        {
            if (_swatch != null) return _swatch;
            var t = new ControlTemplate(typeof(System.Windows.Controls.Button));
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            bd.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            t.VisualTree = bd;
            _swatch = t;
            return t;
        }

        static bool IsColor(string s) { try { ColorConverter.ConvertFromString(s); return true; } catch { return false; } }

        // ------------------------------------------------------------------ páginas

        void Build()
        {
            if (_editRow >= S.Rows.Count) _editRow = -1;
            Page.Children.Clear();
            switch (_page)
            {
                case "look": BuildLook(); break;
                case "icons": BuildIcons(); break;
                case "anim": BuildAnim(); break;
                case "rows": BuildRows(); break;
                case "items": BuildItems(); break;
                case "folders": BuildFolders(); break;
                case "layout": BuildLayout(); break;
                case "system": BuildSystem(); break;
            }
        }

        void BuildLook()
        {
            Header("Aparência", "Escolha o visual da barra. Dica: clique com o botão direito numa área vazia da barra para voltar aqui.");
            EditTargetSelector();
            StyleCombo("Tema", "Mica e Mica Alt imitam o Windows 11: bem foscos. Acrílico e Vidro mostram mais o fundo desfocado.", SymbolRegular.PaintBrush24, nameof(BarStyle.Theme), new (BarTheme, string)[]
            {
                (BarTheme.Mica, "Mica (estilo Windows)"),
                (BarTheme.MicaAlt, "Mica Alt"),
                (BarTheme.Acrylic, "Acrílico"),
                (BarTheme.Glass, "Vidro (Glass)"),
                (BarTheme.Frosted, "Fosco"),
                (BarTheme.Transparent, "Transparente"),
                (BarTheme.Solid, "Sólido"),
            }, true);
            Card("Cor de fundo", "A cor que pinta a barra por cima do efeito.", SymbolRegular.Color24,
                ColorControl(GetStyle<string>(nameof(BarStyle.BackgroundColor)), v => SetStyle(nameof(BarStyle.BackgroundColor), v)), nameof(BarStyle.BackgroundColor));
            StyleSlider("Transparência", "0% = cor totalmente sólida, 100% = só o efeito do tema.", SymbolRegular.Eye24, nameof(BarStyle.Transparency), 0, 100, "%");
            bool blur = GetStyle<BarTheme>(nameof(BarStyle.Theme)) is not (BarTheme.Solid or BarTheme.Transparent);
            if (blur)
            {
                int cur = BarWindow.BlurCornerMode(GetStyle<int>(nameof(BarStyle.CornerRoundness)));
                int curVal = cur == 2 ? 40 : cur == 3 ? 10 : 0;
                Card("Cantos", "Com desfoque, o Windows 11 oferece estes 3 tipos de canto. Para arredondar livremente (até formato de pílula), use o tema Sólido ou Transparente.",
                    SymbolRegular.CircleSmall24,
                    Combo(new (int, string)[] { (0, "Retos"), (10, "Pequenos"), (40, "Padrão do Windows 11") }, curVal,
                        v => SetStyle(nameof(BarStyle.CornerRoundness), v)),
                    nameof(BarStyle.CornerRoundness));
            }
            else
                StyleSlider("Arredondamento das bordas", "0% = cantos retos, 100% = formato de pílula.", SymbolRegular.CircleSmall24, nameof(BarStyle.CornerRoundness), 0, 100, "%");
            StyleToggle("Mostrar contorno", "Uma linha fina e clara em volta da barra.", SymbolRegular.Board24, nameof(BarStyle.ShowBorder));
            StyleSlider("Intensidade do contorno", null, SymbolRegular.Board24, nameof(BarStyle.BorderOpacity), 0, 100, "%");
        }

        void BuildIcons()
        {
            Header("Ícones e espaçamento");
            EditTargetSelector();
            StyleSlider("Tamanho dos ícones", null, SymbolRegular.Apps24, nameof(BarStyle.IconSize), 16, 128, " px");
            StyleSlider("Espaçamento entre atalhos", "Distância entre um ícone e outro.", SymbolRegular.ArrowRight24, nameof(BarStyle.IconSpacing), 0, 80, " px");
            StyleSlider("Margem interna", "Espaço entre os ícones e a borda da barra.", SymbolRegular.ResizeLarge24, nameof(BarStyle.Padding), 0, 60, " px");
            StyleToggle("Fundo ao passar o mouse", "Mostra um quadradinho claro atrás do ícone, como na barra de tarefas.", SymbolRegular.Lightbulb24, nameof(BarStyle.HoverHighlight));
            SubHeader("Divisores");
            StyleCombo("Estilo do divisor", null, SymbolRegular.DividerTall24, nameof(BarStyle.DividerStyle), new (DividerStyle, string)[]
            {
                (DividerStyle.Gap, "Espaço vazio"),
                (DividerStyle.Line, "Linha"),
                (DividerStyle.Dot, "Pontinho"),
            });
            StyleSlider("Largura do divisor", null, SymbolRegular.DividerTall24, nameof(BarStyle.DividerWidth), 4, 200, " px");
        }

        void BuildAnim()
        {
            Header("Animações");
            EditTargetSelector();
            StyleCombo("Ao passar o mouse", null, SymbolRegular.Sparkle24, nameof(BarStyle.Hover), new (HoverAnim, string)[]
            {
                (HoverAnim.None, "Nenhuma"),
                (HoverAnim.Lift, "Subir um pouquinho"),
                (HoverAnim.Zoom, "Aumentar (zoom)"),
                (HoverAnim.Magnify, "Lupa de dock (vizinhos crescem juntos)"),
                (HoverAnim.Bounce, "Quicar"),
                (HoverAnim.Wiggle, "Balançar"),
                (HoverAnim.Glow, "Brilho"),
                (HoverAnim.Pulse, "Pulsar"),
                (HoverAnim.Tilt, "Inclinar seguindo o mouse"),
            });
            StyleSlider("Intensidade", "Quanto o efeito ao passar o mouse aparece.", SymbolRegular.Flash24, nameof(BarStyle.HoverIntensity), 0, 100, "%");
            StyleSlider("Velocidade", "Vale para todas as animações.", SymbolRegular.Rocket24, nameof(BarStyle.AnimSpeed), 0, 100, "%");
            StyleCombo("Ao clicar", null, SymbolRegular.Open24, nameof(BarStyle.Click), new (ClickAnim, string)[]
            {
                (ClickAnim.None, "Nenhuma"),
                (ClickAnim.Press, "Afundar (estilo Windows 11)"),
                (ClickAnim.Bounce, "Pular ao abrir (estilo dock)"),
                (ClickAnim.Ripple, "Onda (estilo Android)"),
                (ClickAnim.Spin, "Girar"),
            });
            SubHeader("Para a barra toda");
            Card("Ao abrir o Lumo", null, SymbolRegular.WindowNew24, Combo(new (IntroAnim, string)[]
            {
                (IntroAnim.None, "Nenhuma"), (IntroAnim.Fade, "Aparecer suavemente"), (IntroAnim.SlideDown, "Descer"),
                (IntroAnim.SlideUp, "Subir"), (IntroAnim.Pop, "Saltar"),
            }, S.Intro, v => { S.Intro = v; Apply(false); }));
            Card("Troca de linha", "Como a barra muda quando você gira a rodinha do mouse.", SymbolRegular.RowTriple24, Combo(new (RowTransition, string)[]
            {
                (RowTransition.Slide, "Deslizar"), (RowTransition.Fade, "Esmaecer"), (RowTransition.None, "Instantânea"),
            }, S.RowTransition, v => { S.RowTransition = v; Apply(false); }));
        }

        void BuildRows()
        {
            Header("Linhas", "Cada linha é um conjunto de atalhos. Gire a rodinha do mouse em cima da barra para trocar de linha.");
            Card("Mostrar bolinhas", "As bolinhas à esquerda mostram em qual linha você está.", SymbolRegular.CircleSmall24, Toggle(S.ShowRowDots, v => { S.ShowRowDots = v; Apply(); }));
            Card("Cor das bolinhas", null, SymbolRegular.Color24, ColorControl(S.DotColor, v => { S.DotColor = v; Apply(false); }));
            Card("Formato das bolinhas", null, SymbolRegular.CircleSmall24, Combo(new (DotShape, string)[]
            {
                (DotShape.Circle, "Círculo"), (DotShape.Square, "Quadrado"), (DotShape.RoundedSquare, "Quadrado arredondado"),
                (DotShape.Diamond, "Losango"), (DotShape.Triangle, "Triângulo"), (DotShape.Star, "Estrela"),
                (DotShape.Hexagon, "Hexágono"), (DotShape.Pill, "Pílula"),
            }, S.DotShape, v => { S.DotShape = v; Apply(false); }));
            Card("Tamanho das bolinhas", "100% = tamanho padrão do Lumo.", SymbolRegular.ResizeLarge24, SliderControl(50, 300, S.DotScale, "%", v => { S.DotScale = (int)v; Apply(false); }, 5));
            Card("Mesmo tamanho em todas as linhas", "Evita que a barra mude de largura quando você troca de linha.", SymbolRegular.ResizeLarge24, Toggle(S.SameWidthAllRows, v => { S.SameWidthAllRows = v; Apply(false); }));

            SubHeader("Suas linhas");
            for (int i = 0; i < S.Rows.Count; i++)
            {
                int idx = i;
                var row = S.Rows[i];
                var name = new TextBox { Text = RowName(i), Width = 180, VerticalAlignment = VerticalAlignment.Center };
                name.TextChanged += (s, e) => { row.Name = name.Text; _saveTimer.Stop(); _saveTimer.Start(); };

                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(name);
                sp.Children.Add(SmallBtn(SymbolRegular.ArrowUp24, "Subir", idx > 0, () => SwapRows(idx, idx - 1)));
                sp.Children.Add(SmallBtn(SymbolRegular.ArrowDown24, "Descer", idx < S.Rows.Count - 1, () => SwapRows(idx, idx + 1)));
                sp.Children.Add(SmallBtn(SymbolRegular.PaintBrush24, "Editar o design desta linha", true, () =>
                {
                    _editRow = idx; App.Bar?.GoToRow(idx, 0);
                    Nav.SelectedIndex = 0;
                }));
                sp.Children.Add(SmallBtn(SymbolRegular.Delete24, "Apagar linha", S.Rows.Count > 1, () => DeleteRow(idx)));

                string desc = row.Items.Count(x => x.Kind == ItemKind.App) + " atalho(s)" + (row.Overridden.Count > 0 ? "  •  design personalizado" : "  •  segue o design geral") + (idx == S.CurrentRow ? "  •  aparecendo agora" : "");
                Card("Linha " + (i + 1), desc, SymbolRegular.TextBulletListLtr24, sp);
            }
            var add = new Button { Content = "Nova linha", Icon = new SymbolIcon { Symbol = SymbolRegular.Add24 }, Appearance = ControlAppearance.Primary, Margin = new Thickness(0, 10, 0, 0) };
            add.Click += (s, e) => { App.Bar?.AddRow(); Build(); };
            Page.Children.Add(add);
        }

        Button SmallBtn(SymbolRegular icon, string tip, bool enabled, Action click)
        {
            var b = new Button { Icon = new SymbolIcon { Symbol = icon }, ToolTip = tip, IsEnabled = enabled, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 6, 8, 6) };
            b.Click += (s, e) => click();
            return b;
        }

        void SwapRows(int a, int b)
        {
            (S.Rows[a], S.Rows[b]) = (S.Rows[b], S.Rows[a]);
            if (S.CurrentRow == a) S.CurrentRow = b; else if (S.CurrentRow == b) S.CurrentRow = a;
            Apply(); Build();
        }

        async void DeleteRow(int idx)
        {
            var row = S.Rows[idx];
            if (row.Items.Count > 0)
            {
                var mb = new Wpf.Ui.Controls.MessageBox
                {
                    Title = "Apagar linha",
                    Content = "Apagar \"" + RowName(idx) + "\" e os " + row.Items.Count + " itens dela?",
                    PrimaryButtonText = "Apagar",
                    CloseButtonText = "Cancelar"
                };
                var r = await mb.ShowDialogAsync();
                if (r != Wpf.Ui.Controls.MessageBoxResult.Primary) return;
            }
            S.Rows.RemoveAt(idx);
            foreach (var it in row.Items) BarWindow.DeleteImportedIfUnused(it);
            if (S.CurrentRow >= S.Rows.Count) S.CurrentRow = S.Rows.Count - 1;
            _editRow = -1;
            Apply(); Build();
        }

        int _itemsRow = -1;

        void BuildItems()
        {
            Header("Atalhos", "Você também pode arrastar arquivos e atalhos direto para a barra, e reorganizar arrastando os ícones.");
            if (_itemsRow < 0 || _itemsRow >= S.Rows.Count) _itemsRow = S.CurrentRow;
            var opts = Enumerable.Range(0, S.Rows.Count).Select(i => (i, RowName(i)));
            Card("Linha", null, SymbolRegular.RowTriple24, Combo(opts, _itemsRow, v => { _itemsRow = v; App.Bar?.GoToRow(v, 0); Dispatcher.BeginInvoke(new Action(Build)); }));

            var items = S.Rows[_itemsRow].Items;
            if (items.Count == 0)
                Page.Children.Add(new TextBlock { Text = "Esta linha ainda está vazia.", Opacity = 0.7, Margin = new Thickness(4, 10, 0, 10) });

            for (int i = 0; i < items.Count; i++)
            {
                int idx = i;
                var it = items[i];
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                if (it.Kind == ItemKind.App || it.IsFolder)
                {
                    var name = new TextBox { Text = it.Name, Width = 200, VerticalAlignment = VerticalAlignment.Center, ToolTip = it.IsFolder ? "Nome da pasta" : "Nome que aparece ao passar o mouse" };
                    name.TextChanged += (s, e) => { it.Name = name.Text; Apply(); };
                    sp.Children.Add(name);
                }
                sp.Children.Add(SmallBtn(SymbolRegular.ArrowUp24, "Mover para a esquerda", idx > 0, () => { items.RemoveAt(idx); items.Insert(idx - 1, it); Apply(); Build(); }));
                sp.Children.Add(SmallBtn(SymbolRegular.ArrowDown24, "Mover para a direita", idx < items.Count - 1, () => { items.RemoveAt(idx); items.Insert(idx + 1, it); Apply(); Build(); }));
                Button moveRow = null;
                moveRow = SmallBtn(SymbolRegular.ArrowSwap24, S.Rows.Count > 1 ? "Mover para outra linha" : "Crie outra linha em Linhas para poder mover", S.Rows.Count > 1, () =>
                {
                    var menu = new ContextMenu { PlacementTarget = moveRow, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                    for (int r = 0; r < S.Rows.Count; r++)
                    {
                        if (r == _itemsRow) continue;
                        int target = r;
                        var mi = new System.Windows.Controls.MenuItem { Header = "Mover para " + RowName(r), Icon = new SymbolIcon { Symbol = SymbolRegular.ArrowSwap24 } };
                        mi.Click += (s2, e2) =>
                        {
                            items.Remove(it);
                            S.Rows[target].Items.Add(it);
                            Apply(); Build();
                        };
                        menu.Items.Add(mi);
                    }
                    menu.IsOpen = true;
                });
                sp.Children.Add(moveRow);
                sp.Children.Add(SmallBtn(SymbolRegular.Delete24, "Remover", true, () => { items.RemoveAt(idx); BarWindow.DeleteImportedIfUnused(it); if (it.IsFolder && it.Children != null) foreach (var c in it.Children.ToList()) { it.Children.Remove(c); BarWindow.DeleteImportedIfUnused(c); } Apply(); Build(); }));

                UIElement icon;
                if (it.Kind == ItemKind.App)
                {
                    var src = IconLoader.Load(it.Path, 24);
                    icon = src != null ? new System.Windows.Controls.Image { Source = src, Width = 24, Height = 24 } : new SymbolIcon { Symbol = SymbolRegular.Apps24 };
                }
                else if (it.IsFolder) icon = FolderIcon(it);
                else icon = new SymbolIcon { Symbol = SymbolRegular.DividerTall24 };

                var head = new StackPanel();
                head.Children.Add(new TextBlock { Text = it.Kind == ItemKind.Divider ? "Divisor" : (string.IsNullOrWhiteSpace(it.Name) ? (it.IsFolder ? "Pasta" : "(sem nome)") : it.Name), FontSize = 14 });
                if (it.Kind == ItemKind.App) head.Children.Add(new TextBlock { Text = it.Path, FontSize = 11, Opacity = 0.55, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 });
                if (it.IsFolder) head.Children.Add(new TextBlock { Text = AppCount(it), FontSize = 11, Opacity = 0.55 });
                var card = new CardControl { Header = head, Content = sp, Margin = new Thickness(0, 0, 0, 4) };
                card.Icon = new SymbolIcon { Symbol = SymbolRegular.Apps24 };
                if (icon is System.Windows.Controls.Image || it.IsFolder)
                {
                    var hp = new StackPanel { Orientation = Orientation.Horizontal };
                    ((FrameworkElement)icon).Margin = new Thickness(0, 0, 14, 0);
                    hp.Children.Add(icon); hp.Children.Add(head);
                    card.Header = hp; card.Icon = null;
                }
                Page.Children.Add(card);
            }

            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var addApp = new Button { Content = "Adicionar aplicativo", Icon = new SymbolIcon { Symbol = SymbolRegular.Add24 }, Appearance = ControlAppearance.Primary };
            addApp.Click += (s, e) =>
            {
                var w = new AppPickerWindow { Owner = this };
                if (w.ShowDialog() == true && w.SelectedPaths.Count > 0)
                {
                    foreach (var p in w.SelectedPaths)
                        S.Rows[_itemsRow].Items.Add(new BarItem { Path = BarWindow.ImportPath(p), Name = AppPickerWindow.KnownName(p) ?? IconLoader.DisplayName(p) });
                    Apply(); Build();
                }
            };
            var addDiv = new Button { Content = "Adicionar divisor", Icon = new SymbolIcon { Symbol = SymbolRegular.DividerTall24 }, Margin = new Thickness(8, 0, 0, 0) };
            addDiv.Click += (s, e) => { S.Rows[_itemsRow].Items.Add(new BarItem { Kind = ItemKind.Divider }); Apply(); Build(); };
            var addFolder = new Button { Content = "Adicionar pasta", Icon = new SymbolIcon { Symbol = SymbolRegular.FolderAdd24 }, Margin = new Thickness(8, 0, 0, 0) };
            addFolder.Click += (s, e) => { S.Rows[_itemsRow].Items.Add(NewFolder()); Apply(); Build(); };
            bar.Children.Add(addApp); bar.Children.Add(addDiv); bar.Children.Add(addFolder);
            Page.Children.Add(bar);
        }

        static string AppCount(BarItem f)
        {
            int n = f.Children?.Count ?? 0;
            return n == 0 ? "Pasta vazia" : n == 1 ? "1 aplicativo" : n + " aplicativos";
        }

        static FrameworkElement FolderIcon(BarItem f)
        {
            var c = BarWindow.ParseColor(f.FolderColor ?? FolderColors.Default, Colors.White);
            return new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(7),
                Background = BarWindow.FolderFill(f.FolderColor), BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Theme.Edge(0x50)),
                Child = new SymbolIcon { Symbol = SymbolRegular.Folder24, Filled = true, FontSize = 15, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
        }

        static BarItem NewFolder()
        {
            var names = new HashSet<string>(S.AllItems().Where(x => x.IsFolder).Select(BarWindow.FolderName), StringComparer.OrdinalIgnoreCase);
            string name = "Pasta"; int n = 2;
            while (names.Contains(name)) name = "Pasta " + n++;
            return new BarItem { Kind = ItemKind.Folder, Name = name, Children = new List<BarItem>(), FolderColor = FolderColors.Default };
        }

        UIElement FolderSwatches(BarItem f)
        {
            var wrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var (hex, label) in FolderColors.All)
            {
                bool sel = string.Equals(f.FolderColor ?? FolderColors.Default, hex, StringComparison.OrdinalIgnoreCase);
                var b = new System.Windows.Controls.Button
                {
                    Width = 20, Height = 20, Margin = new Thickness(2), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = label, Padding = new Thickness(0),
                    BorderThickness = new Thickness(sel ? 2 : 1),
                    BorderBrush = sel ? (Brush)TryFindResource("AccentFillColorDefaultBrush") ?? Brushes.DeepSkyBlue : new SolidColorBrush(Theme.Edge(0x60)),
                    Background = new SolidColorBrush(BarWindow.ParseColor(hex, Colors.White)),
                    Template = SwatchTemplate()
                };
                var h = hex;
                b.Click += (s, e) => { f.FolderColor = h; App.Bar?.Changed(); };
                wrap.Children.Add(b);
            }
            return wrap;
        }

        void BuildFolders()
        {
            Header("Pastas");
            Card("Colunas", "Quantos aplicativos cabem lado a lado quando a pasta abre.", SymbolRegular.ArrowRight24,
                SliderControl(1, AppSettings.MaxFolderCols, S.FolderCols, "", v => { S.FolderCols = (int)v; Apply(); }));
            Card("Linhas", "Altura máxima da pasta aberta. Passando disso, ela rola para baixo.", SymbolRegular.ArrowDown24,
                SliderControl(1, AppSettings.MaxFolderRows, S.FolderRows, "", v => { S.FolderRows = (int)v; Apply(); }));

            SubHeader("Suas pastas");
            var folders = new List<(BarItem f, int row)>();
            for (int r = 0; r < S.Rows.Count; r++)
                foreach (var it in S.Rows[r].Items.Where(x => x.IsFolder)) folders.Add((it, r));
            if (folders.Count == 0)
                Page.Children.Add(new TextBlock { Text = "Nenhuma pasta ainda.", Opacity = 0.7, Margin = new Thickness(4, 4, 0, 10) });

            foreach (var (f, r) in folders)
            {
                var controls = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
                controls.Children.Add(FolderSwatches(f));
                var sizeRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
                var colOpts = new List<(int, string)> { (0, "Padrão (" + S.FolderCols + ")") };
                for (int i = 1; i <= AppSettings.MaxFolderCols; i++) colOpts.Add((i, i + (i == 1 ? " coluna" : " colunas")));
                var rowOpts = new List<(int, string)> { (0, "Padrão (" + S.FolderRows + ")") };
                for (int i = 1; i <= AppSettings.MaxFolderRows; i++) rowOpts.Add((i, i + (i == 1 ? " linha" : " linhas")));
                var cc = Combo(colOpts, f.FolderCols, v => { f.FolderCols = v; App.Bar?.Changed(); });
                var rc = Combo(rowOpts, f.FolderRows, v => { f.FolderRows = v; App.Bar?.Changed(); });
                cc.MinWidth = 140; rc.MinWidth = 130; rc.Margin = new Thickness(8, 0, 0, 0);
                sizeRow.Children.Add(cc); sizeRow.Children.Add(rc);
                controls.Children.Add(sizeRow);

                var head = new StackPanel();
                head.Children.Add(new TextBlock { Text = BarWindow.FolderName(f), FontSize = 14 });
                head.Children.Add(new TextBlock { Text = AppCount(f) + "  •  " + RowName(r), FontSize = 12, Opacity = 0.65 });
                var hp = new StackPanel { Orientation = Orientation.Horizontal };
                var ic = FolderIcon(f); ic.Margin = new Thickness(0, 0, 14, 0); ic.VerticalAlignment = VerticalAlignment.Center;
                hp.Children.Add(ic); hp.Children.Add(head);
                Page.Children.Add(new CardControl { Header = hp, Content = controls, Margin = new Thickness(0, 0, 0, 3), Padding = new Thickness(16, 12, 16, 12) });
            }

            var add = new Button { Content = "Nova pasta", Icon = new SymbolIcon { Symbol = SymbolRegular.FolderAdd24 }, Appearance = ControlAppearance.Primary, Margin = new Thickness(0, 10, 0, 0) };
            add.Click += (s, e) => { S.Rows[S.CurrentRow].Items.Add(NewFolder()); Apply(); Build(); };
            Page.Children.Add(add);
        }

        void BuildLayout()
        {
            Header("Tamanho e posição");
            SubHeader("Tamanho");
            // Largura: o valor em px só aparece quando "Fixa" está selecionada
            var wSlider = SliderControl(80, 3840, S.FixedWidth, " px", v => { S.FixedWidth = (int)v; Apply(false); }, 2);
            ((FrameworkElement)wSlider).Margin = new Thickness(0, 0, 12, 0);
            wSlider.Visibility = S.WidthMode == SizeMode.Fixed ? Visibility.Visible : Visibility.Collapsed;
            CardControl minW = null;
            var wCombo = Combo(new (SizeMode, string)[] { (SizeMode.Auto, "Automática"), (SizeMode.Fixed, "Fixa") }, S.WidthMode,
                v =>
                {
                    S.WidthMode = v;
                    wSlider.Visibility = v == SizeMode.Fixed ? Visibility.Visible : Visibility.Collapsed;
                    minW.Visibility = v == SizeMode.Auto ? Visibility.Visible : Visibility.Collapsed;
                    Apply(false);
                });
            wCombo.MinWidth = 150;
            var wRow = new StackPanel { Orientation = Orientation.Horizontal };
            wRow.Children.Add(wSlider); wRow.Children.Add(wCombo);
            Card("Largura", "Automática cresce conforme você adiciona atalhos.", SymbolRegular.ResizeLarge24, wRow);
            minW = Card("Largura mínima", "A barra nunca fica menor que isso.", SymbolRegular.ResizeLarge24, SliderControl(40, 2000, S.MinWidth, " px", v => { S.MinWidth = (int)v; Apply(false); }, 2));
            minW.Visibility = S.WidthMode == SizeMode.Auto ? Visibility.Visible : Visibility.Collapsed;

            // Altura: mesma ideia
            var hSlider = SliderControl(24, 400, S.FixedHeight, " px", v => { S.FixedHeight = (int)v; Apply(false); });
            ((FrameworkElement)hSlider).Margin = new Thickness(0, 0, 12, 0);
            hSlider.Visibility = S.HeightMode == SizeMode.Fixed ? Visibility.Visible : Visibility.Collapsed;
            CardControl minH = null;
            var hCombo = Combo(new (SizeMode, string)[] { (SizeMode.Auto, "Automática"), (SizeMode.Fixed, "Fixa") }, S.HeightMode,
                v =>
                {
                    S.HeightMode = v;
                    hSlider.Visibility = v == SizeMode.Fixed ? Visibility.Visible : Visibility.Collapsed;
                    minH.Visibility = v == SizeMode.Auto ? Visibility.Visible : Visibility.Collapsed;
                    Apply(false);
                });
            hCombo.MinWidth = 150;
            var hRow = new StackPanel { Orientation = Orientation.Horizontal };
            hRow.Children.Add(hSlider); hRow.Children.Add(hCombo);
            Card("Altura", "Automática se ajusta ao tamanho dos ícones.", SymbolRegular.ResizeLarge24, hRow);
            minH = Card("Altura mínima", "A barra nunca fica mais baixa que isso.", SymbolRegular.ResizeLarge24, SliderControl(24, 400, S.MinHeight, " px", v => { S.MinHeight = (int)v; Apply(false); }));
            minH.Visibility = S.HeightMode == SizeMode.Auto ? Visibility.Visible : Visibility.Collapsed;
            Card("Alinhamento dos ícones", "Onde os ícones ficam quando sobra espaço na barra.", SymbolRegular.TextAlignJustify24, Combo(new (ItemAlign, string)[] { (ItemAlign.Left, "Esquerda"), (ItemAlign.Center, "Centro"), (ItemAlign.Right, "Direita") }, S.Align,
                v => { S.Align = v; Apply(); }));

            SubHeader("Posição na tela");
            Card("Altura na tela", "0% = colada no topo, 100% = lá embaixo, perto da barra de tarefas.", SymbolRegular.ArrowDown24, SliderControl(0, 100, S.PositionY, "%", v => { S.PositionY = v; Apply(false); }, 0.5));
            Card("Posição horizontal", "0% = esquerda, 50% = centro, 100% = direita.", SymbolRegular.ArrowRight24, SliderControl(0, 100, S.PositionX, "%", v => { S.PositionX = v; Apply(false); }, 0.5));
            var screens = Forms.Screen.AllScreens.Select((s, i) => (s.DeviceName, "Monitor " + (i + 1) + (s.Primary ? " (principal)" : "") + "  •  " + s.Bounds.Width + "×" + s.Bounds.Height)).ToList();
            var cur = BarWindow.TargetScreen().DeviceName;
            Card("Monitor", null, SymbolRegular.Desktop24, Combo(screens, cur, v => { S.Monitor = v; Apply(false); }));
            Card("Onde a barra aparece", "\"Só no desktop\" deixa a barra atrás das janelas, como um widget.", SymbolRegular.Window24, Combo(new (BarLayer, string)[] { (BarLayer.DesktopOnly, "Só no desktop"), (BarLayer.AlwaysOnTop, "Sempre por cima das janelas") }, S.Layer,
                v => { S.Layer = v; Apply(false); }));
        }

        void BuildSystem()
        {
            Header("Sistema");
            Card("Tema do Lumo", "Cores das configurações, dos menus e das dicas. Automático segue o modo claro ou escuro do Windows.", SymbolRegular.DarkTheme24,
                Combo(new (AppThemeMode, string)[] { (AppThemeMode.Auto, "Automático (igual ao Windows)"), (AppThemeMode.Light, "Claro"), (AppThemeMode.Dark, "Escuro") },
                    S.AppTheme, v => { S.AppTheme = v; App.SaveSettings(); Theme.Apply(); }));
            Card("Iniciar com o Windows", "Abre o Lumo automaticamente quando você liga o PC.", SymbolRegular.Power24, Toggle(AutoStart.IsEnabled(), v => { S.StartWithWindows = v; AutoStart.Set(v); _saveTimer.Stop(); _saveTimer.Start(); }));
            Card("Ícone perto do relógio", "Ícone na bandeja do sistema para abrir as configurações ou sair.", SymbolRegular.Apps24, Toggle(S.TrayIcon, v => { S.TrayIcon = v; Apply(false); }));
            Card("Mostrar nome ao passar o mouse", null, SymbolRegular.Info24, Toggle(S.ShowTooltips, v => { S.ShowTooltips = v; Apply(); }));

            SubHeader("Atualizações");
            BuildUpdates();

            SubHeader("Outros");
            var folder = new Button { Content = "Abrir pasta" };
            folder.Click += (s, e) => { try { Process.Start("explorer.exe", "\"" + Store.Dir + "\""); } catch { } };
            Card("Pasta de configurações", Store.Dir, SymbolRegular.FolderOpen24, folder);

            var reset = new Button { Content = "Restaurar" };
            reset.Click += async (s, e) =>
            {
                var mb = new Wpf.Ui.Controls.MessageBox { Title = "Restaurar visual padrão", Content = "Volta todo o design, animações, tamanho e posição ao padrão. Seus atalhos e linhas continuam.", PrimaryButtonText = "Restaurar", CloseButtonText = "Cancelar" };
                if (await mb.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return;
                var fresh = new AppSettings();
                fresh.Rows = S.Rows;
                foreach (var r in fresh.Rows) r.Overridden.Clear();
                fresh.CurrentRow = S.CurrentRow;
                fresh.StartWithWindows = S.StartWithWindows;
                CopyInto(fresh, S);
                Apply(); Build();
            };
            Card("Restaurar visual padrão", null, SymbolRegular.ArrowReset24, reset);

            var quit = new Button { Content = "Sair do Lumo", Appearance = ControlAppearance.Danger };
            quit.Click += (s, e) => App.Current.Quit();
            Card("Fechar o Lumo", "A barra some até você abrir o Lumo de novo pelo Menu Iniciar.", SymbolRegular.Dismiss24, quit);

            var ver = typeof(App).Assembly.GetName().Version;
            Page.Children.Add(new TextBlock { Text = "Lumo " + ver.ToString(3), Opacity = 0.5, Margin = new Thickness(4, 16, 0, 0) });
        }

        void BuildUpdates()
        {
            var status = new InfoBar { IsClosable = false, IsOpen = false, Margin = new Thickness(0, 0, 0, 3) };
            void Say(string title, string msg, InfoBarSeverity sev) { status.Title = title; status.Message = msg; status.Severity = sev; status.IsOpen = true; }
            var progress = new ProgressBar { Height = 4, IsIndeterminate = true, Visibility = Visibility.Collapsed, Margin = new Thickness(4, 6, 4, 0) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            var check = new Button { Content = "Procurar atualizações", Icon = new SymbolIcon { Symbol = SymbolRegular.ArrowSync24 } };
            var install = new Button { Content = "Instalar", Icon = new SymbolIcon { Symbol = SymbolRegular.ArrowDown24 }, Appearance = ControlAppearance.Primary, Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
            actions.Children.Add(check); actions.Children.Add(install);
            Card("Lumo " + Updater.CurrentText, "Procura versões novas no GitHub do Lumo.", SymbolRegular.ArrowSync24, actions);
            Page.Children.Add(progress);
            Page.Children.Add(status);

            void ShowReady(UpdateInfo info)
            {
                install.Content = "Instalar " + info.Version.ToString(3);
                install.Visibility = Visibility.Visible;
                Say("Versão " + info.Version.ToString(3) + " pronta", "Clique em Instalar: o Lumo fecha, atualiza e abre de novo sozinho.", InfoBarSeverity.Success);
            }
            if (Updater.Ready != null) ShowReady(Updater.Ready);

            check.Click += async (s, e) =>
            {
                try
                {
                    check.IsEnabled = false; install.Visibility = Visibility.Collapsed;
                    progress.Visibility = Visibility.Visible;
                    Say("Procurando...", "Conferindo a versão mais nova no GitHub.", InfoBarSeverity.Informational);
                    var minWait = Task.Delay(700);
                    var (r, info) = await Updater.CheckAsync();
                    await minWait;
                    switch (r)
                    {
                        case Updater.Result.UpToDate: Say("Você já tem a versão mais nova", "Lumo " + Updater.CurrentText + " é a última versão lançada.", InfoBarSeverity.Success); break;
                        case Updater.Result.NoReleases: Say("Nenhuma versão encontrada", "Ainda não há versões publicadas no GitHub.", InfoBarSeverity.Warning); break;
                        case Updater.Result.Offline: Say("Sem conexão com o GitHub", "Confira a internet e tente de novo.", InfoBarSeverity.Error); break;
                        case Updater.Result.Found:
                            Say("Baixando a versão " + info.Version.ToString(3) + "...", "Isso leva alguns segundos.", InfoBarSeverity.Informational);
                            if (await Updater.DownloadAsync(info)) ShowReady(info);
                            else Say("Não foi possível baixar", "A versão " + info.Version.ToString(3) + " existe, mas o download falhou. Tente de novo mais tarde.", InfoBarSeverity.Error);
                            break;
                    }
                    progress.Visibility = Visibility.Collapsed;
                    check.IsEnabled = true;
                }
                catch (Exception ex)
                {
                    App.Log(ex);
                    progress.Visibility = Visibility.Collapsed; check.IsEnabled = true;
                    Say("Algo deu errado", ex.Message, InfoBarSeverity.Error);
                }
            };
            install.Click += (s, e) =>
            {
                if (Updater.Install()) Say("Instalando...", "O Lumo vai fechar e abrir de novo sozinho.", InfoBarSeverity.Informational);
                else Say("Instalação cancelada", "Clique em Instalar para tentar de novo.", InfoBarSeverity.Warning);
            };

            Card("Atualizar sozinho", "Quando sai uma versão nova, o Lumo baixa em segundo plano e avisa perto do relógio. É só clicar para atualizar.",
                SymbolRegular.ArrowDownload24, Toggle(S.AutoUpdate, v => { S.AutoUpdate = v; App.SaveSettings(); }));

            SubHeader("Notas de atualização");
            var latest = ReleaseNotes.All().FirstOrDefault();
            if (latest != null)
            {
                var list = new StackPanel();
                foreach (var item in latest.Items)
                {
                    var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
                    row.ColumnDefinitions.Add(new ColumnDefinition());
                    row.Children.Add(new TextBlock { Text = "•", Opacity = 0.6 });
                    var t = new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap };
                    Grid.SetColumn(t, 1);
                    row.Children.Add(t);
                    list.Children.Add(row);
                }
                var head = new TextBlock { Text = "Versão " + latest.Version + (latest.Version == Updater.CurrentText ? "  (instalada)" : ""), FontSize = 14 };
                Page.Children.Add(new CardExpander { Header = head, Icon = new SymbolIcon { Symbol = SymbolRegular.DocumentText24, FontSize = 20 }, Content = list, IsExpanded = true, Margin = new Thickness(0, 0, 0, 3) });
            }
            var link = new Button { Content = "Abrir o Lumo no GitHub", Icon = new SymbolIcon { Symbol = SymbolRegular.Open24 } };
            link.Click += (s, e) => { try { Process.Start(new ProcessStartInfo(Updater.RepoUrl + "/releases") { UseShellExecute = true }); } catch { } };
            Card("Notas de todas as versões", "Abre a página de versões do Lumo no GitHub, com o histórico completo.", SymbolRegular.History24, link);
        }

        static void CopyInto(AppSettings from, AppSettings to)
        {
            foreach (var p in typeof(AppSettings).GetProperties())
                if (p.CanWrite) p.SetValue(to, p.GetValue(from));
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lumo
{
    public enum BarTheme { Mica, MicaAlt, Acrylic, Glass, Frosted, Transparent, Solid }
    public enum BarLayer { DesktopOnly, AlwaysOnTop }
    public enum SizeMode { Auto, Fixed }
    public enum ItemAlign { Left, Center, Right }
    public enum DividerStyle { Gap, Line, Dot }
    public enum HoverAnim { None, Lift, Zoom, Magnify, Bounce, Wiggle, Glow, Pulse, Tilt }
    public enum ClickAnim { None, Press, Bounce, Ripple, Spin }
    public enum IntroAnim { None, Fade, SlideDown, SlideUp, Pop }
    public enum RowTransition { Slide, Fade, None }
    public enum ItemKind { App, Divider, Folder }
    public enum AppThemeMode { Auto, Light, Dark }
    public enum DotShape { Circle, Square, RoundedSquare, Diamond, Triangle, Star, Hexagon, Pill }

    public class BarItem
    {
        public ItemKind Kind { get; set; } = ItemKind.App;
        public string Path { get; set; } = "";
        public string Name { get; set; } = "";
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        // Só para pastas
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<BarItem> Children { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string FolderColor { get; set; }
        /// <summary>0 = usa o padrão geral.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int FolderCols { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int FolderRows { get; set; }

        [JsonIgnore] public bool IsFolder => Kind == ItemKind.Folder;
    }

    /// <summary>Tudo que pode ser personalizado por linha.</summary>
    public class BarStyle
    {
        public BarTheme Theme { get; set; } = BarTheme.Acrylic;
        public const string DefaultColor = "#202020";
        public string BackgroundColor { get; set; } = DefaultColor;
        public int Transparency { get; set; } = 45;          // 0 = opaco, 100 = totalmente transparente
        public int CornerRoundness { get; set; } = 40;       // % do raio máximo
        public bool ShowBorder { get; set; } = true;
        public int BorderOpacity { get; set; } = 18;

        public int IconSize { get; set; } = 40;
        public int IconSpacing { get; set; } = 14;
        public int Padding { get; set; } = 10;
        public bool HoverHighlight { get; set; } = true;

        public DividerStyle DividerStyle { get; set; } = DividerStyle.Gap;
        public int DividerWidth { get; set; } = 40;

        public HoverAnim Hover { get; set; } = HoverAnim.Lift;
        public int HoverIntensity { get; set; } = 50;   // 0..100
        public int AnimSpeed { get; set; } = 50;        // 0..100 (100 = mais rápido)
        public ClickAnim Click { get; set; } = ClickAnim.Press;

        public static readonly PropertyInfo[] Props = typeof(BarStyle).GetProperties(BindingFlags.Public | BindingFlags.Instance);

        public BarStyle Copy()
        {
            var c = new BarStyle();
            foreach (var p in Props) p.SetValue(c, p.GetValue(this));
            return c;
        }
    }

    public class BarRow
    {
        public string Name { get; set; } = "";
        public List<BarItem> Items { get; set; } = new List<BarItem>();
        /// <summary>Valores próprios desta linha (só valem os nomes que estão em Overridden).</summary>
        public BarStyle Style { get; set; } = new BarStyle();
        public HashSet<string> Overridden { get; set; } = new HashSet<string>();
    }

    public class AppSettings
    {
        public BarStyle Style { get; set; } = new BarStyle();
        public List<BarRow> Rows { get; set; } = new List<BarRow>();
        public int CurrentRow { get; set; } = 0;

        // Tamanho
        public SizeMode WidthMode { get; set; } = SizeMode.Auto;
        public int FixedWidth { get; set; } = 700;
        public int MinWidth { get; set; } = 160;
        public SizeMode HeightMode { get; set; } = SizeMode.Auto;
        public int FixedHeight { get; set; } = 60;
        public int MinHeight { get; set; } = 24;
        public ItemAlign Align { get; set; } = ItemAlign.Center;
        public bool SameWidthAllRows { get; set; } = true;

        // Posição
        public double PositionX { get; set; } = 50;   // 0..100 %
        public double PositionY { get; set; } = 3;    // 0..100 %
        public string Monitor { get; set; } = "";     // DeviceName; vazio = principal
        public BarLayer Layer { get; set; } = BarLayer.DesktopOnly;

        // Linhas / geral
        public bool ShowRowDots { get; set; } = true;
        public string DotColor { get; set; } = "#FFFFFF";
        public DotShape DotShape { get; set; } = DotShape.Circle;
        public int DotScale { get; set; } = 100;   // % do tamanho padrão
        public RowTransition RowTransition { get; set; } = RowTransition.Slide;
        public IntroAnim Intro { get; set; } = IntroAnim.Fade;
        public bool ShowTooltips { get; set; } = true;

        // Pastas
        public int FolderCols { get; set; } = 3;   // 1..7
        public int FolderDefaultsVersion { get; set; } = 0;
        public int FolderRows { get; set; } = 3;   // 1..5
        public const int MaxFolderCols = 7, MaxFolderRows = 5;

        public int ColsFor(BarItem f) => Math.Clamp(f.FolderCols > 0 ? f.FolderCols : FolderCols, 1, MaxFolderCols);
        public int RowsFor(BarItem f) => Math.Clamp(f.FolderRows > 0 ? f.FolderRows : FolderRows, 1, MaxFolderRows);

        /// <summary>Todos os itens, incluindo os que estão dentro de pastas.</summary>
        public IEnumerable<BarItem> AllItems() =>
            Rows.SelectMany(r => r.Items).SelectMany(i => i.IsFolder ? new[] { i }.Concat(i.Children ?? new List<BarItem>()) : new[] { i });

        /// <summary>A lista (linha ou pasta) que contém o item.</summary>
        public List<BarItem> ParentList(BarItem item)
        {
            foreach (var r in Rows)
            {
                if (r.Items.Contains(item)) return r.Items;
                foreach (var f in r.Items.Where(x => x.IsFolder))
                    if (f.Children != null && f.Children.Contains(item)) return f.Children;
            }
            return null;
        }

        // Sistema
        public bool StartWithWindows { get; set; } = false;
        public bool TrayIcon { get; set; } = true;
        public bool AutoUpdate { get; set; } = true;
        public AppThemeMode AppTheme { get; set; } = AppThemeMode.Auto;

        public BarStyle EffectiveStyle(int rowIndex)
        {
            var s = Style.Copy();
            if (rowIndex < 0 || rowIndex >= Rows.Count) return s;
            var row = Rows[rowIndex];
            foreach (var p in BarStyle.Props)
                if (row.Overridden.Contains(p.Name)) p.SetValue(s, p.GetValue(row.Style));
            return s;
        }

        public void EnsureRows()
        {
            Rows ??= new List<BarRow>();
            if (Rows.Count == 0) Rows.Add(new BarRow { Name = "Linha 1" });
            foreach (var r in Rows)
            {
                r.Items ??= new List<BarItem>(); r.Style ??= new BarStyle(); r.Overridden ??= new HashSet<string>();
                foreach (var f in r.Items.Where(x => x.IsFolder))
                {
                    f.Children ??= new List<BarItem>();
                    f.Children.RemoveAll(c => c == null || c.Kind != ItemKind.App);
                    f.FolderColor ??= FolderColors.Default;
                }
            }
            if (FolderDefaultsVersion < 1)
            {
                // o padrão das pastas passou de 4 × 3 para 3 × 3
                if (FolderCols == 4) FolderCols = 3;
                FolderDefaultsVersion = 1;
            }
            FolderCols = Math.Clamp(FolderCols, 1, MaxFolderCols);
            FolderRows = Math.Clamp(FolderRows, 1, MaxFolderRows);
            Style ??= new BarStyle();
            CurrentRow = Math.Clamp(CurrentRow, 0, Rows.Count - 1);
        }
    }

    public static class FolderColors
    {
        public const string Default = "#2B2B2B";
        public static readonly (string hex, string name)[] All =
        {
            ("#2B2B2B", "Grafite"), ("#FFFFFF", "Vidro"), ("#60A5FA", "Azul"), ("#22D3EE", "Ciano"), ("#34D399", "Verde"),
            ("#FACC15", "Amarelo"), ("#FB923C", "Laranja"), ("#F87171", "Vermelho"), ("#F472B6", "Rosa"),
            ("#A78BFA", "Roxo"),
        };
    }

    public static class Store
    {
        public static readonly string Dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lumo");
        public static readonly string ShortcutsDir = System.IO.Path.Combine(Dir, "Atalhos");
        public static readonly string FilePath = System.IO.Path.Combine(Dir, "config.json");

        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
                    if (s != null) { s.EnsureRows(); return s; }
                }
            }
            catch
            {
                try { File.Copy(FilePath, FilePath + ".bak", true); } catch { }
            }
            var n = new AppSettings();
            n.EnsureRows();
            return n;
        }

        public static void Save(AppSettings s)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
                File.Move(tmp, FilePath, true);
            }
            catch { }
        }
    }
}

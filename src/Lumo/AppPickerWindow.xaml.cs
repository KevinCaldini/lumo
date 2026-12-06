using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Lumo
{
    public class AppEntry : System.ComponentModel.INotifyPropertyChanged
    {
        public string Name { get; set; }
        public string Path { get; set; }
        ImageSource _icon;
        public ImageSource Icon { get => _icon; set { _icon = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Icon))); } }
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    }

    public partial class AppPickerWindow : Wpf.Ui.Controls.FluentWindow
    {
        public List<string> SelectedPaths { get; } = new List<string>();
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<AppEntry> _all = new List<AppEntry>();

        public static string KnownName(string path) => Names.TryGetValue(path, out var n) ? n : null;

        public AppPickerWindow()
        {
            InitializeComponent();
            Loaded += async (s, e) => await LoadApps();
            SearchBox.TextChanged += (s, e) => Filter();
            CancelBtn.Click += (s, e) => { DialogResult = false; };
            AddBtn.Click += (s, e) =>
            {
                foreach (AppEntry a in AppList.SelectedItems) SelectedPaths.Add(a.Path);
                DialogResult = true;
            };
            AppList.MouseDoubleClick += (s, e) =>
            {
                if (AppList.SelectedItems.Count > 0) { foreach (AppEntry a in AppList.SelectedItems) SelectedPaths.Add(a.Path); DialogResult = true; }
            };
            BrowseFile.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Escolha um programa ou atalho",
                    Filter = "Programas e atalhos|*.exe;*.lnk;*.url;*.bat;*.cmd|Todos os arquivos|*.*",
                    Multiselect = true
                };
                if (dlg.ShowDialog(this) == true) { SelectedPaths.AddRange(dlg.FileNames); DialogResult = true; }
            };
            BrowseFolder.Click += (s, e) =>
            {
                var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Escolha uma pasta", Multiselect = true };
                if (dlg.ShowDialog(this) == true) { SelectedPaths.AddRange(dlg.FolderNames); DialogResult = true; }
            };
        }

        void Filter()
        {
            var q = (SearchBox.Text ?? "").Trim();
            AppList.ItemsSource = string.IsNullOrEmpty(q) ? _all : _all.Where(a => a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        async Task LoadApps()
        {
            var tcs = new TaskCompletionSource<List<AppEntry>>();
            var th = new System.Threading.Thread(() => { try { tcs.SetResult(EnumerateApps()); } catch (Exception ex) { App.Log(ex); tcs.SetResult(new List<AppEntry>()); } });
            th.SetApartmentState(System.Threading.ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
            var raw = await tcs.Task;
            _all = raw.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            AppList.ItemsSource = _all;
            Loading.Visibility = Visibility.Collapsed;
            // carrega os ícones aos poucos para não travar
            foreach (var chunk in _all.Chunk(12))
            {
                foreach (var a in chunk) a.Icon = IconLoader.Load(a.Path, 32);
                await Task.Delay(1);
            }
        }

        static List<AppEntry> EnumerateApps()
        {
            var list = new List<AppEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Pasta "Aplicativos" do Windows (inclui apps da Microsoft Store e da Steam)
            try
            {
                var t = Type.GetTypeFromProgID("Shell.Application");
                dynamic shell = Activator.CreateInstance(t);
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic it in folder.Items())
                {
                    string name = it.Name;
                    string path = it.Path;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                    if (!seen.Add(name)) continue;
                    var full = "shell:AppsFolder\\" + path;
                    list.Add(new AppEntry { Name = name, Path = full });
                    lock (Names) Names[full] = name;
                }
            }
            catch (Exception ex) { App.Log(ex); }

            if (list.Count == 0)
            {
                var dirs = new[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                    Environment.GetFolderPath(Environment.SpecialFolder.StartMenu)
                };
                foreach (var d in dirs)
                {
                    try
                    {
                        foreach (var f in Directory.EnumerateFiles(d, "*.*", SearchOption.AllDirectories))
                        {
                            var ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
                            if (ext != ".lnk" && ext != ".url") continue;
                            var n = System.IO.Path.GetFileNameWithoutExtension(f);
                            if (n.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("desinstalar", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            if (!seen.Add(n)) continue;
                            list.Add(new AppEntry { Name = n, Path = f });
                        }
                    }
                    catch { }
                }
            }
            return list;
        }
    }
}

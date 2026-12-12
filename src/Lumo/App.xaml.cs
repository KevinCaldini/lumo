using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Forms = System.Windows.Forms;

namespace Lumo
{
    public partial class App : Application
    {
        public static AppSettings Settings { get; private set; }
        public static BarWindow Bar { get; private set; }
        static Mutex _mutex;
        Forms.NotifyIcon _tray;
        SettingsWindow _settingsWindow;
        const string PipeName = "Lumo.SingleInstance.Pipe";

        protected override void OnStartup(StartupEventArgs e)
        {
            _mutex = new Mutex(true, "Lumo.SingleInstance.Mutex", out bool isNew);
            if (!isNew)
            {
                // Já está aberto: pede para a instância existente abrir as configurações
                try
                {
                    using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                    client.Connect(1500);
                    using var w = new StreamWriter(client);
                    w.Write(e.Args.Length > 0 && e.Args[0] == "--startup" ? "noop" : "settings");
                }
                catch { }
                Shutdown();
                return;
            }

            base.OnStartup(e);
            DispatcherUnhandledException += (s, ex) => { ex.Handled = true; Log(ex.Exception); };

            bool firstRun = !File.Exists(Store.FilePath);
            Settings = Store.Load();
            Theme.Apply();
            Theme.Changed += () => { Bar?.ApplySettings(); FolderWindow.Current?.Refresh(); };

            Bar = new BarWindow();
            Bar.Show();

            SetupTray();
            ListenPipe();

            Store.Save(Settings);
            if (firstRun && !(e.Args.Length > 0 && e.Args[0] == "--startup"))
                OpenSettings();

            CheckUpdatesInBackground();
        }

        void SetupTray()
        {
            _tray = new Forms.NotifyIcon
            {
                Text = "Lumo",
                Visible = Settings.TrayIcon
            };
            try
            {
                var s = GetResourceStream(new Uri("pack://application:,,,/Assets/lumo.ico"))?.Stream;
                if (s != null) _tray.Icon = new System.Drawing.Icon(s);
            }
            catch { }
            _tray.MouseClick += (s, a) =>
            {
                if (a.Button == Forms.MouseButtons.Left) OpenSettings();
                else if (a.Button == Forms.MouseButtons.Right) ShowTrayMenu();
            };
        }

        void ShowTrayMenu()
        {
            var cm = new System.Windows.Controls.ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
            System.Windows.Controls.MenuItem Mi(string t, Wpf.Ui.Controls.SymbolRegular icon, Action a)
            {
                var mi = new System.Windows.Controls.MenuItem { Header = t, Icon = new Wpf.Ui.Controls.SymbolIcon { Symbol = icon } };
                mi.Click += (o, e) => a();
                return mi;
            }
            cm.Items.Add(Mi("Configurações", Wpf.Ui.Controls.SymbolRegular.Settings24, OpenSettings));
            cm.Items.Add(Mi(Bar.IsVisible ? "Esconder barra" : "Mostrar barra", Wpf.Ui.Controls.SymbolRegular.Eye24, ToggleBar));
            cm.Items.Add(new System.Windows.Controls.Separator());
            cm.Items.Add(Mi("Sair do Lumo", Wpf.Ui.Controls.SymbolRegular.Dismiss24, Quit));
            try { SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(Bar).Handle); } catch { }
            cm.IsOpen = true;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr h);

        async void CheckUpdatesInBackground()
        {
            Updater.RemoveOldToken();
            Updater.UpdateReady += info => Dispatcher.Invoke(() => AnnounceUpdate(info));
            if (!Settings.AutoUpdate) return;
            await Task.Delay(TimeSpan.FromSeconds(20));
            try { await Updater.BackgroundCheckAsync(); } catch { }
        }

        bool _balloonHooked;
        async void AnnounceUpdate(UpdateInfo info)
        {
            if (_tray == null) return;
            bool wasVisible = _tray.Visible;
            _tray.Visible = true;
            if (!_balloonHooked)
            {
                _balloonHooked = true;
                _tray.BalloonTipClicked += (s, a) => { if (Updater.Ready != null) Updater.Install(); };
            }
            _tray.ShowBalloonTip(10000, "Lumo " + info.Version.ToString(3) + " pronto", "Clique aqui para atualizar. Leva poucos segundos.", Forms.ToolTipIcon.Info);
            if (!wasVisible) { await Task.Delay(11000); _tray.Visible = Settings.TrayIcon; }
        }

        public void UpdateTray() { if (_tray != null) _tray.Visible = Settings.TrayIcon; }

        void ToggleBar()
        {
            if (Bar.IsVisible) Bar.Hide(); else { Bar.Show(); Bar.ApplySettings(); }
        }

        void ListenPipe()
        {
            Task.Run(async () =>
            {
                while (true)
                {
                    try
                    {
                        using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                        await server.WaitForConnectionAsync();
                        using var r = new StreamReader(server);
                        var msg = await r.ReadToEndAsync();
                        if (msg == "settings") Dispatcher.Invoke(OpenSettings);
                    }
                    catch { await Task.Delay(500); }
                }
            });
        }

        public void OpenSettings()
        {
            if (_settingsWindow == null)
            {
                _settingsWindow = new SettingsWindow();
                _settingsWindow.Closed += (s, a) => _settingsWindow = null;
                _settingsWindow.Show();
            }
            if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
        }

        public static new App Current => (App)Application.Current;

        public static void SaveSettings() => Store.Save(Settings);

        public void Quit()
        {
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            Store.Save(Settings);
            Shutdown();
        }

        public static void Log(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Store.Dir);
                File.AppendAllText(Path.Combine(Store.Dir, "erros.log"), DateTime.Now + "  " + ex + Environment.NewLine + Environment.NewLine);
            }
            catch { }
        }
    }
}

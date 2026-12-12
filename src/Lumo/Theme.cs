using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;

namespace Lumo
{
    /// <summary>Tema claro/escuro das janelas e menus do Lumo (Automático segue o Windows).</summary>
    public static class Theme
    {
        public static bool IsLight { get; private set; }
        public static event Action Changed;

        static bool _hooked;

        public static bool SystemIsLight()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return k?.GetValue("AppsUseLightTheme") is int v && v == 1;
            }
            catch { return false; }
        }

        public static void Apply()
        {
            var mode = App.Settings?.AppTheme ?? AppThemeMode.Auto;
            bool light = mode == AppThemeMode.Light || (mode == AppThemeMode.Auto && SystemIsLight());
            bool changed = light != IsLight;
            IsLight = light;

            // a barra é a MainWindow: o WPF-UI não pode mexer no fundo dela
            var main = Application.Current.MainWindow;
            Application.Current.MainWindow = null;
            try { ApplicationThemeManager.Apply(light ? ApplicationTheme.Light : ApplicationTheme.Dark, Wpf.Ui.Controls.WindowBackdropType.None, true); }
            finally { Application.Current.MainWindow = main; }

            var res = Application.Current.Resources;
            void Set(string key, Color c) { var b = new SolidColorBrush(c); b.Freeze(); res[key] = b; }
            if (light)
            {
                // texto cinza-escuro suave, nunca preto puro
                Set("TextFillColorPrimaryBrush", Color.FromRgb(0x2E, 0x2E, 0x2E));
                Set("TextFillColorSecondaryBrush", Color.FromRgb(0x5E, 0x5E, 0x5E));
                Set("TextFillColorTertiaryBrush", Color.FromRgb(0x80, 0x80, 0x80));
                Set("LumoNavHover", Color.FromArgb(0x0A, 0, 0, 0));
                Set("LumoNavSelected", Color.FromArgb(0x10, 0, 0, 0));
                Set("LumoHeaderCard", Color.FromArgb(0x0A, 0, 0, 0));
            }
            else
            {
                foreach (var k in new[] { "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush", "TextFillColorTertiaryBrush" })
                    if (res.Contains(k)) res.Remove(k);
                Set("LumoNavHover", Color.FromArgb(0x0F, 255, 255, 255));
                Set("LumoNavSelected", Color.FromArgb(0x15, 255, 255, 255));
                Set("LumoHeaderCard", Color.FromArgb(0x0A, 255, 255, 255));
            }

            foreach (Window w in Application.Current.Windows)
                if (w is Wpf.Ui.Controls.FluentWindow fw)
                    WindowBackgroundManager.UpdateBackground(fw, light ? ApplicationTheme.Light : ApplicationTheme.Dark, Wpf.Ui.Controls.WindowBackdropType.Mica);

            if (!_hooked)
            {
                _hooked = true;
                SystemEvents.UserPreferenceChanged += (s, e) =>
                {
                    if (e.Category != UserPreferenceCategory.General) return;
                    Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if ((App.Settings?.AppTheme ?? AppThemeMode.Auto) == AppThemeMode.Auto && SystemIsLight() != IsLight) Apply();
                    }));
                };
            }
            if (changed) Changed?.Invoke();
        }

        /// <summary>Contorno sutil (amostras de cor etc.) que aparece nos dois temas.</summary>
        public static Color Edge(byte a = 0x60) => IsLight ? Color.FromArgb((byte)(a * 0.7), 0, 0, 0) : Color.FromArgb(a, 255, 255, 255);

        /// <summary>Cor da barra: o grafite padrão vira claro no tema claro.</summary>
        public static string BarColor(string c) =>
            IsLight && string.Equals(c?.Trim(), BarStyle.DefaultColor, StringComparison.OrdinalIgnoreCase) ? "#F3F3F3" : c;

        /// <summary>Bolinhas: o branco padrão vira grafite no tema claro.</summary>
        public static string DotColor(string c) =>
            IsLight && string.Equals(c?.Trim(), "#FFFFFF", StringComparison.OrdinalIgnoreCase) ? "#3A3A3A" : c;
    }
}

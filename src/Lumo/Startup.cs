using System;
using Microsoft.Win32;

namespace Lumo
{
    internal static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "Lumo";

        public static void Set(bool enabled)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
                if (enabled)
                {
                    var exe = Environment.ProcessPath;
                    key.SetValue(Name, "\"" + exe + "\" --startup");
                }
                else key.DeleteValue(Name, false);
            }
            catch { }
        }

        public static bool IsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(Name) != null;
            }
            catch { return false; }
        }
    }
}

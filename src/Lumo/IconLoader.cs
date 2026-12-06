using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lumo
{
    internal static class IconLoader
    {
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx, cy; public SIZE(int x, int y) { cx = x; cy = y; } }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItemImageFactory ppv);

        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        [DllImport("gdi32.dll")]
        static extern int GetObject(IntPtr h, int c, ref BITMAP bmp);

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }

        [StructLayout(LayoutKind.Sequential)]
        struct DIBSECTION { public BITMAP dsBm; public BITMAPINFOHEADER dsBmih; public uint f0, f1, f2; public IntPtr dshSection; public int dsOffset; }

        [DllImport("gdi32.dll", EntryPoint = "GetObject")]
        static extern int GetDib(IntPtr h, int c, ref DIBSECTION ds);

        const int SIIGBF_BIGGERSIZEOK = 0x1;
        const int SIIGBF_ICONONLY = 0x4;

        public static ImageSource Load(string path, int size)
        {
            int px = Math.Max(32, Math.Min(256, size * 2));
            try
            {
                SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
                if (factory.GetImage(new SIZE(px, px), SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out IntPtr hbm) == 0 && hbm != IntPtr.Zero)
                {
                    try { return FromHBitmap(hbm); }
                    finally { DeleteObject(hbm); Marshal.ReleaseComObject(factory); }
                }
                Marshal.ReleaseComObject(factory);
            }
            catch { }

            try
            {
                using var ico = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (ico != null)
                {
                    var src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
            }
            catch { }
            return null;
        }

        // HBITMAP from the shell is 32bpp premultiplied BGRA, often bottom-up.
        static ImageSource FromHBitmap(IntPtr hbm)
        {
            var ds = new DIBSECTION();
            bool isDib = GetDib(hbm, Marshal.SizeOf<DIBSECTION>(), ref ds) == Marshal.SizeOf<DIBSECTION>();
            var bmp = ds.dsBm;
            if (!isDib) { bmp = new BITMAP(); GetObject(hbm, Marshal.SizeOf<BITMAP>(), ref bmp); }
            bool topDown = isDib && ds.dsBmih.biHeight < 0;
            if (bmp.bmBitsPixel == 32 && bmp.bmBits != IntPtr.Zero)
            {
                int w = bmp.bmWidth, h = Math.Abs(bmp.bmHeight), stride = bmp.bmWidthBytes;
                var buf = new byte[stride * h];
                Marshal.Copy(bmp.bmBits, buf, 0, buf.Length);
                // DIB sections from the shell are bottom-up: flip rows
                var flipped = buf;
                if (!topDown)
                {
                    flipped = new byte[buf.Length];
                    for (int y = 0; y < h; y++)
                        Buffer.BlockCopy(buf, y * stride, flipped, (h - 1 - y) * stride, stride);
                }
                bool anyAlpha = false;
                for (int i = 3; i < flipped.Length; i += 4) if (flipped[i] != 0) { anyAlpha = true; break; }
                if (!anyAlpha) for (int i = 3; i < flipped.Length; i += 4) flipped[i] = 255;
                // Alguns ícones vêm com alfa "reto" (não pré-multiplicado). Se algum canal de cor
                // for maior que o alfa, não pode ser pré-multiplicado: usa Bgra32 (evita borda branca).
                bool straight = false;
                for (int i = 0; i < flipped.Length; i += 4)
                {
                    byte al = flipped[i + 3];
                    if (flipped[i] > al || flipped[i + 1] > al || flipped[i + 2] > al) { straight = true; break; }
                }
                var src = BitmapSource.Create(w, h, 96, 96, straight ? PixelFormats.Bgra32 : PixelFormats.Pbgra32, null, flipped, stride);
                src.Freeze();
                return src;
            }
            var s = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            s.Freeze();
            return s;
        }

        public static string DisplayName(string path)
        {
            try
            {
                if (Directory.Exists(path)) return new DirectoryInfo(path).Name;
                var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".exe")
                {
                    var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
                    if (!string.IsNullOrWhiteSpace(info.FileDescription)) return info.FileDescription.Trim();
                }
                return System.IO.Path.GetFileNameWithoutExtension(path);
            }
            catch { return System.IO.Path.GetFileName(path); }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace Headroom
{
    internal sealed class GameArtResult
    {
        public string Url = "";
        public string Accent = "";
    }

    /// <summary>
    /// Extracts the real icon from a game executable (or a Steam cache image) and saves one
    /// small PNG per game under the Headroom data folder for the local art host.
    /// </summary>
    internal static class GameArt
    {
        private const int ArtSize = 128;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint PrivateExtractIcons(string szFileName, int nIconIndex, int cxIcon, int cyIcon, IntPtr[] phicon, uint[] piconid, uint nIcons, uint flags);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static readonly object _gate = new object();
        private static readonly Dictionary<string, GameArtResult> _cache = new Dictionary<string, GameArtResult>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] ImageExtensions = new string[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".ico" };

        public static string ArtRoot(string dataDir)
        {
            return Path.Combine(dataDir, "art");
        }

        public static GameArtResult Ensure(GameInfo game, string dataDir)
        {
            GameArtResult empty = new GameArtResult();
            if (game == null || string.IsNullOrEmpty(dataDir)) return empty;
            string source = FindSource(game);
            if (string.IsNullOrEmpty(source)) return empty;

            string ext = (Path.GetExtension(source) ?? "").ToLowerInvariant();
            if (ext != ".exe" && ext != ".dll" && ext != ".ico" && Array.IndexOf(ImageExtensions, ext) < 0) return empty;

            long ticks = 0;
            try { ticks = File.GetLastWriteTimeUtc(source).Ticks; } catch { return empty; }
            string key = source.ToLowerInvariant() + "|" + ticks;
            string rel = "games/" + GameLibrary.ShortHash(key) + ".png";
            string dir = Path.Combine(ArtRoot(dataDir), "games");
            string output = Path.Combine(dataDir, "art", rel.Replace('/', '\\'));
            string url = "https://art.headroom.local/" + rel;

            lock (_gate)
            {
                GameArtResult cached;
                if (_cache.TryGetValue(key, out cached) && File.Exists(output)) return cached;
                try
                {
                    Directory.CreateDirectory(dir);
                    string accent = "";
                    bool ok = ext == ".exe" || ext == ".dll"
                        ? ExtractFromExecutable(source, output, out accent)
                        : ConvertImage(source, ext, output, out accent);
                    if (!ok || !File.Exists(output))
                    {
                        _cache[key] = empty;
                        return empty;
                    }
                    GameArtResult result = new GameArtResult();
                    result.Url = url;
                    result.Accent = accent;
                    _cache[key] = result;
                    return result;
                }
                catch
                {
                    _cache[key] = empty;
                    return empty;
                }
            }
        }

        private static string FindSource(GameInfo game)
        {
            if (!string.IsNullOrEmpty(game.ArtSource) && File.Exists(game.ArtSource)) return game.ArtSource;
            if (!string.IsNullOrEmpty(game.ExePath) && File.Exists(game.ExePath)) return game.ExePath;
            if (!string.IsNullOrEmpty(game.LaunchTarget) && File.Exists(game.LaunchTarget)) return game.LaunchTarget;
            return "";
        }

        private static bool ExtractFromExecutable(string path, string output, out string accent)
        {
            accent = "";
            int[] sizes = new int[] { ArtSize, 96, 64, 48, 32 };
            foreach (int size in sizes)
            {
                IntPtr[] handles = new IntPtr[1];
                uint[] ids = new uint[1];
                uint count = 0;
                try { count = PrivateExtractIcons(path, 0, size, size, handles, ids, 1, 0); }
                catch { count = 0; }
                if (count > 0 && handles[0] != IntPtr.Zero)
                {
                    try
                    {
                        using (Icon icon = Icon.FromHandle(handles[0]))
                        using (Bitmap bmp = icon.ToBitmap())
                        {
                            bmp.Save(output, ImageFormat.Png);
                            accent = AccentFromBitmap(bmp);
                            return true;
                        }
                    }
                    catch { try { File.Delete(output); } catch { } }
                    finally { try { DestroyIcon(handles[0]); } catch { } }
                }
            }
            // Fallback: the shell's 32px icon.
            try
            {
                using (Icon icon = Icon.ExtractAssociatedIcon(path))
                {
                    if (icon == null) return false;
                    using (Bitmap bmp = icon.ToBitmap())
                    {
                        bmp.Save(output, ImageFormat.Png);
                        accent = AccentFromBitmap(bmp);
                        return true;
                    }
                }
            }
            catch { try { File.Delete(output); } catch { } return false; }
        }

        private static bool ConvertImage(string source, string ext, string output, out string accent)
        {
            accent = "";
            if (ext == ".ico")
            {
                try
                {
                    using (Icon icon = new Icon(source, ArtSize, ArtSize))
                    using (Bitmap bmp = icon.ToBitmap())
                    {
                        SaveResized(bmp, output);
                        accent = AccentFromBitmap(bmp);
                        return true;
                    }
                }
                catch { }
            }
            try
            {
                byte[] bytes = File.ReadAllBytes(source);
                using (MemoryStream ms = new MemoryStream(bytes))
                using (Image img = Image.FromStream(ms, true, true))
                {
                    using (Bitmap bmp = new Bitmap(ArtSize, ArtSize, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.Clear(Color.Transparent);
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = SmoothingMode.HighQuality;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            float scale = Math.Min((float)ArtSize / img.Width, (float)ArtSize / img.Height);
                            int w = Math.Max(1, (int)Math.Round(img.Width * scale));
                            int h = Math.Max(1, (int)Math.Round(img.Height * scale));
                            int x = (ArtSize - w) / 2;
                            int y = (ArtSize - h) / 2;
                            g.DrawImage(img, new Rectangle(x, y, w, h));
                        }
                        bmp.Save(output, ImageFormat.Png);
                        accent = AccentFromBitmap(bmp);
                        return true;
                    }
                }
            }
            catch { try { File.Delete(output); } catch { } return false; }
        }

        private static void SaveResized(Bitmap source, string output)
        {
            using (Bitmap bmp = new Bitmap(ArtSize, ArtSize, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    float scale = Math.Min((float)ArtSize / source.Width, (float)ArtSize / source.Height);
                    int w = Math.Max(1, (int)Math.Round(source.Width * scale));
                    int h = Math.Max(1, (int)Math.Round(source.Height * scale));
                    g.DrawImage(source, new Rectangle((ArtSize - w) / 2, (ArtSize - h) / 2, w, h));
                }
                bmp.Save(output, ImageFormat.Png);
            }
        }

        /// <summary>Picks a saturated accent color from the icon for the cover background.</summary>
        private static string AccentFromBitmap(Bitmap bmp)
        {
            try
            {
                int step = Math.Max(1, Math.Min(bmp.Width, bmp.Height) / 32);
                long sr = 0, sg = 0, sb = 0, sn = 0;
                long ar = 0, ag = 0, ab = 0, an = 0;
                for (int y = 0; y < bmp.Height; y += step)
                {
                    for (int x = 0; x < bmp.Width; x += step)
                    {
                        Color c = bmp.GetPixel(x, y);
                        if (c.A < 90) continue;
                        int max = Math.Max(c.R, Math.Max(c.G, c.B));
                        int min = Math.Min(c.R, Math.Min(c.G, c.B));
                        if (max < 35) continue;
                        ar += c.R; ag += c.G; ab += c.B; an++;
                        if (min > 225) continue; // ignore white backgrounds
                        if (max - min < 28) continue; // ignore gray edges
                        sr += c.R; sg += c.G; sb += c.B; sn++;
                    }
                }
                double r, g, b, n;
                if (sn > 0) { r = (double)sr / sn; g = (double)sg / sn; b = (double)sb / sn; n = sn; }
                else if (an > 0) { r = (double)ar / an; g = (double)ag / an; b = (double)ab / an; n = an; }
                else return "";

                double top = Math.Max(r, Math.Max(g, b));
                if (top < 110 && top > 1)
                {
                    double boost = Math.Min(2.1, 150.0 / top);
                    r *= boost; g *= boost; b *= boost;
                }
                int ri = (int)Math.Max(0, Math.Min(255, Math.Round(r)));
                int gi = (int)Math.Max(0, Math.Min(255, Math.Round(g)));
                int bi = (int)Math.Max(0, Math.Min(255, Math.Round(b)));
                return "#" + ri.ToString("x2") + gi.ToString("x2") + bi.ToString("x2");
            }
            catch { return ""; }
        }
    }
}

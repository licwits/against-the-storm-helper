param(
    [string]$MasterPath = ''
)

$ErrorActionPreference = 'Stop'
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Split-Path -Parent $scriptDir
$assetsDir = Join-Path $rootDir 'assets'
if (-not (Test-Path $assetsDir)) { New-Item -ItemType Directory -Path $assetsDir -Force | Out-Null }

if ([string]::IsNullOrEmpty($MasterPath)) {
    $MasterPath = Join-Path $assetsDir 'icon_master.png'
}
if (-not (Test-Path $MasterPath)) {
    throw ("Master icon image not found: " + $MasterPath)
}

Add-Type -ReferencedAssemblies 'System.Drawing' -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

public static class IconPacker
{
    private static Bitmap TrimAndSquareCrop(Bitmap src)
    {
        int w = src.Width;
        int h = src.Height;
        int minX = 0, minY = 0, maxX = w - 1, maxY = h - 1;

        // Detect near-white / near-empty uniform outer margins if present
        Func<Color, bool> isMargin = c => (c.A < 20) || (c.R > 242 && c.G > 242 && c.B > 242);
        bool topIsMargin = isMargin(src.GetPixel(4, 4)) && isMargin(src.GetPixel(w - 5, 4))
            && isMargin(src.GetPixel(4, h - 5)) && isMargin(src.GetPixel(w - 5, h - 5));

        if (topIsMargin)
        {
            minX = w; minY = h; maxX = 0; maxY = 0;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (!isMargin(src.GetPixel(x, y)))
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
            if (maxX <= minX || maxY <= minY) { minX = 0; minY = 0; maxX = w - 1; maxY = h - 1; }
        }

        int cw = maxX - minX + 1;
        int ch = maxY - minY + 1;
        int side = Math.Min(cw, ch);
        int ox = minX + (cw - side) / 2;
        int oy = minY + (ch - side) / 2;

        var sq = new Bitmap(side, side, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(sq))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, side, side), new Rectangle(ox, oy, side, side), GraphicsUnit.Pixel);
        }
        return sq;
    }

    private static Bitmap ResizeHighQuality(Bitmap src, int size)
    {
        var dst = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(dst))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.DrawImage(src, new Rectangle(0, 0, size, size), new Rectangle(0, 0, src.Width, src.Height), GraphicsUnit.Pixel);
        }
        return dst;
    }

    private static void ApplyRoundedSquareMaskAndRim(Bitmap bmp, bool drawRim)
    {
        int s = bmp.Width;
        float radius = s * 0.185f;
        float half = (s - 1) * 0.5f;
        float innerHalf = half - radius;

        var rect = new Rectangle(0, 0, s, s);
        var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            byte[] buf = new byte[stride * s];
            Marshal.Copy(data.Scan0, buf, 0, buf.Length);

            // Antique gold rim (#D9A84E)
            const float rimR = 217f, rimG = 168f, rimB = 78f;

            for (int y = 0; y < s; y++)
            {
                float dy = Math.Abs(y - half) - innerHalf;
                if (dy < 0f) dy = 0f;
                for (int x = 0; x < s; x++)
                {
                    float dx = Math.Abs(x - half) - innerHalf;
                    if (dx < 0f) dx = 0f;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy) - radius;

                    int idx = y * stride + x * 4;
                    float b = buf[idx];
                    float g = buf[idx + 1];
                    float r = buf[idx + 2];
                    float a = buf[idx + 3] / 255f;

                    // 1.2px smooth anti-aliased corner mask
                    float edgeAlpha = 1.0f;
                    if (dist >= 0.6f)
                        edgeAlpha = 0.0f;
                    else if (dist > -0.6f)
                        edgeAlpha = (0.6f - dist) / 1.2f;

                    if (drawRim && dist >= -Math.Max(1.6f, s * 0.015f) && dist <= -0.35f)
                    {
                        float rimStrength = 0.48f;
                        r = r * (1f - rimStrength) + rimR * rimStrength;
                        g = g * (1f - rimStrength) + rimG * rimStrength;
                        b = b * (1f - rimStrength) + rimB * rimStrength;
                    }

                    float outA = a * edgeAlpha;
                    buf[idx] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(b)));
                    buf[idx + 1] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(g)));
                    buf[idx + 2] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(r)));
                    buf[idx + 3] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(outA * 255f)));
                }
            }
            Marshal.Copy(buf, 0, data.Scan0, buf.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    public static void BuildMultiResIco(string masterPath, string outIcoPath, string outPng256Path, string outPreviewPath)
    {
        int[] sizes = new int[] { 256, 128, 64, 48, 32, 24, 16 };
        var frames = new Dictionary<int, Bitmap>();
        var pngBlobs = new List<byte[]>();

        using (var raw = new Bitmap(masterPath))
        using (var square = TrimAndSquareCrop(raw))
        using (var mid128 = ResizeHighQuality(square, 128))
        {
            foreach (int sz in sizes)
            {
                Bitmap frame;
                if (sz <= 48)
                    frame = ResizeHighQuality(mid128, sz); // Two-stage downsample for crisp small taskbar icons
                else if (sz == 128)
                    frame = ResizeHighQuality(square, 128);
                else
                    frame = ResizeHighQuality(square, sz);

                ApplyRoundedSquareMaskAndRim(frame, sz >= 24);
                frames[sz] = frame;

                if (sz == 256)
                    frame.Save(outPng256Path, ImageFormat.Png);

                using (var ms = new MemoryStream())
                {
                    frame.Save(ms, ImageFormat.Png);
                    pngBlobs.Add(ms.ToArray());
                }
            }
        }

        // Write standard Windows 32-bit RGBA PNG-in-ICO file directly
        using (var fs = new FileStream(outIcoPath, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs))
        {
            bw.Write((ushort)0); // Reserved
            bw.Write((ushort)1); // Type: ICO
            bw.Write((ushort)sizes.Length);

            uint offset = (uint)(6 + sizes.Length * 16);
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                byte dim = (sz >= 256) ? (byte)0 : (byte)sz;
                byte[] blob = pngBlobs[i];

                bw.Write(dim);            // Width
                bw.Write(dim);            // Height
                bw.Write((byte)0);        // ColorCount
                bw.Write((byte)0);        // Reserved
                bw.Write((ushort)1);      // Planes
                bw.Write((ushort)32);     // BitCount
                bw.Write((uint)blob.Length);
                bw.Write(offset);
                offset += (uint)blob.Length;
            }

            for (int i = 0; i < pngBlobs.Count; i++)
                bw.Write(pngBlobs[i]);
        }

        // Build Windows 11 dark-taskbar preview sheet (256 / 64 / 32 / 24)
        using (var sheet = new Bitmap(460, 300, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(255, 30, 34, 41));
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.SmoothingMode = SmoothingMode.HighQuality;

            g.DrawImage(frames[256], 20, 22, 256, 256);
            g.DrawImage(frames[64], 308, 40, 64, 64);
            g.DrawImage(frames[32], 324, 140, 32, 32);
            g.DrawImage(frames[24], 328, 204, 24, 24);
            g.DrawImage(frames[16], 332, 252, 16, 16);

            using (var font = new Font("Segoe UI", 11f, FontStyle.Regular))
            using (var br = new SolidBrush(Color.FromArgb(220, 228, 240)))
            {
                g.DrawString("64x64", font, br, 386, 62);
                g.DrawString("32x32", font, br, 386, 146);
                g.DrawString("24x24 (Taskbar)", font, br, 366, 206);
                g.DrawString("16x16", font, br, 386, 250);
            }
            sheet.Save(outPreviewPath, ImageFormat.Png);
        }

        foreach (var kv in frames) kv.Value.Dispose();
    }
}
'@

$outIco = Join-Path $assetsDir 'app.ico'
$outPng256 = Join-Path $assetsDir 'app_256.png'
$outPreview = Join-Path $assetsDir 'icon_preview_sheet.png'
[IconPacker]::BuildMultiResIco($MasterPath, $outIco, $outPng256, $outPreview)
Write-Host ("Generated ICO: " + $outIco + " (" + (Get-Item $outIco).Length + " bytes)") -ForegroundColor Green
Write-Host ("Generated PNG: " + $outPng256 + " (" + (Get-Item $outPng256).Length + " bytes)") -ForegroundColor Green
Write-Host ("Generated Preview: " + $outPreview) -ForegroundColor Green

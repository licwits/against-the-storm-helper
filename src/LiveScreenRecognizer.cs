using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace AtsHelper
{
    public enum RecognizedDialogKind
    {
        None = 0,
        Blueprints = 1,
        Cornerstones = 2,
        Orders = 3
    }

    public class RecognizedCard
    {
        public string Id { get; set; }
        public string TitleZh { get; set; }
        public string TitleEn { get; set; }
        public string DisplayTitle { get { return Loc.Pick(TitleZh, !string.IsNullOrEmpty(TitleEn) ? TitleEn : TitleZh); } }
        public double NormX { get; set; }
        public double NormY { get; set; }
        public double SelectBtnCenterY { get; set; }
        public int EditDistance { get; set; }
    }

    public class RecognizeResult
    {
        public bool SkippedUnchanged { get; set; }
        public RecognizedDialogKind DialogKind { get; set; }
        public List<RecognizedCard> Cards { get; set; }
        public double SelectRowCenterY { get; set; }
        public double BottomActionRowY { get; set; }
        public int RawLinesCount { get; set; }
        public long ElapsedMs { get; set; }
        public string ErrorMessage { get; set; }
        public List<string> DebugLines { get; set; }

        public RecognizeResult()
        {
            Cards = new List<RecognizedCard>();
            DebugLines = new List<string>();
        }

        public string Signature
        {
            get
            {
                if (DialogKind == RecognizedDialogKind.None || Cards.Count == 0) return "";
                return DialogKind.ToString() + ":" + string.Join("|", Cards.Select(c => c.Id));
            }
        }
    }

    internal class OcrLineBox
    {
        public string Text { get; set; }
        public string Clean { get; set; }
        public double NormX { get; set; }
        public double NormY { get; set; }
        public double NormMaxX { get; set; }
        public double NormMaxY { get; set; }
        public double NormCenterX { get; set; }
        public double NormCenterY { get; set; }
    }

    public class LiveScreenRecognizer
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        private readonly object _syncLock = new object();
        private OcrEngine _ocrZh;
        private OcrEngine _ocrEn;
        private bool _ocrTriedInit = false;
        private ulong _lastHash = 0;
        private bool _hasLastHash = false;
        private bool _needsSettleVerify = false;
        private bool _lastResultWasEmpty = true;

        private static readonly char[] NoiseChars = new char[]
        {
            ' ', '\t', '\r', '\n', '　',
            '·', '•', '。', '《', '》', '〈', '〉', '(', ')', '（', '）',
            '[', ']', '【', '】', '—', '–', '-', '_', ':', '：', ',', '，',
            '.', '!', '！', '?', '？', '"', '\'', '“', '”', '‘', '’',
            '|', '/', '\\', ';', '；', '+', '*', '~', '～', '`', '^'
        };

        private static readonly string[] EnglishBoilerplate = new string[]
        {
            "canproduce", "rainengine", "drizzlewater", "clearancewater", "stormwater",
            "objective", "rewards", "reward", "pick", "choose", "select",
            "decline", "reroll", "skip", "thequeensenvoy", "queensenvoy",
            "reputationbonus", "chooseacornerstone", "chooseanorder", "forsakenaltar"
        };

        private OcrEngine EnsureOcrEngine()
        {
            if (!_ocrTriedInit)
            {
                _ocrTriedInit = true;
                try
                {
                    var zhLang = new Language("zh-Hans-CN");
                    if (OcrEngine.IsLanguageSupported(zhLang))
                        _ocrZh = OcrEngine.TryCreateFromLanguage(zhLang);
                }
                catch { }

                try
                {
                    var enLang = new Language("en-US");
                    if (OcrEngine.IsLanguageSupported(enLang))
                        _ocrEn = OcrEngine.TryCreateFromLanguage(enLang);
                }
                catch { }

                if (_ocrEn == null)
                {
                    try
                    {
                        foreach (var l in OcrEngine.AvailableRecognizerLanguages)
                        {
                            if (l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                            {
                                _ocrEn = OcrEngine.TryCreateFromLanguage(l);
                                if (_ocrEn != null) break;
                            }
                        }
                    }
                    catch { }
                }

                if (_ocrZh == null && _ocrEn == null)
                {
                    try { _ocrZh = OcrEngine.TryCreateFromUserProfileLanguages(); }
                    catch { }
                }
            }

            return Loc.IsEn ? (_ocrEn ?? _ocrZh) : (_ocrZh ?? _ocrEn);
        }

        private OcrEngine GetAltOcrEngine(OcrEngine primary)
        {
            OcrEngine alt = Loc.IsEn ? _ocrZh : _ocrEn;
            return (alt != null && alt != primary) ? alt : null;
        }

        public static string AsciiSkeleton(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            var sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char ch = input[i];
                if (ch >= 'A' && ch <= 'Z') ch = (char)(ch + 32);
                if (ch == '0') ch = 'o';
                else if (ch == '1' || ch == 'l') ch = 'i';
                if ((ch >= 'a' && ch <= 'z') || (ch >= '2' && ch <= '9'))
                    sb.Append(ch);
            }
            return sb.ToString();
        }

        private static bool IsEnglishBoilerplate(string cleanLower)
        {
            if (string.IsNullOrEmpty(cleanLower)) return false;
            for (int i = 0; i < EnglishBoilerplate.Length; i++)
            {
                if (cleanLower == EnglishBoilerplate[i] || (cleanLower.Length >= 10 && cleanLower.StartsWith(EnglishBoilerplate[i])))
                    return true;
            }
            return false;
        }

        private static bool IsSelectButtonText(string c)
        {
            if (string.IsNullOrEmpty(c)) return false;
            if (c == "选择" || (c.Length <= 4 && c.EndsWith("选择"))) return true;
            string sk = AsciiSkeleton(c);
            return sk == "pick" || sk == "choose" || sk == "seiect";
        }

        private static bool IsUtilityActionText(string c)
        {
            if (string.IsNullOrEmpty(c)) return false;
            if (c == "拒绝" || c.StartsWith("重选") || c == "跳过") return true;
            string sk = AsciiSkeleton(c);
            return sk == "deciine" || sk.StartsWith("reroii") || sk == "skip";
        }

        private static bool ContainsCjk(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] >= '\u4e00' && s[i] <= '\u9fff') return true;
            }
            return false;
        }

        private static List<OcrLineBox> BuildCandidateSpans(List<OcrLineBox> lines, double minY, double maxY, double minX, double maxX)
        {
            var filtered = new List<OcrLineBox>();
            foreach (var ln in lines)
            {
                if (ln.NormY < minY || ln.NormY > maxY) continue;
                if (ln.NormCenterX < minX || ln.NormCenterX > maxX) continue;
                filtered.Add(ln);
            }

            var spans = new List<OcrLineBox>(filtered);
            for (int i = 0; i < filtered.Count; i++)
            {
                var a = filtered[i];
                if (ContainsCjk(a.Clean) || a.Clean.Length < 2 || a.Clean.Length > 26) continue;
                for (int j = 0; j < filtered.Count; j++)
                {
                    if (i == j) continue;
                    var b = filtered[j];
                    if (ContainsCjk(b.Clean) || b.Clean.Length < 2 || b.Clean.Length > 26) continue;
                    double dy = b.NormY - a.NormY;
                    if (dy >= 0.015 && dy <= 0.068 && Math.Abs(a.NormCenterX - b.NormCenterX) <= 0.045)
                    {
                        spans.Add(new OcrLineBox
                        {
                            Text = a.Text + " " + b.Text,
                            Clean = a.Clean + b.Clean,
                            NormX = Math.Min(a.NormX, b.NormX),
                            NormY = a.NormY,
                            NormMaxX = Math.Max(a.NormMaxX, b.NormMaxX),
                            NormMaxY = b.NormMaxY,
                            NormCenterX = (a.NormCenterX + b.NormCenterX) * 0.5,
                            NormCenterY = a.NormCenterY
                        });
                    }
                }
            }
            return spans;
        }

        private static int MatchNameDistance(string candClean, string zhName, string enName)
        {
            if (string.IsNullOrEmpty(candClean)) return 99;
            string cl = candClean.ToLowerInvariant();
            string candSkel = AsciiSkeleton(candClean);

            if (!string.IsNullOrEmpty(zhName))
            {
                string zn = CleanText(zhName);
                if (zn.Length >= 2)
                {
                    if (candClean == zn) return 0;
                    if (ContainsCjk(candClean) && zn.Length >= 4 && candClean.Length >= zn.Length - 1 && candClean.Length <= zn.Length + 2)
                    {
                        int dz = Levenshtein(candClean, zn);
                        if (dz <= 1) return dz;
                    }
                }
            }

            if (!string.IsNullOrEmpty(enName) && candSkel.Length >= 3)
            {
                string enClean = CleanText(enName).ToLowerInvariant();
                if (enClean.Length >= 2 && cl == enClean) return 0;

                string targetSkel = AsciiSkeleton(enName);
                if (targetSkel.Length >= 4)
                {
                    if (candSkel == targetSkel) return 0;
                    if (targetSkel.Length >= 6 && Math.Abs(candSkel.Length - targetSkel.Length) <= 5)
                    {
                        bool cjkCorruptedEn = ContainsCjk(candClean) && candSkel.Length >= 8 && targetSkel.Length >= 10;
                        int maxD = targetSkel.Length >= 14
                            ? Math.Min(5, targetSkel.Length / 4)
                            : (targetSkel.Length >= 11 ? Math.Min(4, targetSkel.Length / 5) : (cjkCorruptedEn ? 3 : 1));
                        bool prefixOk = cjkCorruptedEn
                            ? candSkel.Substring(0, 2) == targetSkel.Substring(0, 2)
                            : (targetSkel.Length < 11 || candSkel.Substring(0, Math.Min(4, candSkel.Length)) == targetSkel.Substring(0, 4));
                        if (prefixOk)
                        {
                            int de = Levenshtein(candSkel, targetSkel);
                            if (de <= maxD) return de;
                        }
                    }
                }
            }

            return 99;
        }

        public RecognizeResult CaptureAndRecognize(IntPtr gameHwnd, IntPtr helperHwnd, bool helperVisible, GameDatabase db, bool forceScan)
        {
            var result = new RecognizeResult();
            if (gameHwnd == IntPtr.Zero || !IsWindowVisible(gameHwnd) || IsIconic(gameHwnd))
            {
                result.SkippedUnchanged = true;
                return result;
            }

            RECT gameRect;
            if (!GetWindowRect(gameHwnd, out gameRect))
            {
                result.SkippedUnchanged = true;
                return result;
            }

            int gw = gameRect.Right - gameRect.Left;
            int gh = gameRect.Bottom - gameRect.Top;
            if (gw < 320 || gh < 200)
            {
                result.SkippedUnchanged = true;
                return result;
            }

            // Crop to central modal dialog region at 1:1 native pixel resolution (cuts DWM/BMP cost ~40% with zero OCR loss)
            int cropX = (int)(gw * 0.12);
            int cropY = (int)(gh * 0.02);
            int cropW = Math.Min(gw - cropX, Math.Max(200, (int)(gw * 0.68)));
            int cropH = Math.Min(gh - cropY, Math.Max(160, (int)(gh * 0.94)));

            Rectangle maskRect = Rectangle.Empty;
            if (helperVisible && helperHwnd != IntPtr.Zero)
            {
                RECT hRect;
                if (GetWindowRect(helperHwnd, out hRect))
                {
                    int mx = hRect.Left - (gameRect.Left + cropX) - 8;
                    int my = hRect.Top - (gameRect.Top + cropY) - 8;
                    int mw = (hRect.Right - hRect.Left) + 16;
                    int mh = (hRect.Bottom - hRect.Top) + 16;
                    var raw = new Rectangle(mx, my, mw, mh);
                    raw.Intersect(new Rectangle(0, 0, cropW, cropH));
                    if (raw.Width > 0 && raw.Height > 0)
                        maskRect = raw;
                }
            }

            using (var bmp = new Bitmap(cropW, cropH, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(gameRect.Left + cropX, gameRect.Top + cropY, 0, 0, new System.Drawing.Size(cropW, cropH), CopyPixelOperation.SourceCopy);
                    if (!maskRect.IsEmpty)
                    {
                        g.FillRectangle(Brushes.Black, maskRect);
                    }
                }

                ulong hash = ComputeSampleHash(bmp, maskRect);
                lock (_syncLock)
                {
                    if (!forceScan && _hasLastHash && hash == _lastHash)
                    {
                        if (_needsSettleVerify && _lastResultWasEmpty)
                        {
                            // Run one settle verification OCR in case the previous frame was mid-fade-in
                            _needsSettleVerify = false;
                        }
                        else
                        {
                            result.SkippedUnchanged = true;
                            return result;
                        }
                    }
                    else
                    {
                        _lastHash = hash;
                        _hasLastHash = true;
                        _needsSettleVerify = !forceScan;
                    }
                }

                var ocrRes = RecognizeFromCroppedBitmap(bmp, db, cropX, cropY, gw, gh);
                lock (_syncLock)
                {
                    _lastResultWasEmpty = (ocrRes.DialogKind == RecognizedDialogKind.None || ocrRes.Cards.Count == 0);
                }
                return ocrRes;
            }
        }

        private static ulong ComputeSampleHash(Bitmap bmp, Rectangle maskRect)
        {
            const int cols = 28;
            const int rows = 18;
            int w = bmp.Width;
            int h = bmp.Height;

            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                ulong hash = 14695981039346656037UL;
                int stride = data.Stride;
                byte[] rowBuf = new byte[w * 4];

                int xStart = (int)(w * 0.05);
                int xEnd = (int)(w * 0.95);
                int yStart = (int)(h * 0.04);
                int yEnd = (int)(h * 0.96);

                for (int r = 0; r < rows; r++)
                {
                    int py = yStart + (int)((yEnd - yStart) * (r + 0.5) / rows);
                    if (py < 0) py = 0;
                    if (py >= h) py = h - 1;

                    IntPtr rowPtr = new IntPtr(data.Scan0.ToInt64() + (long)py * stride);
                    Marshal.Copy(rowPtr, rowBuf, 0, w * 4);

                    for (int c = 0; c < cols; c++)
                    {
                        int px = xStart + (int)((xEnd - xStart) * (c + 0.5) / cols);
                        if (px < 0) px = 0;
                        if (px >= w) px = w - 1;

                        if (!maskRect.IsEmpty && maskRect.Contains(px, py))
                            continue;

                        int off = px * 4;
                        byte b = (byte)(rowBuf[off] >> 2);
                        byte gr = (byte)(rowBuf[off + 1] >> 2);
                        byte rd = (byte)(rowBuf[off + 2] >> 2);

                        hash ^= b; hash *= 1099511628211UL;
                        hash ^= gr; hash *= 1099511628211UL;
                        hash ^= rd; hash *= 1099511628211UL;
                    }
                }
                return hash;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        public RecognizeResult RecognizeFromBitmap(Bitmap bmp, GameDatabase db)
        {
            return RecognizeFromCroppedBitmap(bmp, db, 0, 0, bmp != null ? bmp.Width : 0, bmp != null ? bmp.Height : 0);
        }

        public RecognizeResult RecognizeFromCroppedBitmap(Bitmap bmp, GameDatabase db, int offsetX, int offsetY, int fullW, int fullH)
        {
            var sw = Stopwatch.StartNew();
            var result = new RecognizeResult();

            if (bmp == null || db == null)
            {
                result.ErrorMessage = "Empty bitmap or database";
                return result;
            }

            try
            {
                OcrResult ocrRes;
                OcrEngine altEngine = null;
                lock (_syncLock)
                {
                    var engine = EnsureOcrEngine();
                    if (engine == null)
                    {
                        result.ErrorMessage = "Windows OCR language engine unavailable";
                        return result;
                    }
                    altEngine = GetAltOcrEngine(engine);

                    byte[] bmpBytes;
                    using (var ms = new MemoryStream())
                    {
                        bmp.Save(ms, ImageFormat.Bmp);
                        bmpBytes = ms.ToArray();
                    }

                    using (var ras = new InMemoryRandomAccessStream())
                    {
                        using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
                        {
                            writer.WriteBytes(bmpBytes);
                            AwaitWinRtUInt(writer.StoreAsync());
                            AwaitWinRtBool(writer.FlushAsync());
                        }
                        ras.Seek(0);

                        BitmapDecoder decoder = AwaitWinRt(BitmapDecoder.CreateAsync(ras));
                        using (SoftwareBitmap softBmp = AwaitWinRt(decoder.GetSoftwareBitmapAsync()))
                        {
                            ocrRes = AwaitWinRt(engine.RecognizeAsync(softBmp));
                            var lines = ExtractLines(ocrRes, offsetX, offsetY, fullW, fullH);
                            result.RawLinesCount = lines.Count;
                            ClassifyAndMatch(lines, db, result);

                            // If dual Windows OCR packs (zh-Hans-CN & en-US) are installed and primary found no modal, retry once with the alternate pack
                            if (result.DialogKind == RecognizedDialogKind.None && altEngine != null)
                            {
                                var altOcr = AwaitWinRt(altEngine.RecognizeAsync(softBmp));
                                var altLines = ExtractLines(altOcr, offsetX, offsetY, fullW, fullH);
                                var altResult = new RecognizeResult();
                                ClassifyAndMatch(altLines, db, altResult);
                                if (altResult.DialogKind != RecognizedDialogKind.None && altResult.Cards.Count > 0)
                                {
                                    result.DialogKind = altResult.DialogKind;
                                    result.Cards = altResult.Cards;
                                    result.SelectRowCenterY = altResult.SelectRowCenterY;
                                    result.BottomActionRowY = altResult.BottomActionRowY;
                                    result.RawLinesCount = altLines.Count;
                                    result.DebugLines = altResult.DebugLines;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
            }

            sw.Stop();
            result.ElapsedMs = sw.ElapsedMilliseconds;
            return result;
        }

        private static T AwaitWinRt<T>(IAsyncOperation<T> op)
        {
            if (op.Status == AsyncStatus.Completed) return op.GetResults();
            using (var ev = new ManualResetEvent(false))
            {
                op.Completed = (info, status) => { ev.Set(); };
                ev.WaitOne(10000);
            }
            if (op.Status == AsyncStatus.Error && op.ErrorCode != null)
                throw op.ErrorCode;
            return op.GetResults();
        }

        private static uint AwaitWinRtUInt(IAsyncOperation<uint> op)
        {
            return AwaitWinRt<uint>(op);
        }

        private static bool AwaitWinRtBool(IAsyncOperation<bool> op)
        {
            return AwaitWinRt<bool>(op);
        }

        private static List<OcrLineBox> ExtractLines(OcrResult ocrRes, int offsetX, int offsetY, int fullW, int fullH)
        {
            var list = new List<OcrLineBox>();
            if (ocrRes == null || ocrRes.Lines == null) return list;

            double fw = Math.Max(1.0, fullW);
            double fh = Math.Max(1.0, fullH);

            foreach (var line in ocrRes.Lines)
            {
                if (line.Words == null || line.Words.Count == 0) continue;

                // Split merged cross-column text chunks (common with zh-Hans-CN OCR on English multi-card modals)
                var segments = new List<List<OcrWord>>();
                var curSeg = new List<OcrWord>();
                double prevRight = 0;
                double avgH = 18.0;
                foreach (var w in line.Words)
                {
                    if (w.BoundingRect.Height > 0) avgH = w.BoundingRect.Height;
                    if (curSeg.Count > 0)
                    {
                        double gap = w.BoundingRect.X - prevRight;
                        if (gap > Math.Max(avgH * 1.9, fw * 0.032))
                        {
                            segments.Add(curSeg);
                            curSeg = new List<OcrWord>();
                        }
                    }
                    curSeg.Add(w);
                    double right = w.BoundingRect.X + w.BoundingRect.Width;
                    if (right > prevRight || curSeg.Count == 1) prevRight = right;
                }
                if (curSeg.Count > 0) segments.Add(curSeg);

                foreach (var seg in segments)
                {
                    var sb = new StringBuilder();
                    double minX = double.MaxValue, minY = double.MaxValue, maxX = 0, maxY = 0;
                    foreach (var w in seg)
                    {
                        sb.Append(w.Text);
                        var br = w.BoundingRect;
                        if (br.X < minX) minX = br.X;
                        if (br.Y < minY) minY = br.Y;
                        if (br.X + br.Width > maxX) maxX = br.X + br.Width;
                        if (br.Y + br.Height > maxY) maxY = br.Y + br.Height;
                    }
                    if (sb.Length == 0 || minX == double.MaxValue) continue;

                    string raw = sb.ToString();
                    string clean = CleanText(raw);
                    if (clean.Length == 0) continue;

                    list.Add(new OcrLineBox
                    {
                        Text = raw,
                        Clean = clean,
                        NormX = (minX + offsetX) / fw,
                        NormY = (minY + offsetY) / fh,
                        NormMaxX = (maxX + offsetX) / fw,
                        NormMaxY = (maxY + offsetY) / fh,
                        NormCenterX = (((minX + maxX) * 0.5) + offsetX) / fw,
                        NormCenterY = (((minY + maxY) * 0.5) + offsetY) / fh
                    });
                }
            }
            return list;
        }

        public static string CleanText(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            var sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char ch = input[i];
                if (Array.IndexOf(NoiseChars, ch) >= 0) continue;
                sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        private static bool IsHudEdgeNoise(OcrLineBox ln)
        {
            // Top resource/speed bar
            if (ln.NormY < 0.025) return true;
            // Top-right persistent order tracker HUD & active order progress list
            if (ln.NormX >= 0.79 && ln.NormY <= 0.55) return true;
            // Top-left species portraits & HUD icon buttons/tooltips
            if (ln.NormMaxX <= 0.13 || (ln.NormCenterX < 0.16 && ln.NormY < 0.25)) return true;
            return false;
        }

        private static void ClassifyAndMatch(List<OcrLineBox> lines, GameDatabase db, RecognizeResult result)
        {
            // Filter out persistent HUD edges so "指令" / "女王指令" never hijack real selection modals.
            var dialogLines = new List<OcrLineBox>();
            foreach (var ln in lines)
            {
                bool hud = IsHudEdgeNoise(ln);
                result.DebugLines.Add((hud ? "[HUD] " : "") + "[" + ln.NormX.ToString("0.00") + "," + ln.NormY.ToString("0.00") + "] " + ln.Clean);
                if (!hud) dialogLines.Add(ln);
            }

            bool titleBp = false, titleCs = false, titleOrderPick = false;
            bool bodyBp = false, bodyCs = false, bodyOrderPick = false;
            int bpCueCount = 0;
            var goalCenters = new List<double>();
            var rewardCenters = new List<double>();
            int selectBtnCount = 0;

            foreach (var ln in dialogLines)
            {
                string c = ln.Clean;
                string cl = c.ToLowerInvariant();
                if (ln.NormY >= 0.025 && ln.NormY <= 0.26 && ln.NormCenterX >= 0.18 && ln.NormCenterX <= 0.78 && c.Length <= 26 && !c.Contains("女王的特使") && !cl.Contains("queensenvoy"))
                {
                    if (c.Contains("声望奖励") || cl.Contains("reputationbonus") || cl.Contains("chooseblueprint"))
                        titleBp = true;
                    else if (c.Contains("选择一块基石") || c.Contains("被遗弃的祭坛") || cl.Contains("chooseacornerstone") || cl.Contains("forsakenaltar"))
                        titleCs = true;
                    else if (c.Contains("选择一个指令") || c.Contains("选择指令") || cl.Contains("chooseanorder"))
                        titleOrderPick = true;
                }
                if (ln.NormY >= 0.08 && ln.NormY <= 0.38 && ln.NormX >= 0.14 && ln.NormX <= 0.76)
                {
                    if (c.Contains("可用蓝图中选择一个") || c.Contains("你的声望增长了") || cl.Contains("yourrenown") || cl.Contains("availableblueprints") || cl.Contains("essentialblueprints"))
                        bodyBp = true;
                    if (c.Contains("提供了一块基石") || c.Contains("收下这块基石") || c.Contains("被弃之神的女祭司") || cl.Contains("cornerstone") || cl.Contains("priestessoftheforsaken"))
                        bodyCs = true;
                    if (c.Contains("下达了新指令") || c.Contains("剩下的将被送往其他定居点") || cl.Contains("sendsyouneworders") || cl.Contains("othersettlements"))
                        bodyOrderPick = true;
                }
                if (c.Contains("可生产") || c.Contains("雨发动机") || cl.Contains("canproduce") || cl.Contains("rainengine"))
                    bpCueCount++;
                if ((c == "目标" || cl == "objective") && ln.NormCenterX >= 0.14 && ln.NormCenterX <= 0.78)
                    goalCenters.Add(ln.NormCenterX);
                if ((c == "奖励" || cl == "rewards" || cl == "reward") && ln.NormCenterX >= 0.14 && ln.NormCenterX <= 0.78)
                    rewardCenters.Add(ln.NormCenterX);
                if (ln.NormY >= 0.60 && IsSelectButtonText(c))
                    selectBtnCount++;
            }

            // 1. Blueprints (never blocked by stray "指令" HUD text)
            if (titleBp || bodyBp || bpCueCount >= 2)
            {
                var bps = MatchBuildings(dialogLines, db);
                if (bps.Count >= 2 || ((titleBp || bodyBp) && bps.Count >= 1 && bpCueCount >= 1))
                {
                    result.DialogKind = RecognizedDialogKind.Blueprints;
                    result.Cards = bps;
                    AttachButtonGeometry(dialogLines, result);
                    return;
                }
            }

            // 2. Cornerstones
            if (titleCs || bodyCs)
            {
                var effs = MatchEffects(dialogLines, db);
                if (effs.Count >= 1)
                {
                    result.DialogKind = RecognizedDialogKind.Cornerstones;
                    result.Cards = effs;
                    AttachButtonGeometry(dialogLines, result);
                    return;
                }
            }

            // 3. Orders pick modal
            if (titleOrderPick || bodyOrderPick || (goalCenters.Count >= 2 && rewardCenters.Count >= 2 && selectBtnCount >= 1))
            {
                var colCenters = new List<double>();
                colCenters.AddRange(goalCenters);
                colCenters.AddRange(rewardCenters);
                var ords = MatchOrders(dialogLines, db, colCenters);
                if (ords.Count >= 1)
                {
                    result.DialogKind = RecognizedDialogKind.Orders;
                    result.Cards = ords;
                    AttachButtonGeometry(dialogLines, result);
                    return;
                }
            }
        }

        private static void AttachButtonGeometry(List<OcrLineBox> dialogLines, RecognizeResult result)
        {
            if (result.Cards == null || result.Cards.Count == 0) return;

            var selectLines = dialogLines
                .Where(ln => ln.NormY >= 0.54 && IsSelectButtonText(ln.Clean))
                .ToList();

            var utilityLines = dialogLines
                .Where(ln => ln.NormY >= 0.70 && IsUtilityActionText(ln.Clean))
                .ToList();
            if (utilityLines.Count > 0)
                result.BottomActionRowY = utilityLines.Min(x => x.NormY);

            if (selectLines.Count > 0)
            {
                result.SelectRowCenterY = selectLines.Average(x => x.NormCenterY);
                foreach (var card in result.Cards)
                {
                    OcrLineBox best = null;
                    double bestDx = 0.085;
                    foreach (var sl in selectLines)
                    {
                        double dx = Math.Abs(sl.NormCenterX - card.NormX);
                        if (dx <= bestDx)
                        {
                            bestDx = dx;
                            best = sl;
                        }
                    }
                    card.SelectBtnCenterY = best != null ? best.NormCenterY : result.SelectRowCenterY;
                }
            }
            else
            {
                double offset = result.DialogKind == RecognizedDialogKind.Orders ? 0.50 : 0.285;
                foreach (var card in result.Cards)
                    card.SelectBtnCenterY = Math.Min(0.92, card.NormY + offset);
                result.SelectRowCenterY = result.Cards.Average(c => c.SelectBtnCenterY);
            }
        }

        public static RecognizedCard HitTestSelectButton(RecognizeResult dialog, double downNormX, double downNormY, double upNormX, double upNormY)
        {
            if (dialog == null || dialog.DialogKind == RecognizedDialogKind.None || dialog.Cards == null || dialog.Cards.Count == 0)
                return null;

            double halfW = 0.085;
            if (dialog.Cards.Count >= 2)
            {
                var sorted = dialog.Cards.OrderBy(c => c.NormX).ToList();
                double minGap = double.MaxValue;
                for (int i = 0; i < sorted.Count - 1; i++)
                {
                    double gap = sorted[i + 1].NormX - sorted[i].NormX;
                    if (gap > 0.01 && gap < minGap) minGap = gap;
                }
                if (minGap < double.MaxValue)
                    halfW = Math.Max(0.045, Math.Min(0.095, minGap * 0.44));
            }

            Func<double, double, RecognizedCard> matchPoint = (px, py) =>
            {
                if (py < 0.52 || py > 0.96) return null;
                if (dialog.BottomActionRowY > 0.60)
                {
                    double ceilingY = dialog.SelectRowCenterY > 0
                        ? (dialog.SelectRowCenterY + dialog.BottomActionRowY) * 0.5
                        : (dialog.BottomActionRowY - 0.025);
                    if (py >= ceilingY) return null;
                }

                RecognizedCard best = null;
                double bestDx = halfW;
                foreach (var c in dialog.Cards)
                {
                    double dx = Math.Abs(px - c.NormX);
                    if (dx <= bestDx)
                    {
                        bestDx = dx;
                        best = c;
                    }
                }
                if (best == null) return null;

                double btnY = best.SelectBtnCenterY > 0 ? best.SelectBtnCenterY : dialog.SelectRowCenterY;
                if (btnY <= 0 || Math.Abs(py - btnY) > 0.048) return null;
                return best;
            };

            var downCard = matchPoint(downNormX, downNormY);
            var upCard = matchPoint(upNormX, upNormY);
            if (downCard != null && upCard != null && string.Equals(downCard.Id, upCard.Id, StringComparison.OrdinalIgnoreCase))
                return upCard;
            return null;
        }

        private static List<RecognizedCard> MatchBuildings(List<OcrLineBox> lines, GameDatabase db)
        {
            var matched = new Dictionary<string, RecognizedCard>(StringComparer.OrdinalIgnoreCase);
            var spans = BuildCandidateSpans(lines, 0.20, 0.72, 0.13, 0.79);

            foreach (var ln in spans)
            {
                string c = ln.Clean;
                string cl = c.ToLowerInvariant();
                if (c.Length < 2 || c.Length > 36) continue;
                if (IsSelectButtonText(c) || IsUtilityActionText(c) || IsEnglishBoilerplate(cl)
                    || c.Contains("可生产") || c.Contains("雨发动机") || c.Contains("声望奖励") || c.Contains("女王的特使"))
                    continue;

                BuildingInfo bestBldg = null;
                int bestDist = 99;

                foreach (var b in db.Buildings)
                {
                    if (!b.IsActive) continue;
                    int d = MatchNameDistance(c, b.ZhName, b.EnName);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestBldg = b;
                        if (d == 0) break;
                    }
                }

                if (bestBldg != null)
                {
                    RecognizedCard existing;
                    if (!matched.TryGetValue(bestBldg.Id, out existing) || bestDist < existing.EditDistance)
                    {
                        matched[bestBldg.Id] = new RecognizedCard
                        {
                            Id = bestBldg.Id,
                            TitleZh = bestBldg.ZhName,
                            TitleEn = bestBldg.EnName,
                            NormX = ln.NormCenterX,
                            NormY = ln.NormY,
                            EditDistance = bestDist
                        };
                    }
                }
            }

            return matched.Values.OrderBy(x => x.NormX).ToList();
        }

        private static List<RecognizedCard> MatchEffects(List<OcrLineBox> lines, GameDatabase db)
        {
            var matched = new Dictionary<string, RecognizedCard>(StringComparer.OrdinalIgnoreCase);
            var spans = BuildCandidateSpans(lines, 0.18, 0.72, 0.13, 0.79);

            foreach (var ln in spans)
            {
                string c = ln.Clean;
                string cl = c.ToLowerInvariant();
                if (c.Length < 2 || c.Length > 42) continue;
                if (IsSelectButtonText(c) || IsUtilityActionText(c) || IsEnglishBoilerplate(cl)
                    || c == "基石" || c.Contains("选择一项") || c.Contains("年度基石") || c.Contains("女王的特使"))
                    continue;

                EffectInfo bestEff = null;
                int bestDist = 99;

                foreach (var ef in db.Effects)
                {
                    if (string.IsNullOrEmpty(ef.ZhName) && string.IsNullOrEmpty(ef.EnName)) continue;
                    int d = MatchNameDistance(c, ef.ZhName, ef.EnName);
                    if (d < bestDist || (d == 0 && bestDist == 0 && (bestEff == null || ef.Rarity > bestEff.Rarity)))
                    {
                        bestDist = d;
                        bestEff = ef;
                    }
                }

                if (bestEff != null)
                {
                    RecognizedCard existing;
                    if (!matched.TryGetValue(bestEff.Id, out existing) || bestDist < existing.EditDistance)
                    {
                        matched[bestEff.Id] = new RecognizedCard
                        {
                            Id = bestEff.Id,
                            TitleZh = bestEff.ZhName,
                            TitleEn = bestEff.EnName,
                            NormX = ln.NormCenterX,
                            NormY = ln.NormY,
                            EditDistance = bestDist
                        };
                    }
                }
            }

            return matched.Values.OrderBy(x => x.NormX).ToList();
        }

        private static List<RecognizedCard> MatchOrders(List<OcrLineBox> lines, GameDatabase db, List<double> colCenters)
        {
            var matched = new Dictionary<string, RecognizedCard>(StringComparer.OrdinalIgnoreCase);
            var spans = BuildCandidateSpans(lines, 0.22, 0.68, 0.14, 0.78);

            foreach (var ln in spans)
            {
                if (ln.NormX >= 0.76) continue;
                string c = ln.Clean;
                string cl = c.ToLowerInvariant();
                if (c.Length < 2 || c.Length > 40) continue;
                if (IsSelectButtonText(c) || IsUtilityActionText(c) || IsEnglishBoilerplate(cl)
                    || c == "目标" || c == "奖励" || c == "指令" || c.Contains("选择一个指令") || c.Contains("女王的特使"))
                    continue;
                if (colCenters != null && colCenters.Count > 0 && !colCenters.Any(cx => Math.Abs(ln.NormCenterX - cx) <= 0.14))
                    continue;

                OrderInfo bestOrd = null;
                int bestDist = 99;

                foreach (var o in db.Orders)
                {
                    if (string.IsNullOrEmpty(o.ZhName) && string.IsNullOrEmpty(o.EnName)) continue;
                    int d = MatchNameDistance(c, o.ZhName, o.EnName);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestOrd = o;
                        if (d == 0) break;
                    }
                }

                if (bestOrd != null)
                {
                    RecognizedCard existing;
                    if (!matched.TryGetValue(bestOrd.Id, out existing) || bestDist < existing.EditDistance)
                    {
                        matched[bestOrd.Id] = new RecognizedCard
                        {
                            Id = bestOrd.Id,
                            TitleZh = bestOrd.ZhName,
                            TitleEn = bestOrd.EnName,
                            NormX = ln.NormCenterX,
                            NormY = ln.NormY,
                            EditDistance = bestDist
                        };
                    }
                }
            }

            return matched.Values.OrderBy(x => x.NormX).ToList();
        }

        private static int Levenshtein(string s, string t)
        {
            int n = s.Length;
            int m = t.Length;
            if (n == 0) return m;
            if (m == 0) return n;
            if (Math.Abs(n - m) > 5) return 6;

            int[] prev = new int[m + 1];
            int[] curr = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = j;

            for (int i = 1; i <= n; i++)
            {
                curr[0] = i;
                for (int j = 1; j <= m; j++)
                {
                    int cost = (s[i - 1] == t[j - 1]) ? 0 : 1;
                    int val = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                    curr[j] = val;
                }
                var tmp = prev;
                prev = curr;
                curr = tmp;
            }
            return prev[m];
        }
    }
}

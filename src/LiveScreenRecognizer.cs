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
        private OcrEngine _ocrEngine;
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

        private OcrEngine EnsureOcrEngine()
        {
            if (_ocrEngine != null) return _ocrEngine;
            try
            {
                var lang = new Language("zh-Hans-CN");
                if (OcrEngine.IsLanguageSupported(lang))
                    _ocrEngine = OcrEngine.TryCreateFromLanguage(lang);
            }
            catch { }

            if (_ocrEngine == null)
            {
                try { _ocrEngine = OcrEngine.TryCreateFromUserProfileLanguages(); }
                catch { }
            }
            return _ocrEngine;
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
                lock (_syncLock)
                {
                    var engine = EnsureOcrEngine();
                    if (engine == null)
                    {
                        result.ErrorMessage = "Windows OCR zh-Hans-CN language engine unavailable";
                        return result;
                    }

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
                        }
                    }
                }

                var lines = ExtractLines(ocrRes, offsetX, offsetY, fullW, fullH);
                result.RawLinesCount = lines.Count;
                ClassifyAndMatch(lines, db, result);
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
                var sb = new StringBuilder();
                double minX = double.MaxValue, minY = double.MaxValue, maxX = 0, maxY = 0;
                foreach (var w in line.Words)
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
                if (ln.NormY >= 0.025 && ln.NormY <= 0.26 && ln.NormCenterX >= 0.18 && ln.NormCenterX <= 0.78 && c.Length <= 12 && !c.Contains("女王的特使"))
                {
                    if (c.Contains("声望奖励"))
                        titleBp = true;
                    else if (c.Contains("选择一块基石") || c.Contains("被遗弃的祭坛"))
                        titleCs = true;
                    else if (c.Contains("选择一个指令") || c.Contains("选择指令"))
                        titleOrderPick = true;
                }
                if (ln.NormY >= 0.08 && ln.NormY <= 0.38 && ln.NormX >= 0.14 && ln.NormX <= 0.76)
                {
                    if (c.Contains("可用蓝图中选择一个") || c.Contains("你的声望增长了"))
                        bodyBp = true;
                    if (c.Contains("提供了一块基石") || c.Contains("收下这块基石") || c.Contains("被弃之神的女祭司"))
                        bodyCs = true;
                    if (c.Contains("下达了新指令") || c.Contains("剩下的将被送往其他定居点"))
                        bodyOrderPick = true;
                }
                if (c.Contains("可生产") || c.Contains("雨发动机"))
                    bpCueCount++;
                if (c == "目标" && ln.NormCenterX >= 0.14 && ln.NormCenterX <= 0.78)
                    goalCenters.Add(ln.NormCenterX);
                if (c == "奖励" && ln.NormCenterX >= 0.14 && ln.NormCenterX <= 0.78)
                    rewardCenters.Add(ln.NormCenterX);
                if (ln.NormY >= 0.60 && (c == "选择" || (c.Length <= 4 && c.EndsWith("选择"))))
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
                .Where(ln => ln.NormY >= 0.54 && (ln.Clean == "选择" || (ln.Clean.Length <= 4 && ln.Clean.EndsWith("选择"))))
                .ToList();

            var utilityLines = dialogLines
                .Where(ln => ln.NormY >= 0.70 && (ln.Clean == "拒绝" || ln.Clean.StartsWith("重选") || ln.Clean == "跳过"))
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

            foreach (var ln in lines)
            {
                if (ln.NormY < 0.20 || ln.NormY > 0.72) continue;
                if (ln.NormCenterX < 0.13 || ln.NormCenterX > 0.79) continue;
                string c = ln.Clean;
                if (c.Length < 2 || c.Length > 12) continue;
                if (c == "选择" || c.Contains("可生产") || c.Contains("雨发动机") || c.Contains("声望奖励") || c.Contains("女王的特使"))
                    continue;

                BuildingInfo bestBldg = null;
                int bestDist = 99;

                foreach (var b in db.Buildings)
                {
                    if (!b.IsActive || string.IsNullOrEmpty(b.ZhName)) continue;
                    string bn = CleanText(b.ZhName);
                    if (bn.Length < 2) continue;

                    if (c == bn)
                    {
                        bestBldg = b;
                        bestDist = 0;
                        break;
                    }

                    if (bn.Length >= 4 && c.Length >= bn.Length && c.Length <= bn.Length + 1)
                    {
                        int d = Levenshtein(c, bn);
                        if (d <= 1 && d < bestDist)
                        {
                            bestDist = d;
                            bestBldg = b;
                        }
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

            foreach (var ln in lines)
            {
                if (ln.NormY < 0.18 || ln.NormY > 0.72) continue;
                if (ln.NormCenterX < 0.13 || ln.NormCenterX > 0.79) continue;
                string c = ln.Clean;
                if (c.Length < 2 || c.Length > 18) continue;
                if (c == "选择" || c == "基石" || c == "跳过" || c == "刷新" || c.Contains("选择一项") || c.Contains("年度基石"))
                    continue;

                EffectInfo bestEff = null;
                int bestDist = 99;

                foreach (var ef in db.Effects)
                {
                    if (string.IsNullOrEmpty(ef.ZhName)) continue;
                    string en = CleanText(ef.ZhName);
                    if (en.Length < 2) continue;

                    if (c == en)
                    {
                        if (bestEff == null || bestDist > 0 || ef.Rarity > bestEff.Rarity)
                        {
                            bestEff = ef;
                            bestDist = 0;
                        }
                        continue;
                    }

                    if (bestDist > 0 && en.Length >= 4 && c.Length >= en.Length - 1 && c.Length <= en.Length + 2)
                    {
                        int d = Levenshtein(c, en);
                        if (d <= 1 && d < bestDist)
                        {
                            bestDist = d;
                            bestEff = ef;
                        }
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

            foreach (var ln in lines)
            {
                if (ln.NormY < 0.22 || ln.NormY > 0.68) continue;
                if (ln.NormCenterX < 0.14 || ln.NormCenterX > 0.78 || ln.NormX >= 0.76) continue;
                string c = ln.Clean;
                if (c.Length < 2 || c.Length > 18) continue;
                if (c == "目标" || c == "奖励" || c == "选择" || c == "指令" || c.Contains("选择一个指令") || c.Contains("女王的特使"))
                    continue;
                if (colCenters != null && colCenters.Count > 0 && !colCenters.Any(cx => Math.Abs(ln.NormCenterX - cx) <= 0.14))
                    continue;

                OrderInfo bestOrd = null;
                int bestDist = 99;

                foreach (var o in db.Orders)
                {
                    if (string.IsNullOrEmpty(o.ZhName)) continue;
                    string on = CleanText(o.ZhName);
                    if (on.Length < 2) continue;

                    if (c == on)
                    {
                        bestOrd = o;
                        bestDist = 0;
                        break;
                    }

                    if (on.Length >= 4 && c.Length >= on.Length - 1 && c.Length <= on.Length + 2)
                    {
                        int d = Levenshtein(c, on);
                        if (d <= 1 && d < bestDist)
                        {
                            bestDist = d;
                            bestOrd = o;
                        }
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
            if (Math.Abs(n - m) > 2) return 3;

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

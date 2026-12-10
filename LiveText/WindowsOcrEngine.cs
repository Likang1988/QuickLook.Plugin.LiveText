using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>
    /// Windows 内置 OCR（Windows.Media.Ocr）实现。v0.6 的要点：
    ///   1. 输入一律视为位图原始像素，坐标也在该坐标系返回，不再抓屏幕画面；
    ///   2. 语言按策略解析（auto = UI 文化 → zh-Hans → en），不再写死英文；
    ///   3. 预处理：Fant 降采样 + 灰度 + 百分位对比度拉伸 + 暗底反色重试 + 可选 OTSU；
    ///   4. 字高不足目标值时自动放大重识别；超上限分块（带重叠）后坐标平移合并；
    ///   5. OcrWord 没有置信度，用启发式打分补，让 MinConfidence 有意义；
    ///   6. 全过程写结构化诊断（OcrRecognitionResult.Notes / StatusText）。
    /// </summary>
    public class WindowsOcrEngine : IOcrEngine
    {
        private readonly Dictionary<string, OcrEngine> _engines = new Dictionary<string, OcrEngine>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _supported = new List<string>();
        private bool _initialized;

        public string EngineName => "Windows OCR";
        public bool IsAvailable { get; private set; }
        public List<string> SupportedLanguages => _supported;

        public async Task<bool> IsAvailableAsync()
        {
            if (IsAvailable) return true;
            await InitializeAsync().ConfigureAwait(false);
            return IsAvailable;
        }

        public Task InitializeAsync()
        {
            return Task.Run(() =>
            {
                try
                {
                    var langs = OcrEngine.AvailableRecognizerLanguages;
                    _supported.Clear();
                    _engines.Clear();
                    foreach (var l in langs)
                    {
                        _supported.Add(l.LanguageTag);
                        var e = OcrEngine.TryCreateFromLanguage(l);
                        if (e != null) _engines[l.LanguageTag] = e;
                    }
                    IsAvailable = _engines.Count > 0;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[LiveText] OCR 初始化失败: " + ex.Message);
                    IsAvailable = false;
                }
                _initialized = true;
            });
        }

        private async Task EnsureAsync()
        {
            if (!_initialized) await InitializeAsync().ConfigureAwait(false);
        }

        public async Task<List<TextRegion>> RecognizeTextAsync(BitmapSource image, string language = "auto",
            CancellationToken cancellationToken = default)
        {
            var opt = new OcrOptions();
            if (!string.IsNullOrWhiteSpace(language) && !language.StartsWith("auto", StringComparison.OrdinalIgnoreCase))
                opt.Languages = new List<string>(language.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries));
            var r = await RecognizeDetailedAsync(image, opt, cancellationToken).ConfigureAwait(false);
            return r.Regions;
        }

        public async Task<OcrRecognitionResult> RecognizeDetailedAsync(BitmapSource image, OcrOptions options,
            CancellationToken cancellationToken = default)
        {
            var sw = Stopwatch.StartNew();
            var opt = options ?? new OcrOptions();
            var result = new OcrRecognitionResult { EngineName = EngineName };
            if (image == null) return result;

            await EnsureAsync().ConfigureAwait(false);
            if (!IsAvailable)
            {
                result.Notes = Loc.Get("系统未安装任何 OCR 语言包", "No OCR language pack installed");
                return result;
            }

            var langs = ResolveLanguages(opt);
            if (langs.Count == 0)
            {
                result.Notes = Loc.Get("请求的语言在系统中都不可用；已装: ", "Requested languages unavailable; installed: ") + string.Join(",", _supported);
                return result;
            }
            result.LanguagesUsed = string.Join("+", langs);

            // 只降不升：先保证不超过识别器的舒适尺寸，再按字高决定是否放大
            var fitted = OcrImagePreprocessor.FitToLimit(image, opt.MaxImageSize);
            result.InputWidth = fitted.PixelWidth;
            result.InputHeight = fitted.PixelHeight;

            var first = await RunPassAsync(fitted, langs, opt, cancellationToken, 1d).ConfigureAwait(false);
            var best = first;
            result.Upscale = 1d;

            if (opt.TwoPassScale)
            {
                var f = OcrImagePreprocessor.SuggestedUpscale(first.LineHeights, opt.MinTextHeightPx,
                    opt.MaxUpscale, opt.MaxUpscaledPixels, fitted.PixelWidth, fitted.PixelHeight);
                if (f > 1d)
                {
                    var upscaled = OcrImagePreprocessor.Scale(fitted, f);
                    var second = await RunPassAsync(upscaled, langs, opt, cancellationToken, f).ConfigureAwait(false);
                    if (second.Regions.Count > best.Regions.Count)
                    {
                        best = second;
                        result.Upscale = f;
                    }
                    else if (opt.Verbose)
                        first.Notes += Loc.F("；放大 {0:0.##}x 未增词（{1}→{2}）", "; upscaling {0:0.##}x added no words ({1} to {2})", f, best.Regions.Count, second.Regions.Count);
                }
            }

            result.Regions = DensifyBySourceLine(best.Regions);
            result.Tiles = best.Tiles;
            result.Passes = best.Passes;
            result.Inverted = best.Inverted;
            result.Binarized = best.Binarized;
            result.ElapsedMs = sw.ElapsedMilliseconds;
            result.Notes = best.Notes;
            if (opt.Verbose) Debug.WriteLine("[LiveText] " + result.StatusText + (string.IsNullOrEmpty(result.Notes) ? "" : " | " + result.Notes));
            return result;
        }

        private class Pass
        {
            public List<TextRegion> Regions = new List<TextRegion>();
            public List<int> LineHeights = new List<int>();
            public int NextLineId;
            public int Tiles = 1;
            public int Passes = 1;
            public bool Inverted;
            public bool Binarized;
            public string Notes = string.Empty;
        }

        private async Task<Pass> RunPassAsync(BitmapSource input, List<string> langs, OcrOptions opt, CancellationToken ct, double upscale)
        {
            var pass = new Pass();

            int w, h, stride;
            var buf = OcrImagePreprocessor.ToBgra32(input, out w, out h, out stride);
            var hist = OcrImagePreprocessor.LuminanceHistogram(buf, stride, w, h);
            var dark = opt.AutoInvert && OcrImagePreprocessor.LooksLikeDarkField(hist);

            var work = (byte[])buf.Clone();
            if (opt.PercentileStretch) work = OcrImagePreprocessor.StretchToGray(work, stride, w, h, hist, 0.02, 0.98);
            if (opt.Binarize)
            {
                var bh = OcrImagePreprocessor.LuminanceHistogram(work, stride, w, h);
                work = OcrImagePreprocessor.OtsuBinize(work, stride, w, h, bh);
                pass.Binarized = true;
            }

            // 多路配方：主路 +（OTSU 二值化 + 反色）。漏检的字经常只在其中一路出现，
            // 同位置的重复框由 Dedupe 按 IoU 收敛；附加路带置信度与短碎片噪声门槛。
            var recipes = new List<KeyValuePair<BitmapSource, double>>();
            recipes.Add(new KeyValuePair<BitmapSource, double>(OcrImagePreprocessor.FromBgra32(work, w, h, stride), 0d));
            if (opt.MultiPass)
            {
                var bin = (byte[])work.Clone();
                var binHist = OcrImagePreprocessor.LuminanceHistogram(bin, stride, w, h);
                bin = OcrImagePreprocessor.OtsuBinize(bin, stride, w, h, binHist);
                recipes.Add(new KeyValuePair<BitmapSource, double>(OcrImagePreprocessor.FromBgra32(bin, w, h, stride), 0.5d));

                var inv = OcrImagePreprocessor.Invert((byte[])work.Clone(), stride, w, h);
                recipes.Add(new KeyValuePair<BitmapSource, double>(OcrImagePreprocessor.FromBgra32(inv, w, h, stride), 0.5d));
            }
            pass.Passes = recipes.Count;

            var tiles = opt.Tiling ? OcrImagePreprocessor.Tiles(w, h, opt.MaxImageSize, 0.10)
                                   : new List<Int32Rect> { new Int32Rect(0, 0, w, h) };
            pass.Tiles = tiles.Count;

            var mainCollected = new List<LangWords>();
            var extraCollected = new List<LangWords>();
            for (var ri = 0; ri < recipes.Count; ri++)
            {
                var recipe = recipes[ri];
                var sink = ri == 0 ? mainCollected : extraCollected;
                foreach (var lang in langs)
                {
                    var ocr = _engines[lang];
                    var words = new List<TextRegion>();
                    foreach (var t in tiles)
                    {
                        ct.ThrowIfCancellationRequested();
                        var piece = OcrImagePreprocessor.Crop(recipe.Key, t);
                        var bitmap = await ToSoftwareBitmapAsync(piece).ConfigureAwait(false);
                        if (bitmap == null) continue;
                        OcrResult ocrResult;
                        try
                        {
                            ocrResult = await ocr.RecognizeAsync(bitmap).AsTask(ct).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            pass.Notes += "；识别异常 " + ex.GetType().Name + ": " + ex.Message;
                            continue;
                        }
                        Collect(ocrResult, lang, t.X, t.Y, upscale, words, pass.LineHeights, pass, recipe.Value);
                    }
                    var grp = sink.FirstOrDefault(g => g.Language == lang);
                    if (grp == null)
                    {
                        grp = new LangWords { Language = lang, Words = new List<TextRegion>() };
                        sink.Add(grp);
                    }
                    grp.Words.AddRange(words);
                }
            }

            // 主路先去重；附加路只收「主路没覆盖到」的新增框：
            // 干净图上加料零新增，脏图只补漏、不往正文行里插噪声
            var mainDedup = Merge(mainCollected, opt);
            var extraGroups = new List<LangWords>();
            foreach (var g in extraCollected)
            {
                var kept = g.Words.Where(w => !IsCoveredBy(mainDedup, w)).ToList();
                if (kept.Count > 0) extraGroups.Add(new LangWords { Language = g.Language, Words = kept });
            }
            pass.Regions = Merge(mainCollected.Concat(extraGroups).ToList(), opt);

            // 暗底白字兜底：所有路都空手时，反色主图再来一次
            if (dark && pass.Regions.Count == 0)
            {
                var inv = OcrImagePreprocessor.Invert((byte[])work.Clone(), stride, w, h);
                var invPrepared = OcrImagePreprocessor.FromBgra32(inv, w, h, stride);
                var retry = new List<LangWords>();
                foreach (var lang in langs)
                {
                    var ocr = _engines[lang];
                    var words = new List<TextRegion>();
                    foreach (var t in tiles)
                    {
                        ct.ThrowIfCancellationRequested();
                        var bitmap = await ToSoftwareBitmapAsync(OcrImagePreprocessor.Crop(invPrepared, t)).ConfigureAwait(false);
                        if (bitmap == null) continue;
                        try
                        {
                            Collect(await ocr.RecognizeAsync(bitmap).AsTask(ct).ConfigureAwait(false), lang, t.X, t.Y, upscale, words, pass.LineHeights, pass);
                        }
                        catch (Exception ex)
                        {
                            pass.Notes += "；反色重试异常 " + ex.Message;
                        }
                    }
                    retry.Add(new LangWords { Language = lang, Words = words });
                }
                var merged = Merge(retry, opt);
                if (merged.Count > 0)
                {
                    pass.Regions = merged;
                    pass.Inverted = true;
                    pass.Notes += "；暗底场景反色后出词 " + merged.Count + " 处";
                }
            }
            return pass;
        }

        private class LangWords
        {
            public string Language;
            public List<TextRegion> Words;
        }

        private static async Task<SoftwareBitmap> ToSoftwareBitmapAsync(BitmapSource src)
        {
            try
            {
                int w, h, stride;
                var buf = OcrImagePreprocessor.ToBgra32(src, out w, out h, out stride);
                return SoftwareBitmap.CreateCopyFromBuffer(buf.AsBuffer(), BitmapPixelFormat.Bgra8, w, h);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LiveText] 位图转 SoftwareBitmap 失败: " + ex.Message);
                return null;
            }
        }

        private static void Collect(OcrResult ocr, string lang, int offX, int offY, double upscale, List<TextRegion> sink, List<int> heights, Pass pass, double minConf = 0d)
        {
            if (ocr == null) return;
            foreach (var line in ocr.Lines)
            {
                // OcrLine 没有 BoundingRect，行框由词框并集得到
                Rect lb = Rect.Empty;
                foreach (var word in line.Words)
                {
                    var wr = word.BoundingRect;
                    var one = new Rect(wr.X, wr.Y, wr.Width, wr.Height);
                    lb = lb.IsEmpty ? one : Rect.Union(lb, one);
                }
                if (!lb.IsEmpty && lb.Height > 0) heights.Add((int)Math.Round(lb.Height / (upscale <= 1 ? 1d : upscale)));
                var lineId = pass.NextLineId++;
                var wordSeq = 0;
                foreach (var word in line.Words)
                {
                    var r = word.BoundingRect;
                    if (r.Width <= 0 || r.Height <= 0) continue;
                    var conf = HeuristicConfidence(word.Text, lang, r);
                    if (minConf > 0d)
                    {
                        // 附加配方的噪声门槛：低置信碎片，以及非 CJK 的单字符，直接丢
                        if (conf < minConf) continue;
                        var txt = word.Text ?? "";
                        if (txt.Length < 2)
                        {
                            var hasCjk = false;
                            foreach (var ch in txt) { if (IsCjk(ch)) { hasCjk = true; break; } }
                            if (!hasCjk) continue;
                        }
                    }
                    var s = upscale <= 1 ? 1d : upscale;
                    var rect = new Rect((offX + r.X) / s, (offY + r.Y) / s, r.Width / s, r.Height / s);
                    sink.Add(new TextRegion(word.Text, rect, conf)
                    {
                        LineIndex = lineId,
                        WordIndex = wordSeq++,
                        Corners = new List<Point>
                        {
                            new Point(rect.Left, rect.Top), new Point(rect.Right, rect.Top),
                            new Point(rect.Right, rect.Bottom), new Point(rect.Left, rect.Bottom)
                        }
                    });
                }
            }
        }

        /// <summary>
        /// 多识别器结果合并：同一区域只保留「文本形态与该语言期望最贴合」的一条，
        /// 其余按 bbox 重叠度去重。中英文各有所长的图靠这一步救回来。
        /// </summary>
        private static List<TextRegion> Merge(List<LangWords> groups, OcrOptions opt)
        {
            var pool = new List<TextRegion>();
            foreach (var g in groups)
                foreach (var r in g.Words)
                {
                    r.Confidence = Math.Min(0.95, r.Confidence + ScriptFit(g.Language, r.Text) * 0.15);
                    pool.Add(r);
                }

            if (!opt.MultilingualVoting || groups.Count < 2)
                return Dedupe(pool);

            var accepted = Dedupe(pool);
            return accepted;
        }

        /// <summary>附加路降噪：词框被主路任一框以 ≥45%（较小框面积计）覆盖时视为重复。</summary>
        private static bool IsCoveredBy(List<TextRegion> mains, TextRegion w)
        {
            var wa = w.BoundingBox.Width * w.BoundingBox.Height;
            if (wa <= 0) return true;
            foreach (var m in mains)
            {
                if (m.BoundingBox.IsEmpty) continue;
                var i = Rect.Intersect(w.BoundingBox, m.BoundingBox);
                if (i.IsEmpty) continue;
                var ma = m.BoundingBox.Width * m.BoundingBox.Height;
                var smaller = Math.Min(wa, ma);
                if (smaller <= 0) continue;
                if (i.Width * i.Height / smaller >= 0.45) return true;
            }
            return false;
        }

        private static List<TextRegion> Dedupe(List<TextRegion> pool)
        {
            var ordered = pool
                .OrderByDescending(r => r.Confidence)
                .ThenByDescending(r => r.Text == null ? 0 : r.Text.Length)
                .ToList();
            var kept = new List<TextRegion>();
            foreach (var r in ordered)
            {
                var dup = false;
                foreach (var k in kept)
                {
                    if (IoU(k.BoundingBox, r.BoundingBox) < 0.45) continue;
                    dup = true;
                    break;
                }
                if (!dup) kept.Add(r);
            }
            return kept;
        }

        private static double IoU(Rect a, Rect b)
        {
            if (a.IsEmpty || b.IsEmpty) return 0;
            var i = Rect.Intersect(a, b);
            if (i.IsEmpty) return 0;
            var inter = i.Width * i.Height;
            var union = a.Width * a.Height + b.Width * b.Height - inter;
            return union <= 0 ? 0 : inter / union;
        }

        /// <summary>文本字符集与识别器语言的贴合度，0~1。</summary>
        private static double ScriptFit(string lang, string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var cjk = 0;
            var latin = 0;
            var digit = 0;
            foreach (var c in text)
            {
                if (c >= 0x3000 && c <= 0x9FFF || c >= 0xFF00 && c <= 0xFFEF || c >= 0xAC00 && c <= 0xD7AF) cjk++;
                else if (c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z') latin++;
                else if (c >= '0' && c <= '9') digit++;
            }
            var relevant = cjk + latin;
            if (relevant == 0) return 0.5;
            var cjkRatio = (double)cjk / relevant;
            var want = lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
                       lang.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ||
                       lang.StartsWith("ko", StringComparison.OrdinalIgnoreCase) ? 1d : 0d;
            var fit = 1d - Math.Abs(cjkRatio - want);
            if (digit > 0 && digit == text.Length) fit = Math.Max(fit, 0.6);   // 纯数字各语言通吃
            return fit;
        }

        /// <summary>
        /// 启发式置信度。WinRT OCR 不给分数，这里按词长、字高、形态给一个可用区间内的相对分，
        /// 目的是让 MinConfidence 过滤掉「一两个符号」这类典型误识别。
        /// </summary>
        private static double HeuristicConfidence(string text, string lang, Windows.Foundation.Rect r)
        {
            var t = (text ?? "").Trim();
            if (t.Length == 0) return 0.05;
            var c = 0.62;
            c += Math.Min(0.18, t.Length * 0.03);
            c += ScriptFit(lang, t) * 0.12;
            if (r.Height < 9) c -= 0.20;
            if (r.Width < 3) c -= 0.15;
            if (t.Length == 1 && !IsCjk(t[0]) && !char.IsDigit(t[0])) c -= 0.18;
            var punct = t.Count(ch => char.IsPunctuation(ch) || char.IsSymbol(ch));
            if (punct == t.Length) c -= 0.20;
            return Math.Max(0.05, Math.Min(0.95, c));
        }

        private static double CenterY(Rect r)
        {
            return r.Y + r.Height / 2;
        }

        private static bool IsCjk(char c)
        {
            return c >= 0x3000 && c <= 0x9FFF || c >= 0xFF00 && c <= 0xFFEF;
        }

        /// <summary>合并后按视觉行重新编号，供 overlay 的行选择与排序使用。</summary>
        internal static List<TextRegion> Renumber(List<TextRegion> regions)
        {
            if (regions == null || regions.Count == 0) return new List<TextRegion>();
            var ordered = regions.OrderBy(r => r.BoundingBox.Top).ThenBy(r => r.BoundingBox.Left).ToList();
            var heights = ordered.Select(r => r.BoundingBox.Height).OrderBy(v => v).ToList();
            var tol = Math.Max(4, heights[heights.Count / 2] * 0.6);

            var line = 0;
            double anchor = CenterY(ordered[0].BoundingBox);
            foreach (var r in ordered)
            {
                var cy = CenterY(r.BoundingBox);
                if (Math.Abs(cy - anchor) > tol)
                {
                    line++;
                    anchor = cy;
                }
                r.LineIndex = line;
                r.WordIndex = -1;
            }
            foreach (var g in ordered.GroupBy(r => r.LineIndex).OrderBy(g => g.Key))
            {
                var seq = 0;
                foreach (var r in g.OrderBy(r => r.BoundingBox.Left)) r.WordIndex = seq++;
            }
            return ordered;
        }

        /// <summary>auto 时的优先级：UI 文化 → zh-Hans → zh-Hant → en → 其余已装语言。</summary>
        private List<string> ResolveLanguages(OcrOptions opt)
        {
            var wanted = new List<string>();
            if (opt.Languages != null)
            {
                foreach (var l in opt.Languages)
                {
                    if (string.IsNullOrWhiteSpace(l)) continue;
                    if (l.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase))
                    {
                        wanted.Add(UiLanguageTag());
                        wanted.Add("zh-Hans");
                        wanted.Add("zh-Hant");
                        wanted.Add("en");
                    }
                    else wanted.Add(l.Trim());
                }
            }
            if (wanted.Count == 0)
            {
                wanted.Add(UiLanguageTag());
                wanted.Add("zh-Hans");
                wanted.Add("en");
            }

            var picked = new List<string>();
            foreach (var want in wanted)
            {
                var hit = _supported.FirstOrDefault(t => t.Equals(want, StringComparison.OrdinalIgnoreCase))
                          ?? _supported.FirstOrDefault(t => t.StartsWith(want, StringComparison.OrdinalIgnoreCase))
                          ?? _supported.FirstOrDefault(t => want.StartsWith(t.Split('-')[0], StringComparison.OrdinalIgnoreCase));
                if (hit != null && !picked.Contains(hit, StringComparer.OrdinalIgnoreCase)) picked.Add(hit);
            }
            if (picked.Count == 0) picked.AddRange(_supported);
            return picked;
        }

        private static string UiLanguageTag()
        {
            try
            {
                var tag = Language.CurrentInputMethodLanguageTag;
                if (!string.IsNullOrEmpty(tag)) return tag;
            }
            catch
            {
                // 非 WinRT 线程或无当前语言，退回 CLR 文化
            }
            return CultureInfo.CurrentUICulture.Name;
        }

        /// <summary>
        /// 把 Collect 记下的源行号压实成连续行号，并保证列表顺序 == 阅读顺序。
        /// 关键：行结构沿用识别器自己的分行，不再按 centerY 重新聚类——
        /// 表格行与跨行文本一旦被重新聚类就会拆合，按索引区间的拖选因此跳着漏。
        /// </summary>
        internal static List<TextRegion> DensifyBySourceLine(List<TextRegion> regions)
        {
            if (regions == null || regions.Count == 0) return new List<TextRegion>();
            var groups = regions.GroupBy(r => r.LineIndex)
                .Select(g => new
                {
                    Items = g.OrderBy(r => r.BoundingBox.X).ThenBy(r => r.BoundingBox.Y).ToList(),
                    Box = g.Aggregate(Rect.Empty, (acc, r) => acc.IsEmpty ? r.BoundingBox : Rect.Union(acc, r.BoundingBox))
                })
                .OrderBy(x => x.Box.Top)
                .ThenBy(x => x.Box.Left)
                .ToList();

            var outList = new List<TextRegion>(regions.Count);
            var lineIndex = 0;
            foreach (var g in groups)
            {
                var wordIndex = 0;
                foreach (var r in g.Items)
                {
                    r.LineIndex = lineIndex;
                    r.WordIndex = wordIndex++;
                    outList.Add(r);
                }
                lineIndex++;
            }
            return outList;
        }

        /// <summary>取该语言的识别器；找不到返回 null。</summary>
        public OcrEngine EngineFor(string languageTag)
        {
            OcrEngine e;
            return _engines.TryGetValue(languageTag ?? "", out e) ? e : null;
        }

        /// <summary>兼容 v0.5 的静态工厂。</summary>
        public static async Task<WindowsOcrEngine> CreateForLanguageAsync(string language)
        {
            var engine = new WindowsOcrEngine();
            await engine.InitializeAsync().ConfigureAwait(false);
            return engine;
        }
    }

    /// <summary>
    /// 识别结果缓存：键 = 文件身份 + 位图尺寸 + 选项指纹；值 = 位图坐标系的完整回包。
    /// 缩放/平移窗口只需重新映射坐标，不必重识别。LRU 5 条。
    /// </summary>
    internal static class OcrResultCache
    {
        private const int Capacity = 5;
        private static readonly Dictionary<string, OcrRecognitionResult> Map = new Dictionary<string, OcrRecognitionResult>();
        private static readonly List<string> Order = new List<string>();
        private static readonly object Gate = new object();

        public static string BuildKey(string filePath, BitmapSource bmp, OcrOptions opt, string resolvedLanguages)
        {
            var identity = "mem";
            if (!string.IsNullOrEmpty(filePath))
            {
                try
                {
                    var fi = new FileInfo(filePath);
                    identity = fi.Exists
                        ? string.Format("{0}|{1}|{2}", filePath.ToLowerInvariant(), fi.LastWriteTimeUtc.Ticks, fi.Length)
                        : filePath.ToLowerInvariant();
                }
                catch
                {
                    identity = filePath.ToLowerInvariant();
                }
            }
            var size = bmp == null ? "0x0" : string.Format("{0}x{1}", bmp.PixelWidth, bmp.PixelHeight);
            return string.Format("{0}|{1}|{2}", identity, size, opt == null ? "-" : opt.Fingerprint(resolvedLanguages));
        }

        public static OcrRecognitionResult Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            lock (Gate)
            {
                OcrRecognitionResult hit;
                if (!Map.TryGetValue(key, out hit)) return null;
                Order.Remove(key);
                Order.Add(key);
                return hit;
            }
        }

        public static void Put(string key, OcrRecognitionResult value)
        {
            if (string.IsNullOrEmpty(key) || value == null) return;
            lock (Gate)
            {
                Map[key] = value;
                Order.Remove(key);
                Order.Add(key);
                while (Order.Count > Capacity)
                {
                    var evict = Order[0];
                    Order.RemoveAt(0);
                    Map.Remove(evict);
                }
            }
        }

        public static void Clear()
        {
            lock (Gate)
            {
                Map.Clear();
                Order.Clear();
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>
    /// 基于 Windows 截图工具内置 OneOCR 的识别引擎（照片应用"扫描文本"同源）。
    ///
    /// 相比 Windows.Media.Ocr：同一批页面文档，9px 小字从 0/12 行提升到 9/12，表格数字可读；
    /// 且模型随系统预装，不需要下载分发（首次使用时把 three 个组件复制到
    /// %LOCALAPPDATA%\QuickLook\LiveText\oneocr）。
    /// 注意：进程必须是 x64（OneOCR 只有 x64 版本）。
    /// </summary>
    public class OneOcrEngine : IOcrEngine
    {
        private readonly object _gate = new object();
        private OneOcrNative _native;

        public string EngineName => "Snipping Tool OCR";
        public bool IsAvailable { get; private set; }
        public List<string> SupportedLanguages { get; } = new List<string> { "auto" };

        public Task<bool> IsAvailableAsync()
        {
            return Task.Run(() => EnsureLoaded());
        }

        private bool EnsureLoaded()
        {
            if (_native != null) return true;
            lock (_gate)
            {
                if (_native != null) return true;
                var dir = OneOcrLocator.Ensure();
                if (dir == null)
                {
                    IsAvailable = false;
                    return false;
                }
                try
                {
                    _native = new OneOcrNative(dir);
                    IsAvailable = true;
                    return true;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[LiveText] OneOCR 初始化失败: " + ex.Message);
                    IsAvailable = false;
                    return false;
                }
            }
        }

        public async Task<OcrRecognitionResult> RecognizeDetailedAsync(BitmapSource image, OcrOptions options,
            CancellationToken cancellationToken = default)
        {
            var sw = Stopwatch.StartNew();
            var opt = options ?? new OcrOptions();
            var result = new OcrRecognitionResult { EngineName = EngineName };
            if (image == null) return result;

            if (!await Task.Run(() => EnsureLoaded(), cancellationToken).ConfigureAwait(false))
            {
                result.Notes = Loc.Get("系统未找到截图工具 OCR 组件（oneocr.dll/oneocr.onemodel）", "Snipping Tool OCR components not found (oneocr.dll/oneocr.onemodel)");
                return result;
            }

            var fitted = OcrImagePreprocessor.FitToLimit(image, opt.MaxImageSize);
            result.InputWidth = fitted.PixelWidth;
            result.InputHeight = fitted.PixelHeight;

            // 小字场景放大一轮再识别：OneOCR 对 9px 级文字仍有缺口，2x 能把行检出率拉起来
            var scale = 1d;
            if (opt.TwoPassScale && Math.Max(fitted.PixelWidth, fitted.PixelHeight) < 1600)
            {
                scale = 2d;
                fitted = OcrImagePreprocessor.Scale(fitted, scale);
            }

            int w, h, stride;
            var buf = OcrImagePreprocessor.ToBgra32(fitted, out w, out h, out stride);
            List<OneOcrLineResult> lines;
            try
            {
                lines = await Task.Run(() => _native.Recognize(buf, w, h, stride, 2000), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                result.Notes = Loc.Get("识别失败：", "Recognition failed: ") + ex.Message;
                return result;
            }

            var regions = new List<TextRegion>(lines.Count * 4);
            var lineOrdinal = 0;
            foreach (var line in lines)
            {
                var words = line.Words;
                if (words.Count > 0)
                {
                    var wi = 0;
                    foreach (var word in words)
                    {
                        var wr = MapBox(word.Box, scale);
                        if (wr.IsEmpty) continue;
                        var wc = Math.Max(0.3, Math.Min(0.99, word.Confidence <= 0f ? (line.Confidence <= 0f ? 0.9f : line.Confidence) : word.Confidence));
                        regions.Add(new TextRegion(word.Text, wr, wc)
                        {
                            LineIndex = lineOrdinal,
                            WordIndex = wi++,
                            Corners = RectCorners(wr)
                        });
                    }
                    lineOrdinal++;
                    continue;
                }
                var b = line.Box;
                var x0 = Math.Min(Math.Min(b.x1, b.x2), Math.Min(b.x3, b.x4)) / scale;
                var y0 = Math.Min(Math.Min(b.y1, b.y2), Math.Min(b.y3, b.y4)) / scale;
                var x1 = Math.Max(Math.Max(b.x1, b.x2), Math.Max(b.x3, b.x4)) / scale;
                var y1 = Math.Max(Math.Max(b.y1, b.y2), Math.Max(b.y3, b.y4)) / scale;
                if (x1 - x0 <= 0 || y1 - y0 <= 0) continue;

                var rect = new Rect(x0, y0, x1 - x0, y1 - y0);
                var conf = Math.Max(0.3, Math.Min(0.99, line.Confidence <= 0f ? 0.8f : line.Confidence));
                regions.Add(new TextRegion(line.Text, rect, conf)
                {
                    LineIndex = lineOrdinal++,
                    WordIndex = 0,
                    Corners = new List<Point>
                    {
                        new Point(x0, y0), new Point(x1, y0), new Point(x1, y1), new Point(x0, y1)
                    }
                });
            }

            result.Regions = WindowsOcrEngine.DensifyBySourceLine(regions);
            result.Passes = 1;
            result.Tiles = 1;
            result.LanguagesUsed = "auto";
            result.Upscale = scale;
            result.ElapsedMs = sw.ElapsedMilliseconds;
            if (opt.Verbose) Debug.WriteLine("[LiveText] " + result.StatusText);
            return result;
        }

        private static Rect MapBox(OneOcrBox b, double scale)
        {
            var s = scale <= 0 ? 1d : scale;
            var x0 = Math.Min(Math.Min(b.x1, b.x2), Math.Min(b.x3, b.x4)) / s;
            var y0 = Math.Min(Math.Min(b.y1, b.y2), Math.Min(b.y3, b.y4)) / s;
            var x1 = Math.Max(Math.Max(b.x1, b.x2), Math.Max(b.x3, b.x4)) / s;
            var y1 = Math.Max(Math.Max(b.y1, b.y2), Math.Max(b.y3, b.y4)) / s;
            if (x1 - x0 <= 0 || y1 - y0 <= 0) return Rect.Empty;
            return new Rect(x0, y0, x1 - x0, y1 - y0);
        }

        private static List<Point> RectCorners(Rect r)
        {
            return new List<Point>
            {
                new Point(r.X, r.Y), new Point(r.Right, r.Y),
                new Point(r.Right, r.Bottom), new Point(r.X, r.Bottom)
            };
        }

        public async Task<List<TextRegion>> RecognizeTextAsync(BitmapSource image, string language = "auto",
            CancellationToken cancellationToken = default)
        {
            var opt = new OcrOptions();
            var r = await RecognizeDetailedAsync(image, opt, cancellationToken).ConfigureAwait(false);
            return r.Regions;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>
    /// OCR 前置处理：只降不升的长边归一、Fant 重采样、灰度化 + 百分位对比度拉伸、
    /// 暗底反色、OTSU 二值化。全部在托管内存里做，好处是不依赖任何第三方库，
    /// 也便于被 tools/ocr-bench 直接复用。
    ///
    /// 为什么强调 Fant：WPF 默认的 BitmapScalingMode.Linear 在缩小时不做面积加权，
    /// 细笔画直接被锯齿吃掉；v0.5 的「识别率差」主要就毁在这里。
    /// </summary>
    internal static class OcrImagePreprocessor
    {
        // net462 的 TransformedBitmap 不提供可配滤镜，缩放统一走 RenderTargetBitmap +
        // RenderOptions.BitmapScalingMode = Fant；Linear 在缩小时不做面积加权，是 v0.5 的头号杀手。

        /// <summary>长边超过上限时等比降采样；不放大。</summary>
        public static BitmapSource FitToLimit(BitmapSource src, int maxSide)
        {
            var longest = Math.Max(src.PixelWidth, src.PixelHeight);
            if (maxSide <= 0 || longest <= maxSide) return src;
            var s = (double)maxSide / longest;
            return Scale(src, s);
        }

        /// <summary>等比重采样，Fant 滤镜。</summary>
        public static BitmapSource Scale(BitmapSource src, double factor)
        {
            if (Math.Abs(factor - 1d) < 0.0001) return src;
            var w = Math.Max(1, (int)Math.Round(src.PixelWidth * factor));
            var h = Math.Max(1, (int)Math.Round(src.PixelHeight * factor));
            var rtb = new RenderTargetBitmap(w, h, 96d, 96d, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.Fant);
                RenderOptions.SetEdgeMode(dv, EdgeMode.Aliased);
                dc.DrawImage(src, new Rect(0, 0, w, h));
            }
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        /// <summary>取 32 位 BGRA 像素，alpha 强制 255（WinRT OCR 需要有效 alpha）。</summary>
        public static byte[] ToBgra32(BitmapSource src, out int width, out int height, out int stride)
        {
            var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0d);
            width = conv.PixelWidth;
            height = conv.PixelHeight;
            stride = width * 4;
            var buf = new byte[stride * height];
            conv.CopyPixels(buf, stride, 0);
            for (var i = 3; i < buf.Length; i += 4) buf[i] = 255;
            return buf;
        }

        public static BitmapSource FromBgra32(byte[] bgra, int width, int height, int stride)
        {
            var bmp = BitmapSource.Create(width, height, 96d, 96d, PixelFormats.Bgra32, null, bgra, stride);
            bmp.Freeze();
            return bmp;
        }

        /// <summary>256 桶亮度直方图，BT.601 权重。</summary>
        public static int[] LuminanceHistogram(byte[] bgra, int stride, int width, int height)
        {
            var hist = new int[256];
            for (var y = 0; y < height; y++)
            {
                var row = y * stride;
                for (var x = 0; x < width; x++)
                {
                    var p = row + x * 4;
                    var lum = (int)((bgra[p] * 114 + bgra[p + 1] * 587 + bgra[p + 2] * 299) / 1000 + 0.5);
                    hist[lum < 0 ? 0 : lum > 255 ? 255 : lum]++;
                }
            }
            return hist;
        }

        private static int HistogramMedian(int[] hist)
        {
            long total = 0;
            for (var i = 0; i < 256; i++) total += hist[i];
            if (total == 0) return 128;
            long acc = 0;
            for (var i = 0; i < 256; i++)
            {
                acc += hist[i];
                if (acc >= total / 2) return i;
            }
            return 255;
        }

        /// <summary>暗底白字：中位亮度偏低且不是纯黑图时判为反色场景。</summary>
        public static bool LooksLikeDarkField(int[] hist)
        {
            var med = HistogramMedian(hist);
            return med < 110;
        }

        /// <summary>
        /// 灰度化 + 百分位线性拉伸。字与底的对比被拉到接近满量程，
        /// 同时把彩色噪声一并抹掉。loPct/hiPct 用极小分位防止孤立噪点绑架量程。
        /// </summary>
        public static byte[] StretchToGray(byte[] bgra, int stride, int width, int height, double loPct, double hiPct)
        {
            var hist = LuminanceHistogram(bgra, stride, width, height);
            return StretchToGray(bgra, stride, width, height, hist, loPct, hiPct);
        }

        public static byte[] StretchToGray(byte[] bgra, int stride, int width, int height, int[] hist, double loPct, double hiPct)
        {
            long total = 0;
            for (var i = 0; i < 256; i++) total += hist[i];
            var lo = 0;
            var hi = 255;
            if (total > 0)
            {
                long acc = 0;
                var loCut = (long)(total * loPct);
                var hiCut = (long)(total * hiPct);
                for (var i = 0; i < 256; i++)
                {
                    acc += hist[i];
                    if (acc >= loCut) { lo = i; break; }
                }
                acc = 0;
                for (var i = 0; i < 256; i++)
                {
                    acc += hist[i];
                    if (acc >= hiCut) { hi = i; break; }
                }
            }
            var span = hi - lo;
            if (span < 24) return bgra;      // 对比本来就够平，硬拉只会放大噪声

            var lut = new byte[256];
            for (var i = 0; i < 256; i++)
            {
                var v = (i - lo) * 255.0 / span;
                lut[i] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v + 0.5);
            }

            for (var y = 0; y < height; y++)
            {
                var row = y * stride;
                for (var x = 0; x < width; x++)
                {
                    var p = row + x * 4;
                    var lum = (int)((bgra[p] * 114 + bgra[p + 1] * 587 + bgra[p + 2] * 299) / 1000 + 0.5);
                    var v = lut[lum < 0 ? 0 : lum > 255 ? 255 : lum];
                    bgra[p] = v;
                    bgra[p + 1] = v;
                    bgra[p + 2] = v;
                }
            }
            return bgra;
        }

        public static byte[] Invert(byte[] bgra, int stride, int width, int height)
        {
            for (var y = 0; y < height; y++)
            {
                var row = y * stride;
                for (var x = 0; x < width; x++)
                {
                    var p = row + x * 4;
                    bgra[p] = (byte)(255 - bgra[p]);
                    bgra[p + 1] = (byte)(255 - bgra[p + 1]);
                    bgra[p + 2] = (byte)(255 - bgra[p + 2]);
                }
            }
            return bgra;
        }

        /// <summary>OTSU 二值化，前景归黑、背景归白（OCR 习惯的极性）。</summary>
        public static byte[] OtsuBinize(byte[] bgra, int stride, int width, int height, int[] hist)
        {
            long total = 0;
            for (var i = 0; i < 256; i++) total += hist[i];
            if (total == 0) return bgra;

            double sum = 0;
            for (var i = 0; i < 256; i++) sum += i * (double)hist[i];

            double sumB = 0, wB = 0, best = -1, meanB = 0;
            var tBest = 127;
            for (var t = 0; t < 256; t++)
            {
                wB += hist[t];
                if (wB == 0) continue;
                var wF = total - wB;
                if (wF <= 0) break;
                sumB += t * (double)hist[t];
                meanB = sumB / wB;
                var meanF = (sum - sumB) / wF;
                var between = wB * wF * (meanB - meanF) * (meanB - meanF);
                if (between > best) { best = between; tBest = t; }
            }

            for (var y = 0; y < height; y++)
            {
                var row = y * stride;
                for (var x = 0; x < width; x++)
                {
                    var p = row + x * 4;
                    var lum = (int)((bgra[p] * 114 + bgra[p + 1] * 587 + bgra[p + 2] * 299) / 1000 + 0.5);
                    var v = (byte)(lum > tBest ? 255 : 0);
                    bgra[p] = v;
                    bgra[p + 1] = v;
                    bgra[p + 2] = v;
                }
            }
            return bgra;
        }

        /// <summary>
        /// 按倍率自适应需要的放大系数：拿首轮识别的行高中位数与目标字高比。
        /// 返回 1 表示不需要放大。
        /// </summary>
        public static double SuggestedUpscale(IReadOnlyList<int> lineHeightSamples, int targetPx, double maxFactor, long pixelBudget, int width, int height)
        {
            if (lineHeightSamples == null || lineHeightSamples.Count == 0) return 1d;
            var sorted = lineHeightSamples.OrderBy(v => v).ToList();
            // 用 P25 而不是中位数：正文+表格混排的文档里，正文会把中位数撑到达标，
            // 于是最小的那批文字（往往正是漏识别的）永远等不到放大。
            var p25 = sorted[Math.Max(0, (int)(sorted.Count * 0.25) - 1)];
            if (p25 <= 0) return 1d;
            if (p25 < 11) return 1d;      // 低于引擎下限：放大只会把噪声放大成更多垃圾词（bench 实测）
            if (p25 >= targetPx) return 1d;

            var want = (double)targetPx / p25;
            var cap = Math.Sqrt(pixelBudget / (double)(width * height));
            var f = Math.Min(want, Math.Min(maxFactor, cap));
            return f < 1.05 ? 1d : Math.Round(f * 4) / 4;   // 取 0.25 步进，避免无谓的第三次识别
        }

        /// <summary>分块矩形（带重叠），坐标为输入位图像素。</summary>
        public static List<Int32Rect> Tiles(int width, int height, int maxSide, double overlapRatio)
        {
            var list = new List<Int32Rect>();
            if (maxSide <= 0 || Math.Max(width, height) <= maxSide)
            {
                list.Add(new Int32Rect(0, 0, width, height));
                return list;
            }
            var step = Math.Max(1, (int)(maxSide * (1d - overlapRatio)));
            for (var y = 0; y < height; y += step)
                for (var x = 0; x < width; x += step)
                {
                    var w = Math.Min(maxSide, width - x);
                    var h = Math.Min(maxSide, height - y);
                    list.Add(new Int32Rect(x, y, w, h));
                    if (x + w >= width) break;
                }
            return list;
        }

        /// <summary>裁剪出分块（像素级，不做二次缩放）。</summary>
        public static BitmapSource Crop(BitmapSource src, Int32Rect tile)
        {
            if (tile.Width == src.PixelWidth && tile.Height == src.PixelHeight && tile.X == 0 && tile.Y == 0) return src;
            var crop = new CroppedBitmap(src, tile);
            crop.Freeze();
            return crop;
        }
    }
}

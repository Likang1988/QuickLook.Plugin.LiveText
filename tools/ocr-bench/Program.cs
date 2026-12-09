using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.ImageViewer.LiveText;

namespace QuickLook.LiveText.Bench
{
    /// <summary>
    /// 实况文本识别基准。同一批样张跑三种模式：
    ///   v05  复刻 v0.5：Linear 缩放到显示尺寸 + 固定 2x 抓屏
    ///   v06  现行：原图直送 + Fant + 灰度对比度 + 暗底反色 + 字高自适应 + 分块 + 多语言投票
    ///   fast v0.6 关闭全部预处理，用于拆分「引擎本身」与「预处理」各自的贡献
    /// 指标：行覆盖（真值行被完整识别的比例）、词数、CER（归一化字符编辑距离）、耗时。
    /// </summary>
    internal static class Program
    {
        private static readonly string[] Truth =
        {
            "QuickLook 实况文本识别基准样张",
            "第一条：项目排期确认延后两周",
            "第二条：合同金额 128,500.00 元",
            "第三条：请核对附件中的报价单",
            "The quick brown fox jumps over the lazy dog",
            "混合 Mixed 文本 Text 测试 Test 一次",
            "版本号 v0.6.0 构建 20251208",
            "会议室在三层 305，请勿迟到",
            "重要：发票信息填写错误将退回",
            "联系电话 138-0013-8000 转 802",
            "以下字段必填（星号为必填标记）",
            "本报告由 ocr-bench 自动生成"
        };

        private static int Main(string[] args)
        {
            var mode = "run";
            var dir = "samples";
            var how = "v06";
            var quality = 1;
            var outDir = "bench-out";
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == "--gen") mode = "gen";
                else if (args[i] == "--dir") dir = args[++i];
                else if (args[i] == "--mode") how = args[++i];
                else if (args[i] == "--quality") { quality = int.Parse(args[++i], CultureInfo.InvariantCulture); }
                else if (args[i] == "--out") outDir = args[++i];
            }

            var exit = 0;
            var t = new Thread(() =>
            {
                try
                {
                    if (mode == "gen") Generate(Path.GetFullPath(dir));
                    else Run(Path.GetFullPath(dir), how, quality, Path.GetFullPath(outDir));
                }
                catch (Exception ex)
                {
                    Console.WriteLine("失败: " + ex);
                    exit = 1;
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            return exit;
        }

        private static void Generate(string dir)
        {
            Directory.CreateDirectory(dir);
            var specs = new[]
            {
                new[] { "01-zh-1080.png", "1920", "1080", "20", "0", "60", "36" },
                new[] { "02-zh-small.png", "800", "450", "9", "0", "24", "16" },
                new[] { "03-dark-term.png", "1280", "720", "22", "1", "48", "40" },
                new[] { "04-long-4000.png", "4000", "2600", "52", "0", "140", "92" },
                new[] { "05-mixed-1600.png", "1600", "1000", "30", "0", "80", "56" }
            };
            foreach (var s in specs)
            {
                var wpx = int.Parse(s[1], CultureInfo.InvariantCulture);
                var hpx = int.Parse(s[2], CultureInfo.InvariantCulture);
                var font = double.Parse(s[3], CultureInfo.InvariantCulture);
                var bmp = RenderSheet(wpx, hpx, font, s[4] == "1", double.Parse(s[5], CultureInfo.InvariantCulture), double.Parse(s[6], CultureInfo.InvariantCulture));
                File.WriteAllBytes(Path.Combine(dir, s[0]), ToPng(bmp));
                Console.WriteLine("生成 {0} {1}x{2} 字号 {3} {4}", s[0], wpx, hpx, font, s[4] == "1" ? "暗底" : "浅底");
            }
            File.WriteAllLines(Path.Combine(dir, "truth.txt"), Truth, new UTF8Encoding(false));
            Console.WriteLine("真值 12 行写入 truth.txt");
        }

        private static BitmapSource RenderSheet(int w, int h, double fontPx, bool dark, double pad, double lineH)
        {
            var rtb = new RenderTargetBitmap(w, h, 96d, 96d, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                TextOptions.SetTextFormattingMode(dv, TextFormattingMode.Display);
                dc.DrawRectangle(dark ? new SolidColorBrush(Color.FromRgb(24, 24, 24)) : new SolidColorBrush(Colors.White),
                    null, new Rect(0, 0, w, h));
                var typeface = new Typeface(new FontFamily("Microsoft YaHei, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                var brush = new SolidColorBrush(dark ? Color.FromRgb(236, 236, 236) : Color.FromRgb(16, 16, 16));
                for (var i = 0; i < Truth.Length; i++)
                {
                    var ft = new FormattedText(Truth[i], CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                        typeface, fontPx, brush);
                    dc.DrawText(ft, new Point(pad, pad + i * lineH));
                }
            }
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        private static byte[] ToPng(BitmapSource src)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using (var ms = new MemoryStream())
            {
                enc.Save(ms);
                return ms.ToArray();
            }
        }

        private static void Run(string dir, string how, int quality, string outDir)
        {
            Directory.CreateDirectory(outDir);
            var files = Directory.GetFiles(dir, "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
            if (files.Length == 0)
            {
                Console.WriteLine("目录里没有 png，先 --gen");
                return;
            }

            var engine = new WindowsOcrEngine();
            engine.InitializeAsync().GetAwaiter().GetResult();
            Console.WriteLine("引擎 {0} 可用={1} 语言={2}", engine.EngineName, engine.IsAvailable, string.Join(",", engine.SupportedLanguages));
            if (!engine.IsAvailable) return;

            var rows = new List<string>();
            var names = new List<string>();
            var wordSum = 0;
            var covSum = 0;
            var cerSum = 0.0;
            var msSum = 0L;
            foreach (var f in files)
            {
                var img = Load(f);
                var input = how == "v05" ? V05Capture(img, 1200, 800) : (BitmapSource)img;

                var opt = new OcrOptions
                {
                    Quality = quality == 0 ? OcrQuality.Fast : quality == 2 ? OcrQuality.Best : OcrQuality.Balanced,
                    TwoPassScale = how != "fast",
                    PercentileStretch = how != "fast",
                    AutoInvert = how != "fast",
                    Tiling = how != "fast",
                    MultilingualVoting = how != "fast",
                    MultiPass = how != "fast",
                    Verbose = false
                };

                var sw = Stopwatch.StartNew();
                var res = engine.RecognizeDetailedAsync(input, opt, CancellationToken.None).GetAwaiter().GetResult();
                sw.Stop();

                var text = string.Concat(res.Regions.OrderBy(r => r.LineIndex).ThenBy(r => r.WordIndex).Select(r => r.Text));
                var norm = Normalize(text);
                var covered = Truth.Count(line => norm.Contains(Normalize(line)));
                var cer = Cer(norm, string.Concat(Truth.Select(Normalize)));

                File.WriteAllText(Path.Combine(outDir, Path.GetFileNameWithoutExtension(f) + "." + how + ".txt"), text);
                names.Add(Path.GetFileName(f));
                rows.Add(string.Format("| {0} | {1}x{2} → {3}x{4} | {5} | {6}/{7} | {8:0.0}% | {9} ms |", Path.GetFileName(f), img.PixelWidth, img.PixelHeight, input.PixelWidth, input.PixelHeight, res.Regions.Count, covered, Truth.Length, cer * 100, sw.ElapsedMilliseconds));
                wordSum += res.Regions.Count;
                covSum += covered;
                cerSum += cer;
                msSum += sw.ElapsedMilliseconds;
                Console.WriteLine("{0}: 词 {1} 行覆盖 {2}/{3} CER {4:0.0}% {5}ms（送识别 {6}x{7}，放大 {8:0.#}x，块 {9}，反色 {10}，{11} 路）",
                    Path.GetFileName(f), res.Regions.Count, covered, Truth.Length, cer * 100, sw.ElapsedMilliseconds,
                    input.PixelWidth, input.PixelHeight, res.Upscale, res.Tiles, res.Inverted, res.Passes);
            }

            Console.WriteLine();
            Console.WriteLine("MODE=" + how + " quality=" + quality);
            Console.WriteLine("| 样张 | 原图 | 词数 | 行覆盖 | CER | 耗时 |");
            Console.WriteLine("|---|---|---|---|---|---|");
            foreach (var r in rows) Console.WriteLine(r);
            Console.WriteLine("汇总: 词 {0} · 行覆盖 {1}/{2} · 平均 CER {3:0.0}% · 平均 {4}ms",
                wordSum, covSum, Truth.Length * files.Length, cerSum * 100 / files.Length, msSum / files.Length);
        }

        private static BitmapSource V05Capture(BitmapSource src, double viewW, double viewH)
        {
            var fit = Math.Min(viewW / src.Width, viewH / src.Height);
            var w = Math.Max(1, (int)(src.Width * fit * 2));
            var h = Math.Max(1, (int)(src.Height * fit * 2));
            var rtb = new RenderTargetBitmap(w, h, 96 * 2, 96 * 2, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.Linear);
                dc.DrawImage(src, new Rect(0, 0, w, h));
            }
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        private static BitmapSource Load(string path)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }

        private static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (var c in s)
            {
                if (char.IsWhiteSpace(c) || char.IsPunctuation(c) || char.IsSymbol(c)) continue;
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        private static double Cer(string got, string want)
        {
            if (string.IsNullOrEmpty(want)) return 0;
            if (got.Length > 4000) got = got.Substring(0, 4000);
            var n = want.Length;
            var m = got.Length;
            var prev = new int[m + 1];
            var cur = new int[m + 1];
            for (var j = 0; j <= m; j++) prev[j] = j;
            for (var i = 1; i <= n; i++)
            {
                cur[0] = i;
                for (var j = 1; j <= m; j++)
                {
                    var cost = want[i - 1] == got[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                }
                var t = prev;
                prev = cur;
                cur = t;
            }
            return prev[m] / (double)n;
        }
    }
}

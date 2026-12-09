using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.ImageViewer.LiveText;

namespace ParaTest
{
    internal static class Program
    {
        private static string Cut(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= 18 ? s : s.Substring(0, 18) + "…";
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            var engine = new OneOcrEngine();
            if (!engine.IsAvailableAsync().GetAwaiter().GetResult())
            {
                Console.WriteLine("OneOCR unavailable");
                return 2;
            }

            foreach (var path in args.Where(File.Exists))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(Path.GetFullPath(path));
                bmp.EndInit();
                bmp.Freeze();

                var opt = new OcrOptions { MaxImageSize = 2600, MinTextHeightPx = 24, TwoPassScale = true };
                var res = engine.RecognizeDetailedAsync(bmp, opt, CancellationToken.None).GetAwaiter().GetResult();
                var mgr = new TextSelectionManager();
                mgr.TextRegions = res.Regions;

                var lines = mgr.BuildLines(false);
                if (lines.Count > 1)
                {
                    var cws = res.Regions.Where(r => r.Text != null && r.Text.Length > 0 && r.BoundingBox.Width > 0)
                        .Select(r => r.BoundingBox.Width / r.Text.Length).OrderBy(v => v).ToList();
                    var charW = cws.Count > 0 ? cws[cws.Count / 2] : 10d;
                    var bodyLeft = lines.Min(l => l.Box.Left);
                    var maxRight = lines.Max(l => l.Box.Right);
                    var rights = lines.Select(l => l.Box.Right).OrderBy(v => v).ToList();
                    var p90Right = rights[(int)(rights.Count * 0.9)];
                    Console.WriteLine("debug charW=" + charW.ToString("0.0") + " maxRight=" + maxRight.ToString("0") + " p90Right=" + p90Right.ToString("0") + " bodyLeft=" + bodyLeft.ToString("0"));
                    for (var i = 1; i < Math.Min(lines.Count, 14); i++)
                    {
                        var p = lines[i - 1]; var c = lines[i];
                        var h = Math.Max(1d, Math.Max(p.Box.Height, c.Box.Height));
                        var gap = (c.Box.Top - p.Box.Bottom) / h;
                        var indent = (c.Box.Left - bodyLeft) / charW;
                        var prevShort = (maxRight - p.Box.Right) / charW;
                        Console.WriteLine(string.Format("  {0}->{1} gap={2:0.00}h indent={3:0.0}c prevRightSlack={4:0.0}c  prev='{5}' cur='{6}'",
                            i - 1, i, gap, indent, prevShort, Cut(p.Text), Cut(c.Text)));
                    }
                }
                if (lines.Count > 1)
                {
                    var cws = res.Regions.Where(r => r.Text != null && r.Text.Length > 0 && r.BoundingBox.Width > 0)
                        .Select(r => r.BoundingBox.Width / r.Text.Length).OrderBy(v => v).ToList();
                    var charW = cws.Count > 0 ? cws[cws.Count / 2] : 10d;
                    Func<IEnumerable<double>, double> med = vs => { var a = vs.OrderBy(v => v).ToList(); return a.Count == 0 ? 0 : (a.Count % 2 == 1 ? a[a.Count / 2] : (a[a.Count / 2 - 1] + a[a.Count / 2]) / 2); };
                    var bodyLeft = med(lines.Select(l => l.Box.Left));
                    var bodyRight = med(lines.Select(l => l.Box.Right));
                    var bodyH = med(lines.Select(l => l.Box.Height));
                    var gaps = new List<double>();
                    for (var i = 1; i < lines.Count; i++) gaps.Add(lines[i].Box.Top - lines[i - 1].Box.Bottom);
                    var typicalGap = med(gaps);
                    Console.WriteLine(string.Format("stats charW={0:0.0} bodyLeft={1:0} bodyRight={2:0} bodyH={3:0.0} typicalGap={4:0.0}", charW, bodyLeft, bodyRight, bodyH, typicalGap));
                    for (var i = 1; i < Math.Min(lines.Count, 16); i++)
                    {
                        var p = lines[i - 1]; var c = lines[i];
                        var gap = c.Box.Top - p.Box.Bottom;
                        var indent = (c.Box.Left - bodyLeft) / charW;
                        var prevShort = (bodyRight - p.Box.Right) / charW;
                        var ends = p.Text.TrimEnd().EndsWith("。") || p.Text.TrimEnd().EndsWith("；") || p.Text.TrimEnd().EndsWith("，");
                        Console.WriteLine(string.Format("  {0}->{1} gap={2:0.0} lim={3:0.0} indent={4:0.0}c prevSlack={5:0.0}c prevEnds='{6}' | {7} => {8}",
                            i - 1, i, gap, typicalGap + bodyH * 0.5, indent, prevShort, p.Text.Substring(Math.Max(0, p.Text.Length - 1)), Cut(c.Text),
                            gap > typicalGap + bodyH * 0.5 ? "GAP" : (indent > charW * 1.0 && prevShort > 2.0 ? "SHORT+INDENT" : "join")));
                    }
                }
                var para = mgr.GetSmartParagraphText();
                var merged = mgr.GetMergedText();
                Console.WriteLine("=== " + Path.GetFileName(path) + "  regions=" + res.Regions.Count +
                                  "  paragraphs=" + para.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries).Length +
                                  "  chars=" + para.Length);
                Console.WriteLine("--- 段落排版（前 30 段）---");
                foreach (var line in para.Split(new[] { Environment.NewLine }, StringSplitOptions.None).Take(30))
                    Console.WriteLine(line);
                Console.WriteLine("--- 合并多行（前 200 字）---");
                Console.WriteLine(merged.Length <= 200 ? merged : merged.Substring(0, 200));
            }
            return 0;
        }
    }
}

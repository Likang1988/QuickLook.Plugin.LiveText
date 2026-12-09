using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using PaddleOCRSharp;

namespace OcrSpike
{
    internal static class Program
    {
        private static string SafeMessage(Exception ex)
        {
            try { return ex.Message; } catch { return "<no message>"; }
        }

        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            var maxSide = 2600;
            var files = new List<string>();
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == "--max-side") { maxSide = int.Parse(args[++i]); continue; }
                files.Add(args[i]);
            }
            if (files.Count == 0)
            {
                Console.WriteLine("usage: ocr-spike [--max-side N] <img...>");
                return 1;
            }

            var cfg = OCRModelConfig.V6_Small;
            var prm = new OCRParameter
            {
                cpu_math_library_num_threads = 8,
                enable_mkldnn = true,
                det = true,
                rec = true,
                cls = true,
                max_side_len = maxSide,
                det_db_thresh = 0.3f,
                det_db_box_thresh = 0.4f,
                det_db_unclip_ratio = 1.6f
            };

            var sw = Stopwatch.StartNew();
            PaddleOCREngine engine;
            try
            {
                engine = new PaddleOCREngine(cfg, prm);
            }
            catch (Exception ex)
            {
                Console.WriteLine("INIT FAIL: " + ex.GetType().FullName + " | " + SafeMessage(ex));
                if (ex.InnerException != null) Console.WriteLine("  inner: " + ex.InnerException.GetType().FullName + " | " + SafeMessage(ex.InnerException));
                return 2;
            }
            try
            {
                Console.WriteLine("engine init: " + sw.ElapsedMilliseconds + " ms, maxSide=" + maxSide);
                foreach (var f in files)
                {
                    if (!File.Exists(f)) { Console.WriteLine("missing: " + f); continue; }
                    var t = Stopwatch.StartNew();
                    var r = engine.DetectText(f);
                    t.Stop();
                    var blocks = r?.TextBlocks ?? new List<TextBlock>();
                    var chars = blocks.Sum(b => (b.Text ?? "").Length);
                    var low = blocks.Count(b => b.Score < 0.6f);
                    Console.WriteLine(string.Format("{0}: lines={1} chars={2} lowScore={3} {4}ms",
                        Path.GetFileName(f), blocks.Count, chars, low, t.ElapsedMilliseconds));
                    var outPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(f)), Path.GetFileNameWithoutExtension(f) + ".paddle.txt");
                    File.WriteAllLines(outPath, blocks.Select(b => b.Text), new UTF8Encoding(false));
                }
            }
            finally
            {
                engine.Dispose();
            }
            return 0;
        }
    }
}

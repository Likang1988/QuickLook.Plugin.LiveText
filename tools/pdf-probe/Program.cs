using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.ImageViewer.LiveText;
using QuickLook.Plugin.ImageViewer.LiveText.Pdf;

namespace PdfProbe
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try { return Run(args); }
            catch (Exception ex)
            {
                Console.WriteLine("EX: " + ex.GetType().FullName);
                Console.WriteLine("MSG: " + ex.Message);
                Console.WriteLine("STACK: " + (ex.StackTrace ?? ""));
                var inner = ex.InnerException;
                while (inner != null)
                {
                    Console.WriteLine("INNER: " + inner.GetType().FullName + " :: " + inner.Message);
                    inner = inner.InnerException;
                }
                return 3;
            }
        }

        private static int Run(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            if (args.Length >= 3 && args[0] == "--gen-scan")
            {
                GenerateScannedPdf(args[1], args[2]);
                return 0;
            }

            var path = args[0];
            var pageIndex = args.Length > 1 ? int.Parse(args[1]) : 0;
            var scale = args.Length > 2 ? double.Parse(args[2]) : 2.0;

            using (var doc = PdfiumDocument.Open(path))
            {
                Console.WriteLine("pages=" + doc.PageCount + " size0=" + doc.GetPageSize(0));
                if (args.Contains("--dump")) foreach (var d in doc.DebugDumpChars(pageIndex, 10)) Console.WriteLine("  dbg: " + d);
                var data = doc.RenderPage(pageIndex, scale);
                Console.WriteLine("render: " + data.Width + "x" + data.Height + " chars=" + data.CharCount + " regions=" + data.Regions.Count + " hasTextLayer=" + data.HasTextLayer);
                var lines = data.Regions.GroupBy(r => r.LineIndex).OrderBy(g => g.Key).Take(6)
                    .Select(g => string.Join(" | ", g.OrderBy(r => r.WordIndex).Select(r => r.Text)));
                foreach (var l in lines) Console.WriteLine("  line: " + l);

                if (!data.HasTextLayer || args.Contains("--ocr"))
                {
                    var engine = new OneOcrEngine();
                    if (!engine.IsAvailableAsync().GetAwaiter().GetResult())
                    {
                        Console.WriteLine("OCR unavailable");
                    }
                    else
                    {
                        var opt = new OcrOptions { MaxImageSize = 2600, MinTextHeightPx = 24, TwoPassScale = true };
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        var res = engine.RecognizeDetailedAsync(data.ToBitmapSource(), opt).GetAwaiter().GetResult();
                        sw.Stop();
                        Console.WriteLine("OCR: regions=" + (res?.Regions?.Count ?? 0) + " in " + sw.ElapsedMilliseconds + "ms");
                        foreach (var g in (res?.Regions ?? new List<TextRegion>()).GroupBy(r => r.LineIndex).OrderBy(g => g.Key).Take(4))
                            Console.WriteLine("  ocr-line: " + string.Join("", g.OrderBy(r => r.WordIndex).Select(r => r.Text)));
                    }
                }

                var png = Path.Combine(Path.GetTempPath(), "pdfprobe-page" + pageIndex + ".png");
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(data.ToBitmapSource()));
                using (var fs = File.Create(png)) encoder.Save(fs);
                Console.WriteLine("png=" + png);
            }
            return 0;
        }

        /// <summary>把一张图片包成单页 PDF（DCTDecode），用来验证"扫描版 PDF"的 OCR 路径。</summary>
        private static void GenerateScannedPdf(string imagePath, string outPath)
        {
            byte[] jpeg;
            using (var src = new System.Drawing.Bitmap(imagePath))
            using (var ms = new MemoryStream())
            {
                src.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                jpeg = ms.ToArray();
            }

            double wPt, hPt;
            using (var src = new System.Drawing.Bitmap(imagePath))
            {
                wPt = src.Width * 72.0 / 150.0;
                hPt = src.Height * 72.0 / 150.0;
            }

            var objects = new List<byte[]>();
            void Add(string s) => objects.Add(Encoding.ASCII.GetBytes(s));

            Add("<< /Type /Catalog /Pages 2 0 R >>");
            Add("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
            Add("<</Type /Page /Parent 2 0 R /MediaBox [0 0 " + wPt.ToString("0.##") + " " + hPt.ToString("0.##") +
                "] /Resources << /XObject << /Im0 4 0 R >> >> /Contents 5 0 R >>");
            // image object header built separately (binary stream)
            var imgHeader = Encoding.ASCII.GetBytes("<< /Type /XObject /Subtype /Image /Width " + new System.Drawing.Bitmap(imagePath).Width +
                " /Height " + new System.Drawing.Bitmap(imagePath).Height +
                " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + jpeg.Length + " >>\nstream\n");
            var trailer = Encoding.ASCII.GetBytes("\nendstream");
            var imgObj = new byte[imgHeader.Length + jpeg.Length + trailer.Length];
            Buffer.BlockCopy(imgHeader, 0, imgObj, 0, imgHeader.Length);
            Buffer.BlockCopy(jpeg, 0, imgObj, imgHeader.Length, jpeg.Length);
            Buffer.BlockCopy(trailer, 0, imgObj, imgHeader.Length + jpeg.Length, trailer.Length);
            objects.Add(imgObj);
            var content = "q " + wPt.ToString("0.##") + " 0 0 " + hPt.ToString("0.##") + " 0 0 cm /Im0 Do Q";
            Add("<< /Length " + content.Length + " >>\nstream\n" + content + "\nendstream");

            using (var fs = File.Create(outPath))
            {
                var offsets = new List<long>();
                void Write(string s) { var b = Encoding.ASCII.GetBytes(s); fs.Write(b, 0, b.Length); }
                Write("%PDF-1.4\n");
                for (var i = 0; i < objects.Count; i++)
                {
                    offsets.Add(fs.Position);
                    Write((i + 1) + " 0 obj\n");
                    fs.Write(objects[i], 0, objects[i].Length);
                    Write("\nendobj\n");
                }
                var xrefPos = fs.Position;
                Write("xref\n0 " + (objects.Count + 1) + "\n");
                Write("0000000000 65535 f \n");
                foreach (var off in offsets) Write(off.ToString("0000000000") + " 00000 n \n");
                Write("trailer\n<< /Size " + (objects.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xrefPos + "\n%%EOF\n");
            }
            Console.WriteLine("generated: " + outPath + " (" + new FileInfo(outPath).Length + " bytes)");
        }
    }
}

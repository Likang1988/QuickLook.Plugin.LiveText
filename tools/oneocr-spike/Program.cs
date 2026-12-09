using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace OneOcrSpike
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct ImageInfo
    {
        public int type;
        public int width;
        public int height;
        public int reserved;
        public long step;
        public IntPtr data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BBox
    {
        public float x1, y1, x2, y2, x3, y3, x4, y4;
    }

    internal static class Native
    {
        private const string Dll = "oneocr.dll";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetDllDirectoryW(string path);

        [DllImport(Dll)] public static extern uint CreateOcrInitOptions(out long init);
        [DllImport(Dll)] public static extern uint OcrInitOptionsSetUseModelDelayLoad(long init, byte value);
        [DllImport(Dll)] public static extern uint CreateOcrPipeline(string modelPath, string key, long init, out long pipeline);
        [DllImport(Dll)] public static extern uint CreateOcrProcessOptions(out long po);
        [DllImport(Dll)] public static extern uint OcrProcessOptionsSetMaxRecognitionLineCount(long po, uint count);
        [DllImport(Dll)] public static extern uint RunOcrPipeline(long pipeline, ref ImageInfo img, long po, out long result);
        [DllImport(Dll)] public static extern uint GetImageAngle(long result, out float angle);
        [DllImport(Dll)] public static extern uint GetOcrLineCount(long result, out ulong count);
        [DllImport(Dll)] public static extern uint GetOcrLine(long result, ulong index, out long line);
        [DllImport(Dll)] public static extern uint GetOcrLineContent(long line, out IntPtr text);
        [DllImport(Dll)] public static extern uint GetOcrLineBoundingBox(long line, out IntPtr bbox);
        [DllImport(Dll)] public static extern uint GetOcrLineStyle(long line, out int style, out float conf);
        [DllImport(Dll)] public static extern uint GetOcrLineWordCount(long line, out ulong count);
        [DllImport(Dll)] public static extern uint GetOcrWord(long line, ulong index, out long word);
        [DllImport(Dll)] public static extern uint GetOcrWordContent(long word, out IntPtr text);
        [DllImport(Dll)] public static extern uint GetOcrWordBoundingBox(long word, out IntPtr bbox);
        [DllImport(Dll)] public static extern uint GetOcrWordConfidence(long word, out float conf);
        [DllImport(Dll)] public static extern void ReleaseOcrResult(long result);
        [DllImport(Dll)] public static extern void ReleaseOcrPipeline(long pipeline);
        [DllImport(Dll)] public static extern void ReleaseOcrInitOptions(long init);
        [DllImport(Dll)] public static extern void ReleaseOcrProcessOptions(long po);
    }

    internal static class Program
    {
        private const string ModelKey = "kj)TGtrK>f]b[Piow.gU+nC@s\"\"\"\"\"\"4";

        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            var dir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "oneocr"));
            if (!Directory.Exists(dir)) dir = Path.GetFullPath("oneocr");
            Console.WriteLine("oneocr dir: " + dir);
            Native.SetDllDirectoryW(dir);

            long init = 0, pipeline = 0, po = 0;
            try
            {
                var st = Native.CreateOcrInitOptions(out init);
                if (st != 0) { Console.WriteLine("CreateOcrInitOptions failed: " + st); return 2; }
                Native.OcrInitOptionsSetUseModelDelayLoad(init, 0);
                var model = Path.Combine(dir, "oneocr.onemodel");
                st = Native.CreateOcrPipeline(model, ModelKey, init, out pipeline);
                if (st != 0) { Console.WriteLine("CreateOcrPipeline failed: " + st); return 3; }
                st = Native.CreateOcrProcessOptions(out po);
                Native.OcrProcessOptionsSetMaxRecognitionLineCount(po, 1000);

                foreach (var f in args.Where(File.Exists))
                {
                    var t = Stopwatch.StartNew();
                    var lines = Run(pipeline, po, f);
                    t.Stop();
                    var chars = lines.Sum(x => x.Text.Length);
                    Console.WriteLine(string.Format("{0}: lines={1} chars={2} {3}ms avg-word-conf=[{4}]", Path.GetFileName(f), lines.Count, chars, t.ElapsedMilliseconds,
                        string.Join(",", lines.Select(x => x.Words + ":" + x.Conf.ToString("0.00")))));
                    File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(f)), Path.GetFileNameWithoutExtension(f) + ".oneocr.txt"),
                        lines.Select(x => x.Text), new UTF8Encoding(false));
                }
            }
            finally
            {
                if (po != 0) Native.ReleaseOcrProcessOptions(po);
                if (pipeline != 0) Native.ReleaseOcrPipeline(pipeline);
                if (init != 0) Native.ReleaseOcrInitOptions(init);
            }
            return 0;
        }

        private sealed class Line { public string Text; public BBox Box; public float Conf; public string Words; }

        private static string PtrToUtf8(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            var len = 0;
            while (Marshal.ReadByte(p, len) != 0) len++;
            var buf = new byte[len];
            Marshal.Copy(p, buf, 0, len);
            return Encoding.UTF8.GetString(buf);
        }

        private static List<Line> Run(long pipeline, long po, string path)
        {
            var list = new List<Line>();
            using (var bmp = new Bitmap(path))
            using (var bgra = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(bgra)) g.DrawImageUnscaled(bmp, 0, 0);
                var data = bgra.LockBits(new Rectangle(0, 0, bgra.Width, bgra.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    var img = new ImageInfo { type = 3, width = bgra.Width, height = bgra.Height, step = data.Stride, data = data.Scan0 };
                    long result;
                    var st = Native.RunOcrPipeline(pipeline, ref img, po, out result);
                    if (st != 0) { Console.WriteLine("  RunOcrPipeline: " + st); return list; }
                    try
                    {
                        ulong n;
                        Native.GetOcrLineCount(result, out n);
                        for (ulong i = 0; i < n; i++)
                        {
                            long line;
                            if (Native.GetOcrLine(result, i, out line) != 0) continue;
                            IntPtr tp, bp;
                            var lineObj = new Line();
                            Native.GetOcrLineContent(line, out tp);
                            lineObj.Text = PtrToUtf8(tp);
                            if (Native.GetOcrLineBoundingBox(line, out bp) != 0 || bp == IntPtr.Zero) { }
                            else lineObj.Box = (BBox)Marshal.PtrToStructure(bp, typeof(BBox));
                            int style;
                            float conf;
                            var st2 = Native.GetOcrLineStyle(line, out style, out conf);
                            ulong wc = 0;
                            Native.GetOcrLineWordCount(line, out wc);
                            float wsum = 0; var wcnt = 0;
                            for (ulong wi = 0; wi < wc; wi++) { long wh; float wcf; if (Native.GetOcrWord(line, wi, out wh) == 0 && Native.GetOcrWordConfidence(wh, out wcf) == 0) { wsum += wcf; wcnt++; } }
                            lineObj.Conf = wcnt > 0 ? wsum / wcnt : (st2 == 0 ? conf : -1f);
                            lineObj.Words = "" + wcnt;
                            list.Add(lineObj);
                        }
                    }
                    finally { Native.ReleaseOcrResult(result); }
                }
                finally { bgra.UnlockBits(data); }
            }
            return list;
        }
    }
}

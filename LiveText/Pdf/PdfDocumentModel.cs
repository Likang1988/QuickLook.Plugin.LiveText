using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.ImageViewer.LiveText.Pdf
{
    /// <summary>一页的渲染结果：位图 + 文本层区域（无文本层时为空，交给 OCR）。</summary>
    internal sealed class PdfPageData
    {
        public int Index;
        public int Width;
        public int Height;
        public byte[] Bgra;
        public int Stride;
        public double PxPerPoint;
        public List<TextRegion> Regions = new List<TextRegion>();
        public int CharCount;
        public bool HasTextLayer => CharCount >= 8 && Regions.Count > 0;

        public BitmapSource ToBitmapSource()
        {
            var bmp = BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr32, null, Bgra, Stride);
            bmp.Freeze();
            return bmp;
        }
    }

    /// <summary>把 pdfium 文档按页渲染，并把文本层转成与 OCR 一致的词级 TextRegion。</summary>
    internal sealed class PdfiumDocument : IDisposable
    {
        private IntPtr _doc;
        private FileStream _stream;
        private PdfiumNative.GetBlockDelegate _getBlock;
        // pdfium 的 document 句柄不是线程安全的；缩略图与正文渲染并发时要串行化
        private readonly object _gate = new object();

        public string Path { get; private set; }
        public int PageCount { get; private set; }

        private PdfiumDocument(IntPtr doc, string path, int pageCount, FileStream stream, PdfiumNative.GetBlockDelegate getBlock)
        {
            _doc = doc;
            Path = path;
            PageCount = pageCount;
            _stream = stream;
            _getBlock = getBlock;
        }

        /// <summary>
        /// 用自定义读取回调打开：Windows 上 FPDF_LoadDocument 只接受 ANSI 路径，中文/其他 Unicode 文件名会失败。
        /// 回调与 FileStream 生命周期绑定到本对象。
        /// </summary>
        public static PdfiumDocument Open(string path)
        {
            FileStream stream = null;
            PdfiumNative.GetBlockDelegate getBlock = null;
            try
            {
                stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var length = (uint)Math.Min(int.MaxValue, stream.Length);
                var local = stream;
                getBlock = (IntPtr param, uint position, IntPtr buffer, uint size) =>
                {
                    try
                    {
                        lock (local)
                        {
                            local.Position = position;
                            var want = (int)Math.Min(size, local.Length - position);
                            if (want <= 0) return 0;
                            var temp = new byte[want];
                            var read = local.Read(temp, 0, want);
                            if (read <= 0) return 0;
                            Marshal.Copy(temp, 0, buffer, read);
                            return 1;
                        }
                    }
                    catch
                    {
                        return 0;
                    }
                };

                var access = new PdfiumNative.FPDF_FILEACCESS
                {
                    FileLen = length,
                    GetBlock = Marshal.GetFunctionPointerForDelegate(getBlock),
                    Param = IntPtr.Zero
                };
                var doc = PdfiumNative.OpenDocumentFromAccess(ref access, null);
                if (doc == IntPtr.Zero)
                {
                    var why = PdfiumNative.DescribeLastError();
                    throw new InvalidOperationException(Loc.F("pdfium 打不开该 PDF：{0}", "pdfium could not open this PDF: {0}", why));
                }
                GC.KeepAlive(getBlock);
                var count = PdfiumNative.GetPageCount(doc);
                if (count <= 0)
                {
                    PdfiumNative.CloseDocument(doc);
                    throw new InvalidOperationException(Loc.Get("PDF 没有页面", "The PDF has no pages"));
                }
                return new PdfiumDocument(doc, path, count, stream, getBlock);
            }
            catch
            {
                try { stream?.Dispose(); } catch { }
                throw;
            }
        }

        /// <summary>页面尺寸（点，1/72 英寸）。</summary>
        public Size GetPageSize(int index)
        {
            lock (_gate)
            {
                var page = PdfiumNative.LoadPage(_doc, index);
                if (page == IntPtr.Zero) return new Size(595, 842);
                try
                {
                    return new Size(PdfiumNative.PageWidth(page), PdfiumNative.PageHeight(page));
                }
                finally
                {
                    PdfiumNative.ClosePage(page);
                }
            }
        }

        public PdfPageData RenderPage(int index, double pxPerPoint)
        {
            lock (_gate)
            {
                return RenderPageCore(index, pxPerPoint);
            }
        }

        private PdfPageData RenderPageCore(int index, double pxPerPoint)
        {
            var page = PdfiumNative.LoadPage(_doc, index);
            if (page == IntPtr.Zero) throw new InvalidOperationException(Loc.F("pdfium 打不开第 {0} 页", "pdfium could not open page {0}", index + 1));
            try
            {
                var wPt = PdfiumNative.PageWidth(page);
                var hPt = PdfiumNative.PageHeight(page);
                var w = Math.Max(1, (int)Math.Round(wPt * pxPerPoint));
                var h = Math.Max(1, (int)Math.Round(hPt * pxPerPoint));
                var stride = w * 4;
                var buffer = new byte[stride * h];
                var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                try
                {
                    var bitmap = PdfiumNative.CreateBitmap(w, h, handle.AddrOfPinnedObject(), stride);
                    try
                    {
                        PdfiumNative.FillWhite(bitmap, w, h);
                        PdfiumNative.Render(bitmap, page, w, h);
                    }
                    finally
                    {
                        PdfiumNative.DestroyBitmap(bitmap);
                    }
                }
                finally
                {
                    handle.Free();
                }

                var data = new PdfPageData
                {
                    Index = index,
                    Width = w,
                    Height = h,
                    Bgra = buffer,
                    Stride = stride,
                    PxPerPoint = pxPerPoint
                };

                var textPage = PdfiumNative.LoadTextPage(page);
                if (textPage != IntPtr.Zero)
                {
                    try
                    {
                        data.CharCount = PdfiumNative.CountChars(textPage);
                        data.Regions = ExtractRegions(textPage, hPt, pxPerPoint);
                    }
                    finally
                    {
                        PdfiumNative.CloseTextPage(textPage);
                    }
                }
                return data;
            }
            finally
            {
                PdfiumNative.ClosePage(page);
            }
        }

        /// <summary>调试：把前 N 个字符的 unicode 与矩形打出来，定位文本层解析问题。</summary>
        internal List<string> DebugDumpChars(int pageIndex, int max)
        {
            var list = new List<string>();
            var page = PdfiumNative.LoadPage(_doc, pageIndex);
            if (page == IntPtr.Zero) return list;
            try
            {
                var textPage = PdfiumNative.LoadTextPage(page);
                if (textPage == IntPtr.Zero) return list;
                try
                {
                    var count = PdfiumNative.CountChars(textPage);
                    list.Add("pageHeight=" + PdfiumNative.PageHeight(page) + " count=" + count);
                    list.Add("text[0..60]='" + PdfiumNative.GetText(textPage, 0, 60) + "'");
                    for (var i = 0; i < Math.Min(count, max); i++)
                    {
                        var code = PdfiumNative.GetUnicode(textPage, i);
                        var ok = PdfiumNative.TryGetCharRect(textPage, i, out var l, out var t, out var r, out var b);
                        double fs = PdfiumNative.GetFontSize(textPage, i);
                        var okBox = PdfiumNative.TryGetCharBox(textPage, i, out var bl, out var br, out var bb, out var bt);
                        list.Add(i + " u=" + code + " '" + (char)code + "' GetRectOK=" + ok + " GetCharBoxOK=" + okBox +
                                 " rect=" + l.ToString("0.0") + "," + t.ToString("0.0") + "," + r.ToString("0.0") + "," + b.ToString("0.0") +
                                 " box=" + bl.ToString("0.0") + "," + bt.ToString("0.0") + "," + br.ToString("0.0") + "," + bb.ToString("0.0") + " fs=" + fs.ToString("0.0"));
                    }
                }
                finally { PdfiumNative.CloseTextPage(textPage); }
            }
            finally { PdfiumNative.ClosePage(page); }
            return list;
        }

        /// <summary>
        /// 文本层字符 → 词级 TextRegion。坐标：pdfium 页面坐标（点，y 向上）→ 渲染位图像素。
        /// 行内按空白/间距/CJK 边界切词；CJK 单字成词，保证选区精确到字。
        /// </summary>
        private static List<TextRegion> ExtractRegions(IntPtr textPage, double pageHeightPt, double pxPerPoint)
        {
            var regions = new List<TextRegion>();
            var count = PdfiumNative.CountChars(textPage);
            if (count <= 0) return regions;

            var lineChars = new List<PdfChar>();
            var lineIndex = 0;

            void FlushLine()
            {
                if (lineChars.Count == 0) return;
                var wordIndex = 0;
                var i = 0;
                while (i < lineChars.Count)
                {
                    var ch = lineChars[i];
                    if (ch.IsWhitespace) { i++; continue; }

                    var start = i;
                    if (IsCjk(ch.Ch))
                    {
                        i++;
                    }
                    else
                    {
                        i++;
                        while (i < lineChars.Count && !lineChars[i].IsWhitespace)
                        {
                            var prev = lineChars[i - 1];
                            var cur = lineChars[i];
                            if (IsCjk(cur.Ch)) break;
                            var gap = cur.Left - prev.Right;
                            if (gap > Math.Max(1.5, cur.FontSize * 0.35)) break;
                            i++;
                        }
                    }

                    var text = string.Empty;
                    double left = double.MaxValue, top = double.MinValue, right = double.MinValue, bottom = double.MaxValue;
                    double fontSize = 0;
                    for (var k = start; k < i; k++)
                    {
                        var c = lineChars[k];
                        if (c.IsWhitespace) continue;
                        text += c.Ch;
                        left = Math.Min(left, c.Left);
                        right = Math.Max(right, c.Right);
                        top = Math.Max(top, c.Top);
                        bottom = Math.Min(bottom, c.Bottom);
                        if (c.FontSize > fontSize) fontSize = c.FontSize;
                    }
                    if (text.Length == 0) continue;

                    var x = left * pxPerPoint;
                    var y = (pageHeightPt - top) * pxPerPoint;
                    var wpx = (right - left) * pxPerPoint;
                    var hpx = (top - bottom) * pxPerPoint;
                    if (wpx <= 0.5 || hpx <= 0.5) continue;

                    regions.Add(new TextRegion(text, new Rect(x, y, wpx, hpx), 0.99)
                    {
                        LineIndex = lineIndex,
                        WordIndex = wordIndex++
                    });
                }
                lineIndex++;
                lineChars.Clear();
            }

            for (var idx = 0; idx < count; idx++)
            {
                var code = PdfiumNative.GetUnicode(textPage, idx);
                if (code == 0) continue;
                var ch = (char)code;
                if (ch == '\r' || ch == '\n')
                {
                    FlushLine();
                    continue;
                }
                // 这个 pdfium 构建里 FPDFText_GetRect 一律返回失败，用 FPDFText_GetCharBox（left,right,bottom,top，y 向上）
                if (!PdfiumNative.TryGetCharBox(textPage, idx, out var left, out var right, out var bottom, out var top))
                    continue;
                if (top < bottom) { var t = top; top = bottom; bottom = t; }
                if (right < left) { var t2 = right; right = left; left = t2; }
                double size;
                try { size = PdfiumNative.GetFontSize(textPage, idx); }
                catch { size = 10; }
                if (size <= 0) size = 10;

                // 换行兜底：字符流里缺换行标记时，用竖向位置判断。
                // 注意：pdfium 在独立文本对象之间会插入零宽空白，字号读数只有 1.0——
                // 拿它当基准会把同一行的单元格切成各自一行（表格因此拼不出来）。
                // 所以：空白字符不参与判行，基准取行内最后一个非空白字符。
                if (lineChars.Count > 0 && !IsWhitespaceChar(ch))
                {
                    PdfChar last = null;
                    for (var k = lineChars.Count - 1; k >= 0; k--)
                    {
                        if (lineChars[k].IsWhitespace) continue;
                        last = lineChars[k];
                        break;
                    }
                    if (last != null)
                    {
                        var refSize = Math.Max(4d, Math.Max(size, last.FontSize));
                        if (Math.Abs((top + bottom) / 2 - (last.Top + last.Bottom) / 2) > refSize * 0.6)
                            FlushLine();
                    }
                }

                lineChars.Add(new PdfChar
                {
                    Ch = ch,
                    Left = left,
                    Top = top,
                    Right = right,
                    Bottom = bottom,
                    FontSize = size,
                    IsWhitespace = char.IsWhiteSpace(ch) || ch == '\u00A0' || ch == '\u3000'
                });
            }
            FlushLine();
            return regions;
        }

        private static bool IsCjk(char c)
            => c >= 0x2E80 && c <= 0x9FFF || c >= 0xF900 && c <= 0xFAFF || c >= 0xFF00 && c <= 0xFFEF
               || c >= 0x3040 && c <= 0x30FF || c >= 0xAC00 && c <= 0xD7AF;

        private static bool IsWhitespaceChar(char c)
            => char.IsWhiteSpace(c) || c == '\u00A0' || c == '\u3000';

        private sealed class PdfChar
        {
            public char Ch;
            public double Left;
            public double Top;
            public double Right;
            public double Bottom;
            public double FontSize;
            public bool IsWhitespace;
        }

        public void Dispose()
        {
            var doc = _doc;
            _doc = IntPtr.Zero;
            PdfiumNative.CloseDocument(doc);
            try { _stream?.Dispose(); } catch { }
            _stream = null;
            _getBlock = null;
        }
    }
}

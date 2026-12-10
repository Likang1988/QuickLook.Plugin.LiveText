using System;
using System.Runtime.InteropServices;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("pdf-probe")]

namespace QuickLook.Plugin.ImageViewer.LiveText.Pdf
{
    /// <summary>
    /// pdfium 原生层最小封装（渲染 + 文本层）。pdfium 为 BSD 许可，随插件分发。
    /// 句柄全部是裸指针：调用方负责 Close。
    /// </summary>
    internal static class PdfiumNative
    {
        private const string Dll = "pdfium.dll";
        private const int BitmapBgrx = 3;      // FPDFBitmap_BGRx，不透明
        private const int RenderAnnot = 1;     // FPDF_ANNOT

        private static readonly object Gate = new object();
        private static bool _initialized;

        [DllImport(Dll)] private static extern void FPDF_InitLibrary();
        [DllImport(Dll)] private static extern void FPDF_DestroyLibrary();
        [DllImport(Dll, CharSet = CharSet.Ansi, BestFitMapping = false)] private static extern IntPtr FPDF_LoadDocument(string path, string password);
        [DllImport(Dll)] private static extern IntPtr FPDF_LoadCustomDocument(ref FPDF_FILEACCESS fileAccess, string password);
        [DllImport(Dll)] private static extern uint FPDF_GetLastError();
        [DllImport(Dll)] private static extern int FPDF_GetPageCount(IntPtr doc);
        [DllImport(Dll)] private static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
        [DllImport(Dll)] private static extern double FPDF_GetPageWidth(IntPtr page);
        [DllImport(Dll)] private static extern double FPDF_GetPageHeight(IntPtr page);
        [DllImport(Dll)] private static extern void FPDF_ClosePage(IntPtr page);
        [DllImport(Dll)] private static extern void FPDF_CloseDocument(IntPtr doc);
        [DllImport(Dll)] private static extern IntPtr FPDFBitmap_CreateEx(int width, int height, int format, IntPtr buffer, int stride);
        [DllImport(Dll)] private static extern void FPDFBitmap_Destroy(IntPtr bitmap);
        [DllImport(Dll)] private static extern void FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);
        [DllImport(Dll)] private static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int width, int height, int rotate, int flags);
        [DllImport(Dll)] private static extern IntPtr FPDFText_LoadPage(IntPtr page);
        [DllImport(Dll)] private static extern void FPDFText_ClosePage(IntPtr textPage);
        [DllImport(Dll)] private static extern int FPDFText_CountChars(IntPtr textPage);
        [DllImport(Dll)] private static extern uint FPDFText_GetUnicode(IntPtr textPage, int index);
        [DllImport(Dll)] private static extern int FPDFText_GetRect(IntPtr textPage, int index, out double left, out double top, out double right, out double bottom);
        [DllImport(Dll)] private static extern double FPDFText_GetFontSize(IntPtr textPage, int index);
        [DllImport(Dll)] private static extern int FPDFText_GetCharBox(IntPtr textPage, int index, out double left, out double right, out double bottom, out double top);
        [DllImport(Dll)] private static extern int FPDFText_GetLooseCharBox(IntPtr textPage, int index, IntPtr rect);
        [DllImport(Dll)] private static extern int FPDFText_GetText(IntPtr textPage, int startIndex, int count, IntPtr buffer);
        [DllImport(Dll)] private static extern int FPDFText_GetBoundedText(IntPtr textPage, double left, double top, double right, double bottom, IntPtr buffer, int buflen);

        /// <summary>pdfium 自定义读取回调（Windows 上 FPDF_LoadDocument 只认 ANSI 路径，中文名会失败）。</summary>
        public delegate int GetBlockDelegate(IntPtr param, uint position, IntPtr buffer, uint size);

        [StructLayout(LayoutKind.Sequential)]
        public struct FPDF_FILEACCESS
        {
            public uint FileLen;
            public IntPtr GetBlock;
            public IntPtr Param;
        }

        public static void EnsureInitialized()
        {
            lock (Gate)
            {
                if (_initialized) return;
                FPDF_InitLibrary();
                _initialized = true;
            }
        }

        public static IntPtr OpenDocument(string path)
        {
            EnsureInitialized();
            return FPDF_LoadDocument(path, null);
        }

        public static IntPtr OpenDocumentFromAccess(ref FPDF_FILEACCESS access, string password)
        {
            EnsureInitialized();
            return FPDF_LoadCustomDocument(ref access, password);
        }

        public static uint GetLastError() => FPDF_GetLastError();

        public static string DescribeLastError()
        {
            switch (GetLastError())
            {
                case 2: return Loc.Get("文件不存在或无法读取", "file not found or unreadable");
                case 3: return Loc.Get("不是有效的 PDF（格式错误）", "not a valid PDF");
                case 4: return Loc.Get("PDF 已加密，需要密码", "PDF is encrypted (password required)");
                case 5: return Loc.Get("PDF 有安全限制", "PDF has security restrictions");
                case 6: return Loc.Get("PDF 页面损坏", "PDF page is corrupt");
                default: return Loc.Get("未知错误", "unknown error");
            }
        }

        public static int GetPageCount(IntPtr doc) => FPDF_GetPageCount(doc);
        public static IntPtr LoadPage(IntPtr doc, int index) => FPDF_LoadPage(doc, index);
        public static double PageWidth(IntPtr page) => FPDF_GetPageWidth(page);
        public static double PageHeight(IntPtr page) => FPDF_GetPageHeight(page);
        public static void ClosePage(IntPtr page) { if (page != IntPtr.Zero) FPDF_ClosePage(page); }
        public static void CloseDocument(IntPtr doc) { if (doc != IntPtr.Zero) FPDF_CloseDocument(doc); }

        public static IntPtr CreateBitmap(int width, int height, IntPtr buffer, int stride)
            => FPDFBitmap_CreateEx(width, height, BitmapBgrx, buffer, stride);

        /// <summary>pdfium 渲染前不铺底色，必须自己填白，否则透明区域变黑。</summary>
        public static void FillWhite(IntPtr bitmap, int width, int height)
            => FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);

        public static void Render(IntPtr bitmap, IntPtr page, int width, int height)
            => FPDF_RenderPageBitmap(bitmap, page, 0, 0, width, height, 0, RenderAnnot);

        public static void DestroyBitmap(IntPtr bitmap) { if (bitmap != IntPtr.Zero) FPDFBitmap_Destroy(bitmap); }

        public static IntPtr LoadTextPage(IntPtr page) => FPDFText_LoadPage(page);
        public static void CloseTextPage(IntPtr textPage) { if (textPage != IntPtr.Zero) FPDFText_ClosePage(textPage); }
        public static int CountChars(IntPtr textPage) => FPDFText_CountChars(textPage);
        public static uint GetUnicode(IntPtr textPage, int index) => FPDFText_GetUnicode(textPage, index);
        public static double GetFontSize(IntPtr textPage, int index) => FPDFText_GetFontSize(textPage, index);

        public static bool TryGetCharRect(IntPtr textPage, int index,
            out double left, out double top, out double right, out double bottom)
            => FPDFText_GetRect(textPage, index, out left, out top, out right, out bottom) != 0;

        public static bool TryGetCharBox(IntPtr textPage, int index,
            out double left, out double right, out double bottom, out double top)
            => FPDFText_GetCharBox(textPage, index, out left, out right, out bottom, out top) != 0;

        public static string GetText(IntPtr textPage, int start, int count)
        {
            var size = Math.Max(2, count * 2 + 2);
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                var written = FPDFText_GetText(textPage, start, count, buf);
                return Marshal.PtrToStringUni(buf, Math.Max(0, written - 1)) ?? string.Empty;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
    }
}

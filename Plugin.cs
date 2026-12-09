// Copyright © 2017-2025 QL-Win Contributors
//
// This file is part of QuickLook program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.

using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;
using QuickLook.Plugin.ImageViewer.LiveText.Pdf;
using QuickLook.Plugin.ImageViewer.Webview;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace QuickLook.Plugin.ImageViewer;

public class Plugin : IViewer
{
    private static readonly HashSet<string> WellKnownExtensions = new(
    [
        ".apng", ".ari", ".arw", ".avif", ".ani",
        ".bay", ".bmp",
        ".cap", ".cr2", ".cr3", ".crw", ".cur",
        ".dcr", ".dcs", ".dds", ".dng", ".drf",
        ".eip", ".emf", ".erf", ".exr",
        ".fff",
        ".gif",
        ".hdr", ".heic", ".heif",
        ".ico", ".icon", ".icns", ".iiq",
        ".jfif", ".jp2", ".jpeg", ".jpg", ".jxl", ".j2k", ".jpf", ".jpx", ".jpm", ".jxr",
        ".k25", ".kdc",
        ".mdc", ".mef", ".mos", ".mrw", ".mj2", ".miff",
        ".nef", ".nrw",
        ".obm", ".orf",
        ".pbm", ".pcx", ".pef", ".pgm", ".png", ".pnm", ".ppm", ".psb", ".psd", ".ptx", ".pxn",
        ".qoi",
        ".r3d", ".raf", ".raw", ".rw2", ".rwl", ".rwz",
        ".sr2", ".srf", ".srw", ".svg", ".svgz",
        ".tga", ".tif", ".tiff",
        ".wdp", ".webp", ".wmf",
        ".x3f", ".xcf", ".xbm", ".xpm",
    ]);

    private ImagePanel _ip;
    private PdfLiveTextPanel _ipPdf;
    private MetaProvider _meta;

    private IWebImagePanel _ipWeb;
    private IWebMetaProvider _metaWeb;

    // 第三方接管插件：优先级拉满，图片/PDF 都优先于内置 ImageViewer、PDFViewer
    public int Priority => int.MaxValue;

    public void Init()
    {
        var useColorProfile = SettingHelper.Get("UseColorProfile", false, "QuickLook.Plugin.ImageViewer");

        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>(
                useColorProfile ? [".apng"] : [".apng", ".png"],
                typeof(APngProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".gif"],
                typeof(GifProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>(
                useColorProfile ? [] : [".bmp", ".jpg", ".jpeg", ".jfif", ".tif", ".tiff"],
                typeof(NativeProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>(
                useColorProfile ? [] : [".jxr"],
                typeof(WmpProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".icns"],
                typeof(IcnsProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".webp"],
                typeof(WebPProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".cur", ".ani"],
                typeof(CursorProvider)));
#if USESVGSKIA
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".svg"],
                typeof(SvgProvider)));
#endif
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>(["*"],
                typeof(ImageMagickProvider)));
    }

    public bool CanHandle(string path)
    {
        if (WebHandler.TryCanHandle(path))
            return true;

        // PDF 由本插件接管：文本层直接可复制，扫描页走 OCR
        if (IsPdfFile(path))
            return true;

        // Disabled due mishandling text file types e.g., "*.config".
        // Only check extension for well known image and animated image types.
        return !Directory.Exists(path) && WellKnownExtensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>扩展名 + 文件头双重判断，避免把改名的非 PDF 文件当 PDF 打开。</summary>
    private static bool IsPdfFile(string path)
    {
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            using (var fs = File.OpenRead(path))
            {
                var buf = new byte[1024];
                var read = fs.Read(buf, 0, buf.Length);
                for (var i = 0; i + 3 < read; i++)
                {
                    if (buf[i] == (byte)'%' && buf[i + 1] == (byte)'P' && buf[i + 2] == (byte)'D' && buf[i + 3] == (byte)'F')
                        return true;
                }
            }
        }
        catch
        {
            // 读不到就当不是 PDF
        }
        return false;
    }

    public void Prepare(string path, ContextObject context)
    {
        if (WebHandler.TryPrepare(path, context, out _metaWeb))
            return;

        if (IsPdfFile(path))
        {
            try
            {
                using (var doc = PdfiumDocument.Open(path))
                {
                    // 窗口按「页面比例 + 左侧缩略图栏宽度」申请：这样正文区的宽高比与页面一致，
                    // 面板里整页适配（contain）才能真正铺满、上下不留白。
                    var pageSize = doc.GetPageSize(0);
                    const double railWidth = 126d;
                    var rail = doc.PageCount > 1 ? railWidth : 0d;
                    // 宿主窗口的内容区比窗口本身小一圈（无标题栏窗口仍有约 12 DIP 边框），
                    // 计算时预留出来，否则正文区比例与页面不一致，contain 适配会留下上下空白。
                    const double chrome = 16d;
                    // 用"光标所在显示器"的工作区，避免主屏大、副屏小导致窗口超出副屏高度
                    var work = TargetWorkArea.Get();
                    var maxWidth = Math.Max(320d, work.Width * 0.8d);
                    var maxHeight = Math.Max(320d, work.Height * 0.8d);
                    var aspect = pageSize.Width > 0 && pageSize.Height > 0 ? pageSize.Width / pageSize.Height : 1d / 1.414d;
                    var availWidth = Math.Max(200d, maxWidth - rail - chrome);
                    var availHeight = Math.Max(200d, maxHeight - chrome);
                    var pageHeight = Math.Min(availHeight, availWidth / aspect);
                    context.PreferredSize = new Size(pageHeight * aspect + rail + chrome, pageHeight + chrome);
                }
            }
            catch
            {
                context.PreferredSize = new Size(800, 1000);
            }
            context.Theme = (Themes)SettingHelper.Get("LastTheme", 1, "QuickLook.Plugin.ImageViewer");
            return;
        }

        _meta = new MetaProvider(path);

        var size = _meta.GetSize();

        if (!size.IsEmpty)
            context.SetPreferredSizeFit(size, 0.8d);
        else
            context.PreferredSize = new Size(800, 600);

        context.Theme = (Themes)SettingHelper.Get("LastTheme", 1, "QuickLook.Plugin.ImageViewer");
    }

    public void View(string path, ContextObject context)
    {
        if (WebHandler.TryView(path, context, _metaWeb, out _ipWeb))
            return;

        if (IsPdfFile(path))
        {
            _ipPdf = new PdfLiveTextPanel(context, path);
            context.ViewerContent = _ipPdf;
            context.Title = Path.GetFileName(path);
            context.IsBusy = true;
            return;
        }

        _ip = new ImagePanel(context, _meta);
        var size = _meta.GetSize();

        context.ViewerContent = _ip;
        context.Title = size.IsEmpty
            ? $"{Path.GetFileName(path)}"
            : $"{size.Width}×{size.Height}: {Path.GetFileName(path)}";

        _ip.ImageUriSource = Helper.FilePathToFileUrl(path);

        // Load the custom cursor into the preview panel
        if (new[] { ".cur", ".ani" }.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
        {
            _ip.Cursor = CursorProvider.GetCursor(path) ?? Cursors.Arrow;
        }
    }

    public void Cleanup()
    {
        GC.SuppressFinalize(this);

        _ip?.Dispose();
        _ip = null;

        _ipPdf?.Dispose();
        _ipPdf = null;

        _ipWeb?.Dispose();
        _ipWeb = null;
    }
}

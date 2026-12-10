using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.ImageViewer.LiveText;

namespace QuickLook.Plugin.ImageViewer
{
    /// <summary>
    /// 实况文本的 v0.6 实现：识别输入用「位图真值」（_source，已含旋转/反色，不含屏幕缩放），
    /// 结果留在位图坐标系并缓存；每次只把坐标重新映射到 overlay。
    /// 这样缩放、平移只是重映射（不重识别），旋转与反色才需要重识别。
    /// </summary>
    public partial class ImagePanel
    {
        private OcrRecognitionResult _lastOcr;
        private BitmapSource _lastOcrBitmap;

        private async Task PerformOcrAsync(bool force = false)
        {
            if (_ocrEngine == null || IsOcrProcessing) return;
            var bmp = _source;
            if (bmp == null)
            {
                liveTextOverlay?.ShowStatus(Loc.Get("图片尚未加载完成", "Image not loaded yet"));
                return;
            }

            var opt = OcrOptions.FromSettings(_liveTextSettings);
            var key = OcrResultCache.BuildKey(LocalFilePath(), bmp, opt, _liveTextSettings.OcrLanguages);

            var cached = _liveTextSettings.EnableCache && !force ? OcrResultCache.Get(key) : null;
            var cacheHit = cached != null;
            OcrRecognitionResult res = cached;

            if (res == null)
            {
                try
                {
                    IsOcrProcessing = true;
                    liveTextOverlay?.ShowStatus(Loc.Get("正在识别文字…", "Recognizing text…"));
                    CancelOcr();
                    _ocrCancellationTokenSource = new CancellationTokenSource();
                    res = await _ocrEngine.RecognizeDetailedAsync(bmp, opt, _ocrCancellationTokenSource.Token)
                                .ConfigureAwait(false);
                    if (res != null && !res.IsEmpty && _liveTextSettings.EnableCache) OcrResultCache.Put(key, res);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[LiveText] 识别失败: " + ex);
                    liveTextOverlay?.ShowStatus(Loc.F("识别失败：{0}", "Recognition failed: {0}", ex.Message));
                    return;
                }
                finally
                {
                    IsOcrProcessing = false;
                }
            }

            _lastOcr = res;
            _lastOcrBitmap = res == null || res.IsEmpty ? null : bmp;

            if (res == null || res.IsEmpty)
            {
                liveTextOverlay?.Clear();
                liveTextOverlay?.ShowStatus(TrimNote(res == null ? null : res.Notes) ?? Loc.Get("未识别到文字", "No text recognized"));
                return;
            }

            PublishOcrOverlay(res, bmp, cacheHit);
        }

        private void PublishOcrOverlay(OcrRecognitionResult res, BitmapSource bmp, bool cacheHit)
        {
            var mapped = MapRegionsToOverlay(res, bmp);
            var kept = mapped.Where(r => r.Confidence >= _liveTextSettings.MinConfidence).ToList();
            var renumbered = WindowsOcrEngine.DensifyBySourceLine(kept);
            var status = res.StatusText + (cacheHit ? Loc.Get("（缓存）", " (cached)") : "");

            Dispatcher.BeginInvoke(new Action(() =>
            {
                liveTextOverlay.TextRegions = renumbered;
                liveTextOverlay.ShowStatus(renumbered.Count == 0
                    ? Loc.F("识别到 {0} 处，但都被置信度阈值滤掉了", "Found {0} regions but all were filtered by the confidence threshold", res.Regions.Count)
                    : status);
            }));
        }

        /// <summary>缩放/平移后按当前视觉变换重新映射，不重新识别。</summary>
        private void RemapOcrOverlay()
        {
            if (!IsLiveTextEnabled || _lastOcr == null || _lastOcrBitmap == null) return;
            if (!ReferenceEquals(_lastOcrBitmap, _source)) return;      // 位图本身变了，交给 InvalidateOcr
            PublishOcrOverlay(_lastOcr, _lastOcrBitmap, true);
        }

        /// <summary>位图真值变化（旋转、反色、换图）后作废：坐标基准已经不同。</summary>
        private void InvalidateOcr()
        {
            _lastOcr = null;
            _lastOcrBitmap = null;
            liveTextOverlay?.Clear();
        }

        private string LocalFilePath()
        {
            try
            {
                if (_imageSource != null && _imageSource.IsFile) return _imageSource.LocalPath;
                return ContextObject?.Source as string;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 引擎坐标系（= 回包 InputWidth/Height，即按 MaxImageSize 降采样后的位图）→ overlay 坐标系。
        /// 中间量：位图 DPI 尺寸 / 像素尺寸 / 降采样比 → DIP，再走视觉树变换（含 LayoutTransform 的缩放）。
        /// </summary>
        private List<TextRegion> MapRegionsToOverlay(OcrRecognitionResult res, BitmapSource bmp)
        {
            var list = new List<TextRegion>();
            if (res?.Regions == null || res.Regions.Count == 0 || bmp == null) return list;

            var fit = res.InputWidth > 0 && bmp.PixelWidth > 0 ? (double)res.InputWidth / bmp.PixelWidth : 1d;
            if (fit <= 0) fit = 1d;
            var dipPerPxX = bmp.PixelWidth > 0 ? bmp.Width / bmp.PixelWidth / fit : 1d;
            var dipPerPxY = bmp.PixelHeight > 0 ? bmp.Height / bmp.PixelHeight / fit : 1d;

            GeneralTransform toOverlay = null;
            try
            {
                if (viewPanelImage != null && liveTextOverlay != null)
                    toOverlay = viewPanelImage.TransformToVisual(liveTextOverlay);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LiveText] 取视觉变换失败，退回按 ZoomFactor 估算: " + ex.Message);
            }

            foreach (var r in res.Regions)
            {
                if (r.BoundingBox.IsEmpty) continue;
                var a = new Point(r.BoundingBox.X * dipPerPxX, r.BoundingBox.Y * dipPerPxY);
                var b = new Point(r.BoundingBox.Right * dipPerPxX, r.BoundingBox.Bottom * dipPerPxY);
                try
                {
                    if (toOverlay != null) { a = toOverlay.Transform(a); b = toOverlay.Transform(b); }
                    else { var z = ZoomFactor; a = new Point(a.X * z, a.Y * z); b = new Point(b.X * z, b.Y * z); }
                }
                catch
                {
                    continue;
                }
                var rect = new Rect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
                if (rect.Width <= 0.5 || rect.Height <= 0.5) continue;
                list.Add(new TextRegion(r.Text, rect, r.Confidence)
                {
                    LineIndex = r.LineIndex,
                    WordIndex = r.WordIndex,
                    Corners = r.Corners
                });
            }
            return list;
        }

        private static string TrimNote(string notes)
        {
            if (string.IsNullOrWhiteSpace(notes)) return null;
            notes = notes.TrimStart('；', ';', ' ');
            return notes.Length <= 120 ? notes : notes.Substring(0, 120);
        }

        /// <summary>左上角 480x48 热区悬停→徽标常驻重现，与 PDF 面板同一手感。</summary>
        private void OnStatusHover(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (statusBadge == null) return;
            var p = e.GetPosition(this);
            statusBadge.SetHover(p.X <= 480d && p.Y <= 48d);
        }

        /// <summary>供宿主或菜单调用：丢弃全部识别缓存。</summary>
        public static void ClearOcrCache()
        {
            OcrResultCache.Clear();
        }
    }
}

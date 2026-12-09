using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.ImageViewer.LiveText;
using QuickLook.Plugin.ImageViewer.LiveText.Pdf;

namespace QuickLook.Plugin.ImageViewer
{
    /// <summary>
    /// PDF 实况文本面板：pdfium 渲染页面，文本层直接转词级区域；
    /// 扫描页（无文本层）退回 OneOCR。选区/段落复制复用 LiveTextOverlay。
    /// 缩放用 LayoutTransform，区域坐标与页面位图同空间，无需重映射。
    /// </summary>
    public partial class PdfLiveTextPanel : UserControl, IDisposable
    {
        private const double RenderPxPerPoint = 2.0;   // 页面按 144 DPI 渲染
        private const double MinZoom = 0.25;
        private const double MaxZoom = 4.0;

        private readonly ContextObject _context;
        private readonly string _path;
        private readonly LiveTextSettings _settings;
        private readonly IOcrEngine _ocrEngine;
        private readonly Dictionary<int, List<TextRegion>> _pageRegionCache = new Dictionary<int, List<TextRegion>>();
        private PdfiumDocument _document;
        private CancellationTokenSource _cts;
        private int _pageIndex;
        private double _zoom = 1.0;
        private bool _loading;

        public PdfLiveTextPanel(ContextObject context, string path)
        {
            InitializeComponent();
            _context = context;
            _path = path;
            _settings = new LiveTextSettings();
            _ocrEngine = OcrEngineFactory.Create(_settings);

            liveTextOverlay.QuietMode = true;
            liveTextOverlay.DimBackground = false;

            Loaded += OnLoaded;
            KeyDown += OnKeyDown;
            PreviewMouseWheel += OnPreviewMouseWheel;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _document = await Task.Run(() => PdfiumDocument.Open(_path));
                await LoadPageAsync(0);
                Focus();
            }
            catch (Exception ex)
            {
                statusText.Text = "PDF 打开失败：" + ex.Message;
                _context.IsBusy = false;
            }
        }

        private async Task LoadPageAsync(int index)
        {
            if (_document == null || _loading || index < 0 || index >= _document.PageCount) return;
            _loading = true;
            _context.IsBusy = true;
            CancelOcr();
            try
            {
                _pageIndex = index;
                var data = await Task.Run(() => _document.RenderPage(index, RenderPxPerPoint));
                var bitmap = data.ToBitmapSource();
                pageImage.Source = bitmap;
                pageImage.Width = data.Width;
                pageImage.Height = data.Height;
                liveTextOverlay.Width = data.Width;
                liveTextOverlay.Height = data.Height;
                liveTextOverlay.Visibility = Visibility.Visible;
                liveTextOverlay.IsHitTestVisible = true;

                var kind = "文本层";
                List<TextRegion> regions = data.Regions;
                if (!data.HasTextLayer)
                {
                    kind = "OCR";
                    if (!_pageRegionCache.TryGetValue(index, out regions) || regions == null || regions.Count == 0)
                    {
                        regions = await RecognizePageAsync(bitmap);
                        _pageRegionCache[index] = regions;
                    }
                }

                liveTextOverlay.TextRegions = regions;
                pageInfo.Text = (index + 1) + " / " + _document.PageCount;
                statusText.Text = "第 " + (index + 1) + "/" + _document.PageCount + " 页 · " + kind + " · " + regions.Count + " 处";
                FitToWidth();
            }
            catch (Exception ex)
            {
                statusText.Text = "第 " + (index + 1) + " 页渲染失败：" + ex.Message;
            }
            finally
            {
                _loading = false;
                _context.IsBusy = false;
            }
        }

        private async Task<List<TextRegion>> RecognizePageAsync(System.Windows.Media.Imaging.BitmapSource bitmap)
        {
            if (_ocrEngine == null || bitmap == null) return new List<TextRegion>();
            try
            {
                var opt = OcrOptions.FromSettings(_settings);
                var result = await Task.Run(async () => await _ocrEngine.RecognizeDetailedAsync(bitmap, opt, CancellationToken.None));
                if (result == null || result.IsEmpty) return new List<TextRegion>();
                return result.Regions ?? new List<TextRegion>();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LiveText][PDF] OCR 失败: " + ex.Message);
                return new List<TextRegion>();
            }
        }

        private void FitToWidth()
        {
            if (pageImage.Width <= 0 || pageScroll.ActualWidth <= 0) return;
            var target = Math.Max(MinZoom, Math.Min(MaxZoom, (pageScroll.ActualWidth - 24) / pageImage.Width));
            SetZoom(target);
        }

        private void SetZoom(double zoom)
        {
            _zoom = Math.Max(MinZoom, Math.Min(MaxZoom, zoom));
            pageScale.ScaleX = _zoom;
            pageScale.ScaleY = _zoom;
        }

        private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            SetZoom(_zoom * (e.Delta > 0 ? 1.1 : 1.0 / 1.1));
            e.Handled = true;
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                switch (e.Key)
                {
                    case Key.A:
                        liveTextOverlay.SelectAllText();
                        e.Handled = true;
                        return;
                    case Key.C:
                        liveTextOverlay.CopySelectedText();
                        e.Handled = true;
                        return;
                }
            }

            if (e.Key == Key.Escape)
            {
                liveTextOverlay.CancelTextSelection();
                e.Handled = true;
                return;
            }

            switch (e.Key)
            {
                case Key.PageDown:
                case Key.Right:
                case Key.Down:
                    _ = LoadPageAsync(_pageIndex + 1);
                    e.Handled = true;
                    break;
                case Key.PageUp:
                case Key.Left:
                case Key.Up:
                    _ = LoadPageAsync(_pageIndex - 1);
                    e.Handled = true;
                    break;
                case Key.Home:
                    _ = LoadPageAsync(0);
                    e.Handled = true;
                    break;
                case Key.End:
                    _ = LoadPageAsync(_document?.PageCount - 1 ?? 0);
                    e.Handled = true;
                    break;
                case Key.OemPlus:
                case Key.Add:
                    SetZoom(_zoom * 1.1);
                    e.Handled = true;
                    break;
                case Key.OemMinus:
                case Key.Subtract:
                    SetZoom(_zoom / 1.1);
                    e.Handled = true;
                    break;
            }
        }

        private void OnPrevPage(object sender, RoutedEventArgs e) => _ = LoadPageAsync(_pageIndex - 1);
        private void OnNextPage(object sender, RoutedEventArgs e) => _ = LoadPageAsync(_pageIndex + 1);

        private void CancelOcr()
        {
            try
            {
                _cts?.Cancel();
                _cts?.Dispose();
            }
            catch
            {
                // ignore
            }
            _cts = null;
        }

        public void Dispose()
        {
            CancelOcr();
            _document?.Dispose();
            _document = null;
            pageImage.Source = null;
        }
    }
}

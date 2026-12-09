using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.ImageViewer.LiveText;
using QuickLook.Plugin.ImageViewer.LiveText.Pdf;

namespace QuickLook.Plugin.ImageViewer
{
    /// <summary>
    /// PDF 实况文本面板：pdfium 渲染页面，文本层直接转词级区域；扫描页（无文本层）退回 OneOCR。
    /// 交互对齐原 PDFViewer：左侧缩略图导航、滚轮翻页、Ctrl+滚轮缩放、页面内拖选复制。
    /// 缩放用 LayoutTransform，区域坐标与页面位图同空间，无需重映射。
    /// </summary>
    public partial class PdfLiveTextPanel : UserControl, IDisposable
    {
        private const double RenderPxPerPoint = 2.0;   // 正文按 144 DPI 渲染
        private const double ThumbWidth = 104;         // 缩略图目标宽度（DIP）
        private const double MinZoom = 0.25;
        private const double MaxZoom = 4.0;

        private readonly ContextObject _context;
        private readonly string _path;
        private readonly LiveTextSettings _settings;
        private readonly IOcrEngine _ocrEngine;
        private readonly Dictionary<int, List<TextRegion>> _pageRegionCache = new Dictionary<int, List<TextRegion>>();
        private readonly ObservableCollection<PageThumb> _thumbs = new ObservableCollection<PageThumb>();
        private readonly HashSet<int> _thumbLoading = new HashSet<int>();
        private PdfiumDocument _document;
        private int _pageIndex;
        private double _zoom = 1.0;
        private bool _loading;
        private bool _suppressSelection;
        private bool _autoFit = true;
        private int _rotation;

        public PdfLiveTextPanel(ContextObject context, string path)
        {
            InitializeComponent();
            _context = context;
            _path = path;
            _settings = new LiveTextSettings();
            _ocrEngine = OcrEngineFactory.Create(_settings);

            liveTextOverlay.QuietMode = true;
            liveTextOverlay.DimBackground = false;
            thumbList.ItemsSource = _thumbs;

            Loaded += OnLoaded;
            KeyDown += OnKeyDown;
            MouseMove += OnToolbarHover;
            MouseLeave += (s, e) => SetToolbarVisible(false);
            pageScroll.SizeChanged += (s, e) => { if (_autoFit) FitToWidth(); };
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _document = await Task.Run(() => PdfiumDocument.Open(_path));
                for (var i = 0; i < _document.PageCount; i++)
                    _thumbs.Add(new PageThumb(i));
                // 单页 PDF 不显示缩略图栏，把宽度全让给正文
                thumbRail.Visibility = _document.PageCount > 1 ? Visibility.Visible : Visibility.Collapsed;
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
                statusText.Text = "第 " + (index + 1) + "/" + _document.PageCount + " 页 · " + kind + " · " + regions.Count + " 处";

                _suppressSelection = true;
                thumbList.SelectedIndex = index;
                thumbList.ScrollIntoView(thumbList.SelectedItem);
                _suppressSelection = false;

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

        private async Task<List<TextRegion>> RecognizePageAsync(BitmapSource bitmap)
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

        /// <summary>缩略图进入视口才渲染（列表虚拟化 + 缓存）。</summary>
        private async void OnThumbLoaded(object sender, RoutedEventArgs e)
        {
            var thumb = (sender as Image)?.DataContext as PageThumb;
            if (thumb == null || thumb.Thumb != null || _document == null) return;
            if (!_thumbLoading.Add(thumb.Index)) return;
            try
            {
                var size = await Task.Run(() => _document.GetPageSize(thumb.Index));
                var scale = size.Width > 0 ? ThumbWidth / size.Width : 0.15;
                if (scale <= 0) scale = 0.15;
                var data = await Task.Run(() => _document.RenderPage(thumb.Index, scale));
                thumb.Thumb = data.ToBitmapSource();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LiveText][PDF] 缩略图失败: " + ex.Message);
            }
            finally
            {
                _thumbLoading.Remove(thumb.Index);
            }
        }

        private void OnThumbSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_suppressSelection) return;
            if (thumbList.SelectedItem is PageThumb thumb && thumb.Index != _pageIndex)
                _ = LoadPageAsync(thumb.Index);
        }

        /// <summary>滚轮翻页（对齐原 PDF 插件）；Ctrl+滚轮缩放。</summary>
        private void OnPageWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                _autoFit = false;
                SetZoom(_zoom * (e.Delta > 0 ? 1.1 : 1.0 / 1.1));
            }
            else if (e.Delta < 0)
            {
                _ = LoadPageAsync(_pageIndex + 1);
            }
            else
            {
                _ = LoadPageAsync(_pageIndex - 1);
            }
            e.Handled = true;
        }

        private void FitToWidth()
        {
            if (pageImage.Width <= 0 || pageImage.Height <= 0 || pageScroll.ActualWidth <= 0) return;
            // 旋转 90/270 后，横轴占的是页面高度
            var contentWidth = _rotation % 180 == 0 ? pageImage.Width : pageImage.Height;
            var available = Math.Max(50, pageScroll.ActualWidth - 24);
            SetZoom(Math.Max(MinZoom, Math.Min(MaxZoom, available / contentWidth)));
        }

        private void SetRotation(int degrees)
        {
            _rotation = ((degrees % 360) + 360) % 360;
            pageRotate.Angle = _rotation;
            if (_autoFit) Dispatcher.BeginInvoke(new Action(FitToWidth), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void OnRotateLeft(object sender, RoutedEventArgs e) => SetRotation(_rotation - 90);
        private void OnRotateRight(object sender, RoutedEventArgs e) => SetRotation(_rotation + 90);

        private void OnToolbarHover(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(toolbar);
            const double slack = 16;
            var inside = p.X >= -slack && p.Y >= -slack &&
                         p.X <= toolbar.ActualWidth + slack && p.Y <= toolbar.ActualHeight + slack;
            SetToolbarVisible(inside);
        }

        private bool _toolbarVisible;

        private void SetToolbarVisible(bool show)
        {
            if (toolbar == null || _toolbarVisible == show) return;
            _toolbarVisible = show;
            var duration = TimeSpan.FromMilliseconds(show ? 120 : 220);
            toolbar.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(show ? 1d : 0d, duration));
            toolbar.IsHitTestVisible = show;
        }

        private void SetZoom(double zoom)
        {
            _zoom = Math.Max(MinZoom, Math.Min(MaxZoom, zoom));
            pageScale.ScaleX = _zoom;
            pageScale.ScaleY = _zoom;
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
                    case Key.OemPlus:
                    case Key.Add:
                        SetZoom(_zoom * 1.1);
                        e.Handled = true;
                        return;
                    case Key.OemMinus:
                    case Key.Subtract:
                        SetZoom(_zoom / 1.1);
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
            }
        }

        private void OnPrevPage(object sender, RoutedEventArgs e) => _ = LoadPageAsync(_pageIndex - 1);
        private void OnNextPage(object sender, RoutedEventArgs e) => _ = LoadPageAsync(_pageIndex + 1);

        public void Dispose()
        {
            _document?.Dispose();
            _document = null;
            pageImage.Source = null;
        }
    }

    /// <summary>左侧缩略图条目（延迟渲染）。</summary>
    public sealed class PageThumb : INotifyPropertyChanged
    {
        private BitmapSource _thumb;

        public PageThumb(int index)
        {
            Index = index;
        }

        public int Index { get; }

        public string Label => (Index + 1).ToString();

        public BitmapSource Thumb
        {
            get => _thumb;
            set
            {
                if (ReferenceEquals(_thumb, value)) return;
                _thumb = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumb)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }
}

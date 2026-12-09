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
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.ImageViewer.LiveText;
using QuickLook.Plugin.ImageViewer.LiveText.Pdf;

namespace QuickLook.Plugin.ImageViewer
{
    /// <summary>
    /// PDF 实况文本面板：pdfium 渲染页面，文本层直接转词级区域；扫描页（无文本层）退回 OneOCR。
    /// 交互对齐原 PDFViewer：左侧缩略图导航、滚轮翻页、Ctrl+滚轮缩放、旋转、页面内拖选复制。
    /// 旋转在托管层完成（位图 + 文本区域一起转），避免 LayoutTransform 旋转在 ScrollViewer 里产生 NaN 测量。
    /// </summary>
    public partial class PdfLiveTextPanel : UserControl, IDisposable
    {
        private const double RenderPxPerPoint = 2.0;   // 正文按 144 DPI 渲染
        private const double ThumbWidth = 92;
        private const double MinZoom = 0.25;
        private const double MaxZoom = 4.0;

        private readonly ContextObject _context;
        private readonly string _path;
        private readonly LiveTextSettings _settings;
        private IOcrEngine _ocrEngine;
        private readonly Dictionary<int, List<TextRegion>> _pageRegionCache = new Dictionary<int, List<TextRegion>>();
        private readonly ObservableCollection<PageThumb> _thumbs = new ObservableCollection<PageThumb>();
        private readonly HashSet<int> _thumbLoading = new HashSet<int>();
        private PdfiumDocument _document;
        private int _pageIndex;
        private int _rotation;          // 0..3，每单位 90° 顺时针
        private double _zoom = 1.0;
        private bool _loading;
        private bool _suppressSelection;
        private bool _autoFit = true;
        private bool _toolbarVisible;
        private string _ocrNote;
        private System.Windows.Threading.DispatcherTimer _statusFadeTimer;
        private string _lastStatusText;
        private bool _statusHovered;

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
            MouseLeave += (s, e) => { SetToolbarVisible(false); _statusHovered = false; };
            pageScroll.SizeChanged += (s, e) =>
            {
                if (!_autoFit) return;
                // 布局过程中改 LayoutTransform 会触发重入测量，延后到布局完成
                Dispatcher.BeginInvoke(new Action(FitToPage), System.Windows.Threading.DispatcherPriority.Background);
            };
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
                Debug.WriteLine("[LiveText][PDF] 打开失败: " + ex.Message);
                ShowPdfStatus("无法打开该 PDF：" + ex.Message, true);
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
                var unrotated = data.ToBitmapSource();

                var kind = "文本层";
                var usedOcr = false;
                List<TextRegion> regions;
                if (data.HasTextLayer)
                {
                    regions = data.Regions;
                }
                else
                {
                    usedOcr = true;
                    if (!_pageRegionCache.TryGetValue(index, out regions) || regions == null)
                    {
                        regions = await RecognizePageAsync(unrotated);
                        _pageRegionCache[index] = regions;
                    }
                    // 引擎名反映实际所用（回退可能发生在识别内部，故在识别后再取）
                    kind = EngineLabel(_ocrEngine);
                }

                // 旋转：位图与区域一起转（坐标系一致，选区仍然准确）
                var quarter = _rotation % 4;
                var bitmap = RotateBitmap(unrotated, quarter, out var width, out var height);
                var rotatedRegions = RotateRegions(regions, quarter, data.Width, data.Height);

                pageImage.Source = bitmap;
                pageImage.Width = width;
                pageImage.Height = height;
                liveTextOverlay.Width = width;
                liveTextOverlay.Height = height;
                liveTextOverlay.Visibility = Visibility.Visible;
                liveTextOverlay.IsHitTestVisible = true;
                liveTextOverlay.TextRegions = rotatedRegions;

                Debug.WriteLine("[LiveText][PDF] 第 " + (index + 1) + "/" + _document.PageCount + " 页 · " + kind + " · " + rotatedRegions.Count + " 处");

                var status = "第 " + (index + 1) + "/" + _document.PageCount + " 页 · " + kind + " · " + rotatedRegions.Count + " 处";
                if (usedOcr && rotatedRegions.Count == 0)
                    ShowPdfStatus(status + (string.IsNullOrEmpty(_ocrNote) ? " —— OCR 未产生结果" : " —— " + _ocrNote), true);
                else if (usedOcr && !string.IsNullOrEmpty(_ocrNote))
                    ShowPdfStatus(status + " · " + _ocrNote, false);
                else
                    ShowPdfStatus(status, false);

                _suppressSelection = true;
                thumbList.SelectedIndex = index;
                thumbList.ScrollIntoView(thumbList.SelectedItem);
                _suppressSelection = false;

                if (_autoFit) FitToPage();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LiveText][PDF] 第 " + (index + 1) + " 页渲染失败: " + ex.Message);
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
            _ocrNote = null;
            try
            {
                // OneOCR 构造函数必不抛，可用性只能异步暴露；缺失时静默回退 Windows OCR（对齐 ImagePanel 的行为）
                if (!await _ocrEngine.IsAvailableAsync().ConfigureAwait(false) && _ocrEngine is OneOcrEngine)
                {
                    _ocrEngine = new WindowsOcrEngine();
                    _ocrNote = "未找到 OneOCR 组件（截图工具），已回退 WinOCR";
                }
                if (!await _ocrEngine.IsAvailableAsync().ConfigureAwait(false))
                {
                    _ocrNote = EngineLabel(_ocrEngine) + " 不可用（系统未安装可用 OCR 组件）";
                    return new List<TextRegion>();
                }
                var opt = OcrOptions.FromSettings(_settings);
                var result = await Task.Run(async () => await _ocrEngine.RecognizeDetailedAsync(bitmap, opt, CancellationToken.None));
                if (result == null || result.IsEmpty)
                {
                    _ocrNote = result?.Notes;
                    return new List<TextRegion>();
                }
                return result.Regions ?? new List<TextRegion>();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LiveText][PDF] OCR 失败: " + ex.Message);
                _ocrNote = "OCR 失败：" + ex.Message;
                return new List<TextRegion>();
            }
        }

        private static BitmapSource RotateBitmap(BitmapSource source, int quarter, out int width, out int height)
        {
            width = source.PixelWidth;
            height = source.PixelHeight;
            if (quarter % 4 == 0) return source;
            var rotate = new RotateTransform(90 * (quarter % 4));
            var rotated = new TransformedBitmap(source, rotate);
            rotated.Freeze();
            width = rotated.PixelWidth;
            height = rotated.PixelHeight;
            return rotated;
        }

        /// <summary>把未旋转坐标系下的文本区域变换到旋转后的位图坐标。</summary>
        private static List<TextRegion> RotateRegions(List<TextRegion> regions, int quarter, double width, double height)
        {
            if (regions == null) return new List<TextRegion>();
            if (quarter % 4 == 0) return regions;
            var result = new List<TextRegion>(regions.Count);
            foreach (var r in regions)
            {
                var b = r.BoundingBox;
                double x, y;
                switch (quarter % 4)
                {
                    case 1: // 90° CW: (x,y) -> (H - y, x)
                        x = height - b.Bottom;
                        y = b.Left;
                        break;
                    case 2: // 180°
                        x = width - b.Right;
                        y = height - b.Bottom;
                        break;
                    default: // 270°
                        x = b.Top;
                        y = width - b.Right;
                        break;
                }
                var nb = quarter % 2 == 0
                    ? new Rect(x, y, b.Width, b.Height)
                    : new Rect(x, y, b.Height, b.Width);
                result.Add(new TextRegion(r.Text, nb, r.Confidence)
                {
                    LineIndex = r.LineIndex,
                    WordIndex = r.WordIndex
                });
            }
            return result;
        }

        /// <summary>缩略图进入视口才渲染（列表虚拟化 + 缓存）。</summary>
        private async void OnThumbLoaded(object sender, RoutedEventArgs e)
        {
            var thumb = (sender as System.Windows.Controls.Image)?.DataContext as PageThumb;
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

        private void FitToPage()
        {
            // 以窗口高度为基准铺满（宽度超出时横向滚动）；
            // 注意：图片尚未加载时 Width/Height 是 NaN，NaN 参与比例计算会把
            // ScaleTransform 设成 NaN，导致 WPF 测量直接抛"DesiredSize 为 NaN"
            var contentWidth = pageImage.Width;
            var contentHeight = pageImage.Height;
            var viewportWidth = pageScroll.ViewportWidth;
            var viewportHeight = pageScroll.ViewportHeight;
            if (double.IsNaN(contentWidth) || double.IsNaN(contentHeight) || contentWidth <= 0 || contentHeight <= 0) return;
            if (double.IsNaN(viewportWidth) || double.IsNaN(viewportHeight) || viewportWidth <= 0 || viewportHeight <= 0) return;
            // 整页可见：宽高都适配取较小比例，初始不出现滚动条
            var scale = Math.Min((viewportWidth - 2) / contentWidth, (viewportHeight - 2) / contentHeight);
            SetZoom(scale);
        }

        private void SetZoom(double zoom)
        {
            if (double.IsNaN(zoom) || zoom <= 0) return;
            _zoom = Math.Max(MinZoom, Math.Min(MaxZoom, zoom));
            pageScale.ScaleX = _zoom;
            pageScale.ScaleY = _zoom;
        }

        private void SetRotation(int quarter)
        {
            _rotation = ((quarter % 4) + 4) % 4;
            _ = LoadPageAsync(_pageIndex);
        }

        private void OnRotateLeft(object sender, RoutedEventArgs e) => SetRotation(_rotation - 1);
        private void OnRotateRight(object sender, RoutedEventArgs e) => SetRotation(_rotation + 1);

        /// <summary>把当前页渲染成高分辨率、无界面元素、按当前旋转方向的位图。</summary>
        private async Task<BitmapSource> RenderCurrentPageImageAsync()
        {
            if (_document == null) return null;
            var index = _pageIndex;
            var quarter = _rotation % 4;
            var data = await Task.Run(() => _document.RenderPage(index, RenderPxPerPoint * 2.0));
            var bitmap = data.ToBitmapSource();
            bitmap = RotateBitmap(bitmap, quarter, out _, out _);
            return bitmap;
        }

        private async void OnCopyPage(object sender, RoutedEventArgs e)
        {
            try
            {
                var bitmap = await RenderCurrentPageImageAsync();
                if (bitmap == null) return;
                Clipboard.SetImage(bitmap);
                try
                {
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var ms = new System.IO.MemoryStream())
                    {
                        png.Save(ms);
                        ms.Position = 0;
                        var data = new DataObject();
                        data.SetData(DataFormats.Bitmap, bitmap);
                        data.SetData("PNG", ms);
                        Clipboard.SetDataObject(data, true);
                    }
                }
                catch
                {
                    // PNG 附加格式失败时保留 DIB 图片，忽略
                }
                Debug.WriteLine("[LiveText][PDF] 已复制第 " + (_pageIndex + 1) + " 页图片 " + bitmap.PixelWidth + "x" + bitmap.PixelHeight);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LiveText][PDF] 复制页面失败: " + ex.Message);
            }
        }

        private async void OnSavePage(object sender, RoutedEventArgs e)
        {
            try
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "PNG Image|*.png",
                    FileName = (System.IO.Path.GetFileNameWithoutExtension(_path) ?? "page") + "_p" + (_pageIndex + 1) + ".png"
                };
                if (dialog.ShowDialog() != true) return;
                var bitmap = await RenderCurrentPageImageAsync();
                if (bitmap == null) return;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var fs = System.IO.File.Create(dialog.FileName)) encoder.Save(fs);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LiveText][PDF] 保存页面失败: " + ex.Message);
            }
        }

        private void OnToolbarHover(object sender, MouseEventArgs e)
        {
            var p = e.GetPosition(toolbar);
            const double slack = 16;
            var inside = p.X >= -slack && p.Y >= -slack &&
                         p.X <= toolbar.ActualWidth + slack && p.Y <= toolbar.ActualHeight + slack;
            SetToolbarVisible(inside);
        }

        private void SetToolbarVisible(bool show)
        {
            if (toolbar == null || _toolbarVisible == show) return;
            _toolbarVisible = show;
            var duration = TimeSpan.FromMilliseconds(show ? 120 : 220);
            toolbar.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(show ? 1d : 0d, duration));
            toolbar.IsHitTestVisible = show;
        }

        /// <summary>识别引擎显示名：状态徽标要区分 OneOCR 与 WinOCR（回退来源）。</summary>
        private static string EngineLabel(IOcrEngine engine)
        {
            if (engine is OneOcrEngine) return "OneOCR";
            if (engine is WindowsOcrEngine) return "WinOCR";
            return engine?.EngineName ?? "OCR";
        }

        /// <summary>左上角状态徽标：显示几秒自动淡出（失败 5 秒、正常 2.5 秒），悬停左上角重现，离开再淡出。</summary>
        private void ShowPdfStatus(string text, bool sticky)
        {
            if (string.IsNullOrEmpty(text) || statusBadge == null) return;
            _lastStatusText = text;
            statusText.Text = text;
            // 与工具栏同款 MDL2：成功打勾 E73E，失败警示 E7BA
            statusGlyph.Text = sticky ? "\uE7BA" : "\uE73E";
            SetStatusOpacity(1d);
            if (_statusFadeTimer != null) _statusFadeTimer.Stop();
            _statusFadeTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(sticky ? 5d : 2.5d)
            };
            _statusFadeTimer.Tick += (s, e) =>
            {
                _statusFadeTimer.Stop();
                if (!_statusHovered) SetStatusOpacity(0d);
            };
            _statusFadeTimer.Start();
        }

        private void OnStatusHover(object sender, MouseEventArgs e)
        {
            if (statusBadge == null || string.IsNullOrEmpty(_lastStatusText)) return;
            var p = e.GetPosition(pageArea);
            var hovered = p.X <= 480d && p.Y <= 48d;
            if (hovered == _statusHovered) return;
            _statusHovered = hovered;
            if (hovered)
            {
                if (_statusFadeTimer != null) _statusFadeTimer.Stop();
                statusText.Text = _lastStatusText;
                SetStatusOpacity(1d);
            }
            else
            {
                SetStatusOpacity(0d);
            }
        }

        private void SetStatusOpacity(double to)
        {
            statusBadge.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(
                to, TimeSpan.FromMilliseconds(to > 0.5 ? 120 : 250)));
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
                        _autoFit = false;
                        SetZoom(_zoom * 1.1);
                        e.Handled = true;
                        return;
                    case Key.OemMinus:
                    case Key.Subtract:
                        _autoFit = false;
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

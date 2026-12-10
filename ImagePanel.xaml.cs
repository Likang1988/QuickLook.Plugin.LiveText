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

using Microsoft.Win32;
using QuickLook.Common.Annotations;
using QuickLook.Common.ExtensionMethods;
using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.ImageViewer.NativeMethods;
using QuickLook.Plugin.ImageViewer.LiveText;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuickLook.Plugin.ImageViewer;

public partial class ImagePanel : UserControl, INotifyPropertyChanged, IDisposable
{
    private Visibility _backgroundVisibility = Visibility.Visible;
    private ContextObject _contextObject;
    private Point? _dragInitPos;
    private Uri _imageSource;
    private bool _isZoomFactorFirstSet = true;
    private DateTime _lastZoomTime = DateTime.MinValue;
    private double _maxZoomFactor = 3d;
    private MetaProvider _meta;
    private double _minZoomFactor = 0.1d;
    private BitmapScalingMode _renderMode = BitmapScalingMode.Linear;
    private bool _showZoomLevelInfo = true;
    private BitmapSource _source;
    private double _zoomFactor = 1d;

    private bool _zoomToFit = true;
    private double _zoomToFitFactor;
    private bool _zoomWithControlKey;

    private int _rotationAngle;
    private BitmapSource _originalSource;

    private Visibility _rotateIconVisibility = Visibility.Visible;
    private Visibility _saveAsVisibility = Visibility.Collapsed;
    private Visibility _reverseColorVisibility = Visibility.Collapsed;
    private Visibility _metaIconVisibility = Visibility.Visible;
    private Visibility _liveTextIconVisibility = Visibility.Visible;

    // LiveText related fields
    private IOcrEngine _ocrEngine;
    private LiveTextSettings _liveTextSettings;
    private bool _isLiveTextEnabled;
    private bool _liveTextAvailable;
    private bool _isOcrProcessing;
    private CancellationTokenSource _ocrCancellationTokenSource;

    public ImagePanel()
    {
        InitializeComponent();

        Resources.MergedDictionaries.Clear();

        buttonRotate.ToolTip = Loc.Get("旋转图片", "Rotate image");
        buttonBackgroundColour.ToolTip = Loc.Get("切换背景", "Toggle background");

        buttonRotate.Click += OnRotateOnClick;

        buttonSaveAs.Click += OnSaveAsOnClick;

        buttonReverseColor.Click += OnReverseColorOnClick;

        buttonMeta.Click += (sender, e) =>
            textMeta.Visibility = textMeta.Visibility == Visibility.Collapsed
                ? Visibility.Visible
                : Visibility.Collapsed;

        buttonBackgroundColour.Click += OnBackgroundColourOnClick;
        
        SizeChanged += ImagePanel_SizeChanged;
        viewPanelImage.DoZoomToFit += (sender, e) => DoZoomToFit();
        viewPanelImage.ImageLoaded += (sender, e) =>
        {
            ContextObject.IsBusy = false;
            _originalSource = viewPanelImage.Source as BitmapSource;
            Source = _originalSource;
            // 图片就绪后按设置自动识别文字（类微信/照片：打开即可选字）
            TryStartAutoLiveText();
            //UpdateSizeInfo();
        };

        viewPanel.PreviewMouseWheel += ViewPanel_PreviewMouseWheel;
        // 滚动（含 Ctrl+滚轮滚动、滚动条拖动）后识别框随内容移动
        viewPanel.ScrollChanged += (s, e) => RemapOcrOverlay();
        viewPanel.MouseLeftButtonDown += ViewPanel_MouseLeftButtonDown;
        viewPanel.MouseMove += ViewPanel_MouseMove;
        viewPanel.MouseDoubleClick += ViewPanel_MouseDoubleClick;

        viewPanel.ManipulationInertiaStarting += ViewPanel_ManipulationInertiaStarting;
        viewPanel.ManipulationStarting += ViewPanel_ManipulationStarting;
        viewPanel.ManipulationDelta += ViewPanel_ManipulationDelta;
        
        // Initialize LiveText
        InitializeLiveText();

        // 工具栏悬停显隐
        InitializeToolbarHover();

        //Loaded += (s, e) => UpdateSizeInfo();
    }

    internal ImagePanel(ContextObject context, MetaProvider meta) : this()
    {
        ContextObject = context;
        Meta = meta;

        var s = meta.GetSize();
        //_minZoomFactor = Math.Min(200d / s.Height, 400d / s.Width);
        //_maxZoomFactor = Math.Min(9000d / s.Height, 9000d / s.Width);

        ShowMeta();
        Theme = ContextObject.Theme;
        
        // Check if LiveText should be enabled for this image
        CheckLiveTextAvailability();
    }

    private bool _toolbarVisible;

    /// <summary>
    /// 工具栏默认隐藏：鼠标进入右上角按钮区域才淡入，离开即淡出。
    /// 用 panel 级 AddHandler(handledEventsToo) 捕获，保证 LiveText overlay
    /// 盖在最上层时也能感知鼠标位置。
    /// </summary>
    private void InitializeToolbarHover()
    {
        AddHandler(MouseMoveEvent, new MouseEventHandler(OnPanelMouseMove), true);
        MouseLeave += (s, e) => SetToolbarVisible(false);
    }

    private void OnPanelMouseMove(object sender, MouseEventArgs e)
    {
        if (toolbarPanel == null) return;
        var p = e.GetPosition(toolbarPanel);
        const double slack = 14;
        var inside = p.X >= -slack && p.Y >= -slack &&
                     p.X <= toolbarPanel.ActualWidth + slack &&
                     p.Y <= toolbarPanel.ActualHeight + slack;
        SetToolbarVisible(inside);
    }

    private void SetToolbarVisible(bool show)
    {
        if (toolbarPanel == null || _toolbarVisible == show) return;
        _toolbarVisible = show;
        var duration = TimeSpan.FromMilliseconds(show ? 120 : 220);
        toolbarPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1d : 0d, duration));
        toolbarPanel.IsHitTestVisible = show;
    }

    private void UpdateSizeInfo()
    {
        //if (SizeInfoTextBlock == null || _source == null)
        //    return;

        //var scaleX = _source.PixelWidth > 0 ? ActualWidth / _source.PixelWidth * ZoomFactor : 0;
        //var scaleY = _source.PixelHeight > 0 ? ActualHeight / _source.PixelHeight * ZoomFactor : 0;

        //var dpiScale = VisualTreeHelper.GetDpi(this);

        //SizeInfoTextBlock.Text = $"Window: {ActualWidth:F0}x{ActualHeight:F0} (DPI: {dpiScale.DpiScaleX * 100:F0}%)" +
        //                         $"\nImage: {_source.PixelWidth}x{_source.PixelHeight} ({(ZoomFactor * 100):F0}%)";
    }

    public bool ZoomWithControlKey
    {
        get => _zoomWithControlKey;
        set
        {
            _zoomWithControlKey = value;
            OnPropertyChanged();
        }
    }

    public bool ShowZoomLevelInfo
    {
        get => _showZoomLevelInfo;
        set
        {
            if (value == _showZoomLevelInfo) return;
            _showZoomLevelInfo = value;
            OnPropertyChanged();
        }
    }

    public Themes Theme
    {
        get => ContextObject?.Theme ?? Themes.Dark;
        set
        {
            ContextObject.Theme = value;
            OnPropertyChanged();
        }
    }

    public BitmapScalingMode RenderMode
    {
        get => _renderMode;
        set
        {
            _renderMode = value;
            OnPropertyChanged();
        }
    }

    public bool ZoomToFit
    {
        get => _zoomToFit;
        set
        {
            _zoomToFit = value;
            OnPropertyChanged();
        }
    }

    public Visibility RotateIconVisibility
    {
        get => _rotateIconVisibility;
        set
        {
            _rotateIconVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility SaveAsVisibility
    {
        get => _saveAsVisibility;
        set
        {
            _saveAsVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility ReverseColorVisibility
    {
        get => _reverseColorVisibility;
        set
        {
            _reverseColorVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility MetaIconVisibility
    {
        get => _metaIconVisibility;
        set
        {
            _metaIconVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility LiveTextIconVisibility
    {
        get => _liveTextIconVisibility;
        set
        {
            _liveTextIconVisibility = value;
            OnPropertyChanged();
        }
    }

    public bool IsLiveTextEnabled
    {
        get => _isLiveTextEnabled;
        set
        {
            _isLiveTextEnabled = value;
            OnPropertyChanged();
            
            if (liveTextOverlay != null)
                liveTextOverlay.ToggleLiveTextMenuHeader =
                    value ? Loc.Get("关闭文字识别", "Disable Text Recognition")
                          : Loc.Get("开启文字识别", "Enable Text Recognition");

            if (value)
            {
                liveTextOverlay.Visibility = Visibility.Visible;
                liveTextOverlay.IsHitTestVisible = true;
                _ = PerformOcrAsync();
            }
            else
            {
                liveTextOverlay.Visibility = Visibility.Collapsed;
                liveTextOverlay.IsHitTestVisible = false;
                CancelOcr();
            }
        }
    }

    public bool IsOcrProcessing
    {
        get => _isOcrProcessing;
        set
        {
            _isOcrProcessing = value;
            OnPropertyChanged();
        }
    }

    public Visibility BackgroundVisibility
    {
        get => _backgroundVisibility;
        set
        {
            _backgroundVisibility = value;
            OnPropertyChanged();
        }
    }

    public double MinZoomFactor
    {
        get => _minZoomFactor;
        set
        {
            _minZoomFactor = value;
            OnPropertyChanged();
        }
    }

    public double MaxZoomFactor
    {
        get => _maxZoomFactor;
        set
        {
            _maxZoomFactor = value;
            OnPropertyChanged();
        }
    }

    public double ZoomToFitFactor
    {
        get => _zoomToFitFactor;
        private set
        {
            _zoomToFitFactor = value;
            OnPropertyChanged();
        }
    }

    public double ZoomFactor
    {
        get => _zoomFactor;
        private set
        {
            _zoomFactor = value;
            OnPropertyChanged();

            if (_isZoomFactorFirstSet)
            {
                _isZoomFactorFirstSet = false;
                return;
            }

            if (ShowZoomLevelInfo)
                ((Storyboard)zoomLevelInfo.FindResource("StoryboardShowZoomLevelInfo")).Begin();
        }
    }

    public Uri ImageUriSource
    {
        get => _imageSource;
        set
        {
            _imageSource = value;

            OnPropertyChanged();
        }
    }

    public BitmapSource Source
    {
        get => _source;
        set
        {
            _source = value;
            OnPropertyChanged();
            viewPanelImage.Source = _source;
        }
    }

    public ContextObject ContextObject
    {
        get => _contextObject;
        set
        {
            _contextObject = value;
            OnPropertyChanged();
        }
    }

    public MetaProvider Meta
    {
        get => _meta;
        set
        {
            if (Equals(value, _meta)) return;
            _meta = value;
            OnPropertyChanged();
        }
    }

    public void Dispose()
    {
        CancelOcr();
        _ocrEngine = null;
        viewPanelImage?.Dispose();
        viewPanelImage = null;
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private void OnRotateOnClick(object sender, RoutedEventArgs e)
    {
        _rotationAngle = (_rotationAngle + 90) % 360;
        ApplyTransformations();
        InvalidateOcr();
        if (IsLiveTextEnabled) _ = PerformOcrAsync(true);
    }

    private void OnSaveAsOnClick(object sender, RoutedEventArgs e)
    {
        if (_source == null)
        {
            return;
        }

        var dialog = new SaveFileDialog()
        {
            Filter = "PNG Image|*.png",
            DefaultExt = ".png",
            FileName = Path.GetFileNameWithoutExtension(ContextObject.Title)
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                if (File.Exists(dialog.FileName))
                {
                    File.Delete(dialog.FileName);
                }

                PngBitmapEncoder encoder = new();
                encoder.Frames.Add(BitmapFrame.Create(_source));
                using FileStream stream = new(dialog.FileName, FileMode.Create, FileAccess.Write);
                encoder.Save(stream);
            }
            catch
            {
                ///
            }
        }
    }

    private void OnReverseColorOnClick(object sender, RoutedEventArgs e)
    {
        if (_source == null)
        {
            return;
        }

        Source = Source.InvertColors();
        _originalSource = Source;
        _rotationAngle = 0;
    }

    private void ApplyTransformations()
    {
        if (_originalSource == null) return;

        var transformedBitmap = new TransformedBitmap();
        transformedBitmap.BeginInit();
        transformedBitmap.Source = _originalSource;
        transformedBitmap.Transform = new RotateTransform(_rotationAngle);
        transformedBitmap.EndInit();

        Source = transformedBitmap;
    }

    private void OnBackgroundColourOnClick(object sender, RoutedEventArgs e)
    {
        Theme = Theme == Themes.Dark ? Themes.Light : Themes.Dark;

        SettingHelper.Set("LastTheme", (int)Theme, "QuickLook.Plugin.ImageViewer");
    }

    private void ShowMeta()
    {
        textMeta.Inlines.Clear();
        Meta.GetExif().Values.ForEach(m =>
        {
            if (string.IsNullOrWhiteSpace(m.Item1) || string.IsNullOrWhiteSpace(m.Item2))
                return;

            textMeta.Inlines.Add(new Run(m.Item1) { FontWeight = FontWeights.SemiBold });
            textMeta.Inlines.Add(": ");
            textMeta.Inlines.Add(m.Item2);
            textMeta.Inlines.Add("\r\n");
        });
        textMeta.Inlines.Remove(textMeta.Inlines.LastInline);
        if (!textMeta.Inlines.Any())
            MetaIconVisibility = Visibility.Collapsed;
    }

    public event EventHandler<int> ImageScrolled;

    public event EventHandler ZoomChanged;

    private void ImagePanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateZoomToFitFactor();

        if (ZoomToFit)
            DoZoomToFit();

        //UpdateSizeInfo();
    }

    private void ViewPanel_ManipulationInertiaStarting(object sender, ManipulationInertiaStartingEventArgs e)
    {
        e.TranslationBehavior = new InertiaTranslationBehavior
        {
            InitialVelocity = e.InitialVelocities.LinearVelocity,
            DesiredDeceleration = 10d * 96d / (1000d * 1000d)
        };
    }

    private void ViewPanel_ManipulationStarting(object sender, ManipulationStartingEventArgs e)
    {
        e.ManipulationContainer = viewPanel;
        e.Mode = ManipulationModes.Scale | ManipulationModes.Translate;
    }

    private void ViewPanel_ManipulationDelta(object sender, ManipulationDeltaEventArgs e)
    {
        var delta = e.DeltaManipulation;

        var newZoom = ZoomFactor + ZoomFactor * (delta.Scale.X - 1);

        Zoom(newZoom);
        RemapOcrOverlay();

        viewPanel.ScrollToHorizontalOffset(viewPanel.HorizontalOffset - delta.Translation.X);
        viewPanel.ScrollToVerticalOffset(viewPanel.VerticalOffset - delta.Translation.Y);

        e.Handled = true;
    }

    private void ViewPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 当实况文本模式启用时，禁用图像平移功能
        if (IsLiveTextEnabled)
        {
            return;
        }

        e.MouseDevice.Capture(viewPanel);

        _dragInitPos = e.GetPosition(viewPanel);
        var temp = _dragInitPos.Value; // Point is a type value
        temp.Offset(viewPanel.HorizontalOffset, viewPanel.VerticalOffset);
        _dragInitPos = temp;
    }

    private void ViewPanel_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        DoZoomToFit();
        //UpdateSizeInfo();
    }

    private void ViewPanel_MouseMove(object sender, MouseEventArgs e)
    {
        // 当实况文本模式启用时，禁用图像平移功能
        if (IsLiveTextEnabled)
        {
            return;
        }

        if (!_dragInitPos.HasValue)
            return;

        if (e.LeftButton == MouseButtonState.Released)
        {
            e.MouseDevice.Capture(null);

            _dragInitPos = null;
            return;
        }

        e.Handled = true;

        var delta = _dragInitPos.Value - e.GetPosition(viewPanel);

        viewPanel.ScrollToHorizontalOffset(delta.X);
        viewPanel.ScrollToVerticalOffset(delta.Y);
    }

    private void ViewPanel_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // 自动模式常驻识别，不要因为滚轮缩放就退出；手动模式保留"滚轮退出识别"的手感
        if (IsLiveTextEnabled && !(_liveTextSettings?.AutoLiveText ?? false))
        {
            OnLiveTextOnClick(this, null);
        }
        e.Handled = true;

        // normal scroll when Control is not pressed, useful for PdfViewer
        if (ZoomWithControlKey && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            viewPanel.ScrollToVerticalOffset(viewPanel.VerticalOffset - e.Delta);
            ImageScrolled?.Invoke(this, e.Delta);
            return;
        }

        // otherwise, perform normal zooming
        var newZoom = ZoomFactor + ZoomFactor * e.Delta / 120 * 0.1;

        Zoom(newZoom);
        RemapOcrOverlay();

        //UpdateSizeInfo();
    }

    public Size GetScrollSize()
    {
        return new Size(viewPanel.ScrollableWidth, viewPanel.ScrollableHeight);
    }

    public Point GetScrollPosition()
    {
        return new Point(viewPanel.HorizontalOffset, viewPanel.VerticalOffset);
    }

    public void SetScrollPosition(Point point)
    {
        viewPanel.ScrollToHorizontalOffset(point.X);
        viewPanel.ScrollToVerticalOffset(point.Y);
    }

    public void DoZoomToFit()
    {
        UpdateZoomToFitFactor();

        Zoom(ZoomToFitFactor, false, true);
        RemapOcrOverlay();
    }

    private void UpdateZoomToFitFactor()
    {
        if (viewPanelImage?.Source == null)
        {
            ZoomToFitFactor = 1d;
            return;
        }

        var factor = Math.Min(viewPanel.ActualWidth / viewPanelImage.Source.Width,
            viewPanel.ActualHeight / viewPanelImage.Source.Height);

        ZoomToFitFactor = factor;
    }

    public void ResetZoom()
    {
        ZoomToFitFactor = 1;
        Zoom(1d, true, ZoomToFit);
        RemapOcrOverlay();
    }

    public void Zoom(double factor, bool suppressEvent = false, bool isToFit = false)
    {
        if (viewPanelImage?.Source == null)
            return;

        // pause when fit width
        if (ZoomFactor < ZoomToFitFactor && factor > ZoomToFitFactor
            || ZoomFactor > ZoomToFitFactor && factor < ZoomToFitFactor)
        {
            factor = ZoomToFitFactor;
            ZoomToFit = true;
        }
        // pause when 100%
        else if (ZoomFactor < 1 && factor > 1 || ZoomFactor > 1 && factor < 1)
        {
            factor = 1;
            ZoomToFit = false;
        }
        else
        {
            if (!isToFit)
                ZoomToFit = false;
        }

        factor = Math.Max(factor, MinZoomFactor);
        factor = Math.Min(factor, MaxZoomFactor);

        ZoomFactor = factor;

        var position = ZoomToFit
            ? new Point(viewPanelImage.Source.Width / 2, viewPanelImage.Source.Height / 2)
            : Mouse.GetPosition(viewPanelImage);

        viewPanelImage.LayoutTransform = new ScaleTransform(factor, factor);

        viewPanel.InvalidateMeasure();

        // critical for calculating offset
        viewPanel.ScrollToHorizontalOffset(0);
        viewPanel.ScrollToVerticalOffset(0);
        UpdateLayout();

        var offset = viewPanelImage.TranslatePoint(position, viewPanel) - Mouse.GetPosition(viewPanel);
        viewPanel.ScrollToHorizontalOffset(offset.X);
        viewPanel.ScrollToVerticalOffset(offset.Y);
        UpdateLayout();

        if (!suppressEvent)
            FireZoomChangedEvent();
    }

    private void FireZoomChangedEvent()
    {
        _lastZoomTime = DateTime.Now;

        Task.Delay(500).ContinueWith(t =>
        {
            if (DateTime.Now - _lastZoomTime < TimeSpan.FromSeconds(0.5))
                return;

            Debug.WriteLine($"FireZoomChangedEvent fired: {Thread.CurrentThread.ManagedThreadId}");

            Dispatcher.BeginInvoke(new Action(() => { ZoomChanged?.Invoke(this, EventArgs.Empty); RemapOcrOverlay(); }),
                DispatcherPriority.Background);
        });
    }

    [NotifyPropertyChangedInvocator]
    protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void ScrollToTop()
    {
        viewPanel.ScrollToTop();
    }

    public void ScrollToBottom()
    {
        viewPanel.ScrollToBottom();
    }

    #region LiveText Methods

    private void InitializeLiveText()
    {
        try
        {
            _liveTextSettings = new LiveTextSettings();
            _ocrEngine = CreateOcrEngine();
            
            // 右键菜单里的"关闭/开启文字识别"
            liveTextOverlay.ToggleLiveTextRequested += (sender, e) =>
            {
                if (IsLiveTextEnabled)
                {
                    IsLiveTextEnabled = false;
                    liveTextOverlay.Clear();
                }
                else
                {
                    IsLiveTextEnabled = true;
                }
            };
            liveTextOverlay.ToggleLiveTextMenuHeader = Loc.Get("关闭文字识别", "Disable Text Recognition");

            // 左上角状态徽标接线：QuietMode 下事件照常广播，失败类文案驻留 5 秒
            liveTextOverlay.StatusChanged += (sender, msg) =>
            {
                if (string.IsNullOrEmpty(msg) || statusBadge == null) return;
                // 之前用 msg.StartsWith("识别到") 判断成败，换英文文案就会失效；改为按失败特征词判定（中英两套）
                statusBadge.Show(msg, IsStatusFailure(msg));
            };
            // handledEventsToo=true：拖拽平移等逻辑可能把 MouseMove 标成已处理，悬停检测仍要收到
            AddHandler(MouseMoveEvent, new System.Windows.Input.MouseEventHandler(OnStatusHover), true);
            MouseLeave += (s, e) => { if (statusBadge != null) statusBadge.SetHover(false); };

            // Set up event handlers for the overlay
            liveTextOverlay.TextSelected += (sender, e) => 
            {
                // Optional: Show a brief notification that text was copied
            };
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to initialize LiveText: {ex.Message}");
            LiveTextIconVisibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// 状态文案是否属于"失败类"（徽标据此延长驻留并换配色）。
    /// 按失败特征词匹配，中英两套文案都能命中；不依赖句式前缀。
    /// </summary>
    private static bool IsStatusFailure(string msg)
    {
        var markers = new[]
        {
            Loc.Get("识别失败", "Recognition failed"),
            Loc.Get("滤掉", "filtered"),
            Loc.Get("未识别到", "No text recognized"),
            Loc.Get("尚未加载", "not loaded"),
            Loc.Get("未产生结果", "no result"),
            Loc.Get("不可用", "unavailable"),
        };
        foreach (var m in markers)
        {
            if (msg.IndexOf(m, StringComparison.Ordinal) >= 0) return true;
        }
        return false;
    }

    private IOcrEngine CreateOcrEngine()
    {
        var pref = (_liveTextSettings?.OcrEngine ?? "oneocr").Trim().ToLowerInvariant();
        if (pref != "winocr")
        {
            try
            {
                return new OneOcrEngine();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LiveText] OneOCR 引擎不可用，回退 Windows OCR: " + ex.Message);
            }
        }
        return new WindowsOcrEngine();
    }

    private async void CheckLiveTextAvailability()
    {
        if (_ocrEngine == null)
            return;

        try
        {
            var isAvailable = await _ocrEngine.IsAvailableAsync();
            if (!isAvailable && _ocrEngine is OneOcrEngine)
            {
                // 截图工具组件缺失时静默回退到零依赖的 Windows OCR
                _ocrEngine = new WindowsOcrEngine();
                isAvailable = await _ocrEngine.IsAvailableAsync();
            }
            _liveTextAvailable = isAvailable;
            LiveTextIconVisibility = isAvailable ? Visibility.Visible : Visibility.Collapsed;
            TryStartAutoLiveText();
        }
        catch
        {
            _liveTextAvailable = false;
            LiveTextIconVisibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// 打开图片即自动识别（类微信图片体验）：不点按钮、不压暗背景、不弹状态条。
    /// 只对静态图片启用；动图每帧变化会反复识别，跳过。
    /// </summary>
    private void TryStartAutoLiveText()
    {
        if (!_liveTextAvailable || _source == null || IsLiveTextEnabled) return;
        if (_liveTextSettings == null || !_liveTextSettings.AutoLiveText) return;
        if (IsAnimatedLikeSource()) return;

        liveTextOverlay.QuietMode = true;
        liveTextOverlay.DimBackground = _liveTextSettings.DimTextBackground;
        liveTextOverlay.IsHitTestVisible = true;

        // 等布局完成再开识别，保证 MapRegionsToOverlay 能取到正确的视觉变换
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_source == null || IsLiveTextEnabled) return;
            IsLiveTextEnabled = true;
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private bool IsAnimatedLikeSource()
    {
        try
        {
            var path = LocalFilePath();
            if (string.IsNullOrEmpty(path)) return false;
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return ext == ".gif" || ext == ".apng" || ext == ".webp" || ext == ".svg"
                || ext == ".ani" || ext == ".cur" || ext == ".avif";
        }
        catch
        {
            return false;
        }
    }

    private async void OnLiveTextOnClick(object sender, RoutedEventArgs e)
    {
        IsLiveTextEnabled = !IsLiveTextEnabled;

        // 启用或禁用 LiveTextOverlay 的鼠标事件处理
        liveTextOverlay.IsHitTestVisible = IsLiveTextEnabled;

        if (IsLiveTextEnabled)
        {
            await PerformOcrAsync();
        }
        else
        {
            liveTextOverlay.Clear();
            CancelOcr();
        }
    }

    // v0.5 的抓屏识别实现在 v0.6 已整体删除：见 ImagePanel.LiveText.cs



    private void CancelOcr()
    {
        _ocrCancellationTokenSource?.Cancel();
        _ocrCancellationTokenSource?.Dispose();
        _ocrCancellationTokenSource = null;
    }

    #endregion
}

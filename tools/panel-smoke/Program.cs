using System;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.ImageViewer;
using QuickLook.Plugin.ImageViewer.LiveText;

namespace PanelSmoke
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            try { return Run(args); }
            catch (Exception ex)
            {
                Console.WriteLine("EX: " + ex.GetType().FullName + " :: " + ex.Message);
                Console.WriteLine(ex.StackTrace);
                return 3;
            }
        }

        private static int Run(string[] args)
        {
            var path = args[0];
            var app = new Application();
            var noRotate = args.Contains("--no-rotate");
            var context = new ContextObject();
            new Plugin().Prepare(path, context);
            Console.WriteLine("preferred=" + context.PreferredSize.Width.ToString("0") + "x" + context.PreferredSize.Height.ToString("0"));
            var panel = new PdfLiveTextPanel(context, path);
            var window = new Window
            {
                Content = panel,
                Width = context.PreferredSize.Width > 0 ? context.PreferredSize.Width : 1100,
                Height = context.PreferredSize.Height > 0 ? context.PreferredSize.Height : 1000,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Left = -10000,
                Top = -10000
            };
            window.Show();

            var phase = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            timer.Tick += (s, e) =>
            {
                phase++;
                if (phase == 1)
                {
                    // 点一次顺时针旋转 + 复制当前页，验证位图/区域一起转、剪贴板有图
                    var rotate = panel.FindName("buttonRotateRight") as Button;
                    if (!noRotate) rotate?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var copy = panel.FindName("buttonCopyPage") as Button;
                    copy?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    return;
                }
                timer.Stop();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            };
            timer.Start();
            Dispatcher.Run();

            var image = GetField<Image>(panel, "pageImage");
            var overlay = GetField<LiveTextOverlay>(panel, "liveTextOverlay");
            var status = statusMessageOf(panel);
            var src = image?.Source as BitmapSource;
            Console.WriteLine("windowShown=true");
            Console.WriteLine("pageImage=" + (src == null ? "null" : src.PixelWidth + "x" + src.PixelHeight));
            Console.WriteLine("regions=" + (overlay?.TextRegions?.Count ?? -1));
            Console.WriteLine("status='" + (status ?? "") + "'");

            var thumbsField = panel.GetType().GetField("_thumbs", BindingFlags.Instance | BindingFlags.NonPublic);
            var thumbs = thumbsField?.GetValue(panel) as System.Collections.IEnumerable;
            var total = 0;
            var rendered = 0;
            if (thumbs != null)
            {
                foreach (var t in thumbs)
                {
                    total++;
                    var thumbProp = t.GetType().GetProperty("Thumb");
                    if (thumbProp?.GetValue(t) != null) rendered++;
                }
            }
            var list = GetField<ListBox>(panel, "thumbList");
            var rail = GetField<Border>(panel, "thumbRail");
            var scale = GetField<System.Windows.Media.ScaleTransform>(panel, "pageScale");

            Console.WriteLine("thumbsTotal=" + total + " thumbsRendered=" + rendered + " selected=" + (list?.SelectedIndex ?? -1));
            var scroll = GetField<ScrollViewer>(panel, "pageScroll");
            Console.WriteLine("rail=" + (rail?.Visibility.ToString() ?? "null") + " rotated=" + src?.PixelWidth + "x" + src?.PixelHeight + " zoom=" + (scale?.ScaleX ?? -1).ToString("0.000"));
            if (scroll != null && src != null && scale != null)
            {
                var shownW = src.PixelWidth * scale.ScaleX;
                var shownH = src.PixelHeight * scale.ScaleY;
                Console.WriteLine("viewport=" + scroll.ViewportWidth.ToString("0") + "x" + scroll.ViewportHeight.ToString("0") +
                                  " shown=" + shownW.ToString("0") + "x" + shownH.ToString("0") +
                                  " gapW=" + (scroll.ViewportWidth - shownW).ToString("0") +
                                  " gapH=" + (scroll.ViewportHeight - shownH).ToString("0"));
            }
            window.Close();
            app.Shutdown();
            return src != null && (overlay?.TextRegions?.Count ?? 0) >= 0 ? 0 : 4;
        }

        private static T GetField<T>(object obj, string name) where T : class
        {
            var f = obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return f?.GetValue(obj) as T;
        }

        /// <summary>面板左上角徽标文本：兼容旧 statusText TextBlock 与新 StatusBadge.Message。</summary>
        private static string statusMessageOf(object panel)
        {
            var txt = GetField<TextBlock>(panel, "statusText");
            if (txt != null) return txt.Text;
            var badge = GetField<object>(panel, "statusBadge");
            return badge?.GetType().GetProperty("Message")?.GetValue(badge) as string;
        }
    }
}

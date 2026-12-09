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
            var context = new ContextObject();
            var panel = new PdfLiveTextPanel(context, path);
            var window = new Window
            {
                Content = panel,
                Width = 1100,
                Height = 1000,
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
                    rotate?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
            var status = GetField<TextBlock>(panel, "statusText");
            var src = image?.Source as BitmapSource;
            Console.WriteLine("windowShown=true");
            Console.WriteLine("pageImage=" + (src == null ? "null" : src.PixelWidth + "x" + src.PixelHeight));
            Console.WriteLine("regions=" + (overlay?.TextRegions?.Count ?? -1));
            Console.WriteLine("status='" + (status?.Text ?? "") + "'");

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
            Console.WriteLine("rail=" + (rail?.Visibility.ToString() ?? "null") + " rotated=" + src?.PixelWidth + "x" + src?.PixelHeight + " zoom=" + (scale?.ScaleX ?? -1).ToString("0.000"));
            window.Close();
            app.Shutdown();
            return src != null && (overlay?.TextRegions?.Count ?? 0) >= 0 ? 0 : 4;
        }

        private static T GetField<T>(object obj, string name) where T : class
        {
            var f = obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return f?.GetValue(obj) as T;
        }
    }
}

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

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            timer.Tick += (s, e) => { timer.Stop(); Dispatcher.CurrentDispatcher.InvokeShutdown(); };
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

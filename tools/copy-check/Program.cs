using System;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.ImageViewer;

namespace CopyCheck
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            var path = args[0];
            var app = new Application();
            var ctx = new ContextObject();
            var panel = new PdfLiveTextPanel(ctx, path);
            var window = new Window
            {
                Content = panel,
                Width = 1100,
                Height = 950,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Left = -10000,
                Top = -10000
            };
            window.Show();

            string text = null;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                try
                {
                    var overlay = GetField<object>(panel, "liveTextOverlay");
                    Invoke(overlay, "SelectAllText");
                    text = (string)Invoke(overlay, "GetSelectedText");
                }
                catch (Exception ex)
                {
                    Console.WriteLine("EX " + ex.GetType().Name + " :: " + ex.Message);
                    var inner = ex.InnerException;
                    while (inner != null)
                    {
                        Console.WriteLine("  inner " + inner.GetType().Name + " :: " + inner.Message);
                        inner = inner.InnerException;
                    }
                }
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            };
            timer.Start();
            Dispatcher.Run();
            window.Close();
            app.Shutdown();

            Console.WriteLine("text=" + (text == null ? "<null>" : "len " + text.Length));
            if (text != null)
            {
                Console.WriteLine("--- copy ---");
                Console.WriteLine(text.Replace("\t", "<TAB>").Replace("\r\n", "<NL>\n"));
                Console.WriteLine("--- end ---");
            }
            return text == null ? 1 : 0;
        }

        private static T GetField<T>(object obj, string name) where T : class
        {
            var f = obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return f?.GetValue(obj) as T;
        }

        private static object Invoke(object obj, string method)
        {
            return obj.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.Invoke(obj, null);
        }
    }
}

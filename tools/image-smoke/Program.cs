using System;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

// 图像预览左上角徽标冒烟：走 Plugin.Init/Prepare/View 公共入口加载图片（自动识别），
// 等识别完成后反射读 ImagePanel 的 statusBadge.Message 与 overlay 区域数。
namespace ImageSmoke
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            // 本工具用 Debug 配置跑：把面板被 catch 吞掉的 Debug.WriteLine 引到控制台
            System.Diagnostics.Debug.Listeners.Clear();
            System.Diagnostics.Debug.Listeners.Add(new System.Diagnostics.TextWriterTraceListener(Console.Error));
            try { return Run(args); }
            catch (Exception ex)
            {
                Console.WriteLine("EX: " + ex.GetType().FullName + " :: " + ex.Message);
                Console.WriteLine(ex.StackTrace);
                var inner = ex.InnerException;
                while (inner != null)
                {
                    Console.WriteLine("INNER: " + inner.GetType().FullName + " :: " + inner.Message);
                    inner = inner.InnerException;
                }
                return 3;
            }
        }

        private static int Run(string[] args)
        {
            var path = args[0];
            var app = new Application();
            // 给主线程装 Dispatcher 同步上下文：ImagePanel 的 async void 可用性检查要在 UI 线程续体，否则跨线程设属性被吞
            System.Threading.SynchronizationContext.SetSynchronizationContext(
                new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            // 直接探引擎：排除面板接线 vs 引擎本身问题
            try
            {
                var eng = new QuickLook.Plugin.ImageViewer.LiveText.OneOcrEngine();
                Console.WriteLine("oneocr-probe=" + eng.IsAvailableAsync().GetAwaiter().GetResult());
                var weng = new QuickLook.Plugin.ImageViewer.LiveText.WindowsOcrEngine();
                Console.WriteLine("winocr-probe=" + weng.IsAvailableAsync().GetAwaiter().GetResult());
            }
            catch (Exception pex)
            {
                Console.WriteLine("probe-ex: " + pex.Message);
            }
            // 宿主在 App 级合并 QuickLook.Common 样式；独立冒烟自己合，否则 ImagePanel 的 CaptionButtonStyle 解析不到
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/QuickLook.Common;component/Styles/MainWindowStyles.xaml", UriKind.Absolute)
            });
            // CaptionButtonStyle 模板里 {StaticResource SegoeFluent} 是宿主 App 级字体资源（PDF 面板当初就是因此自建样式）——测试里补桩
            var stub = new ResourceDictionary();
            stub["SegoeFluent"] = new System.Windows.Media.FontFamily("Segoe MDL2 Assets");
            app.Resources.MergedDictionaries.Add(stub);
            var plugin = new QuickLook.Plugin.ImageViewer.Plugin();
            plugin.Init();
            var context = new QuickLook.Common.Plugin.ContextObject();
            plugin.Prepare(path, context);
            plugin.View(path, context);
            var panel = context.ViewerContent as UIElement;
            if (panel == null) { Console.WriteLine("ViewerContent 为空"); return 4; }

            var window = new Window
            {
                Content = panel,
                Width = 1100,
                Height = 900,
                WindowStyle = WindowStyle.None,
                ShowInTaskbar = false,
                Left = -10000,
                Top = -10000
            };
            window.Show();

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(args.Length > 1 ? 10 : 7) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            };
            timer.Start();
            Dispatcher.Run();

            var badge = Field(panel, "statusBadge");
            var message = badge?.GetType().GetProperty("Message")?.GetValue(badge) as string;
            var overlay = Field(panel, "liveTextOverlay");
            var regions = overlay?.GetType().GetProperty("TextRegions")?.GetValue(overlay) as System.Collections.ICollection;

            // 探针：图片本体到底加载没有
            var host = Field(panel, "viewPanelImage");
            var imgSrc = host?.GetType().GetProperty("Source")?.GetValue(host);
            Console.WriteLine("imageHost=" + (host == null ? "NULL" : host.GetType().Name) + " source=" + (imgSrc == null ? "null" : imgSrc.GetType().Name));
            Console.WriteLine("isBusy=" + context.IsBusy + " uri=" + (panel.GetType().GetProperty("ImageUriSource")?.GetValue(panel) ?? "null"));
            Console.WriteLine("available=" + Field(panel, "_liveTextAvailable") + " enabled=" + Field(panel, "_isLiveTextEnabled") + " statusBadge=" + (Field(panel, "statusBadge") == null ? "NULL" : "OK"));

            Console.WriteLine("status='" + (message ?? "") + "'");
            Console.WriteLine("regions=" + (regions?.Count ?? -1));
            window.Close();
            app.Shutdown();
            return !string.IsNullOrEmpty(message) && (regions?.Count ?? 0) > 0 ? 0 : 5;
        }

        private static object Field(object obj, string name)
            => obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                ?.GetValue(obj);
    }
}

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using QuickLook.Plugin.ImageViewer.LiveText;

namespace OcrTable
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
                Console.WriteLine("EX " + ex.GetType().FullName + " :: " + ex.Message);
                var inner = ex.InnerException;
                while (inner != null)
                {
                    Console.WriteLine("  inner " + inner.GetType().FullName + " :: " + inner.Message);
                    inner = inner.InnerException;
                }
                return 3;
            }
        }

        private static int Run(string[] args)
        {
            var path = args[0];
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(Path.GetFullPath(path));
            bmp.EndInit();
            bmp.Freeze();

            var engine = new WindowsOcrEngine();
            var ok = engine.IsAvailableAsync().GetAwaiter().GetResult();
            Console.WriteLine("engine=" + engine.EngineName + " available=" + ok);
            if (!ok) return 2;

            var opt = new OcrOptions();
            if (args.Length > 1 && args[1] == "single")
            {
                opt.MultiPass = false;
                opt.MultilingualVoting = false;
                opt.TwoPassScale = false;
                opt.Tiling = false;
                opt.Verbose = true;
            }
            var res = engine.RecognizeDetailedAsync(bmp, opt).GetAwaiter().GetResult();
            Console.WriteLine("regions=" + (res?.Regions?.Count ?? 0) + " notes=" + (res?.Notes ?? ""));
            foreach (var g in (res?.Regions ?? new System.Collections.Generic.List<TextRegion>())
                         .GroupBy(r => r.LineIndex).OrderBy(g => g.Key).Take(12))
                Console.WriteLine("  line " + g.Key + ": " + string.Join(" | ", g.OrderBy(r => r.WordIndex).Select(r => r.Text)));

            var table = TableText.TryFormat(res?.Regions);
            Console.WriteLine("--- table? " + (table != null) + " ---");
            if (table != null)
                Console.WriteLine(table.Replace("\t", "<TAB>").Replace("\r\n", "<NL>\n"));
            return 0;
        }
    }
}

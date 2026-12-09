using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DispatchTest
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            var ql = args.Length > 0 ? args[0] : @"D:\PortableApps\QuickLook";
            var probes = args.Skip(1).ToArray();

            var commonPath = Path.Combine(ql, "QuickLook.Common.dll");
            var common = Assembly.LoadFrom(commonPath);
            var iface = common.GetType("QuickLook.Common.Plugin.IViewer", true);

            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var name = new AssemblyName(e.Name).Name + ".dll";
                var p = Path.Combine(ql, name);
                if (File.Exists(p)) return Assembly.LoadFrom(p);
                return null;
            };

            var roots = new[]
            {
                Path.Combine(ql, @"UserData\QuickLook.Plugin"),
                Path.Combine(ql, @"QuickLook.Plugin"),
            };

            var plugins = new List<object>();
            foreach (var root in roots.Where(Directory.Exists))
            {
                foreach (var lib in Directory.GetFiles(root, "QuickLook.Plugin.*.dll", SearchOption.AllDirectories))
                {
                    try
                    {
                        var asm = Assembly.LoadFrom(lib);
                        foreach (var t in asm.GetExportedTypes())
                        {
                            if (t.IsInterface || t.IsAbstract || !iface.IsAssignableFrom(t)) continue;
                            plugins.Add(Activator.CreateInstance(t));
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("LOAD FAIL " + Path.GetFileName(lib) + ": " + ex.GetType().Name + " " + ex.Message);
                    }
                }
            }

            var prioProp = iface.GetProperty("Priority");
            var canMethod = iface.GetMethod("CanHandle");
            var ordered = plugins.OrderByDescending(p => (int)prioProp.GetValue(p)).ToList();
            Console.WriteLine("loaded plugins: " + ordered.Count);
            foreach (var p in ordered)
            {
                Console.WriteLine("  priority=" + prioProp.GetValue(p) + "  " + p.GetType().Assembly.GetName().Name);
            }

            foreach (var probe in probes)
            {
                var path = Path.GetFullPath(probe);
                Console.WriteLine("\nprobe: " + Path.GetFileName(path));
                object winner = null;
                foreach (var p in ordered)
                {
                    var sw = Stopwatch.StartNew();
                    bool can;
                    try { can = (bool)canMethod.Invoke(p, new object[] { path }); }
                    catch (Exception ex) { Console.WriteLine("  " + p.GetType().Assembly.GetName().Name + " -> EX " + ex.InnerException?.GetType().Name); continue; }
                    sw.Stop();
                    Console.WriteLine("  " + p.GetType().Assembly.GetName().Name.PadRight(32) + " CanHandle=" + can + " (" + sw.ElapsedMilliseconds + "ms)");
                    if (can && winner == null) winner = p;
                }
                Console.WriteLine("  => WINNER: " + (winner == null ? "<InfoPanel default>" : winner.GetType().Assembly.GetName().Name));
            }
            return 0;
        }
    }
}

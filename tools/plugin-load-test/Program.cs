using System;
using System.IO;
using System.Reflection;
using System.Windows;

namespace PluginLoadTest
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            var dll = Path.GetFullPath(args[0]);
            var pluginDir = Path.GetDirectoryName(dll);
            var hostRoot = @"D:\PortableApps\QuickLook";

            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var name = new AssemblyName(e.Name).Name + ".dll";
                foreach (var dir in new[] { pluginDir, hostRoot })
                {
                    var p = Path.Combine(dir, name);
                    if (File.Exists(p)) return Assembly.LoadFrom(p);
                }
                return null;
            };

            var app = new Application();
            try
            {
                var asm = Assembly.LoadFrom(dll);
                var t = asm.GetType("QuickLook.Plugin.ImageViewer.ImagePanel", true);
                var obj = Activator.CreateInstance(t);
                Console.WriteLine("INSTANTIATE OK: " + obj.GetType().FullName);
                return 0;
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                Console.WriteLine("FAIL: " + inner.GetType().FullName + " | " + inner.Message);
                return 1;
            }
        }
    }
}

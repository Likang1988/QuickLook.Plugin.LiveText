using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using Windows.Management.Deployment;

// OneOCR 定位器冒烟测试（先红后绿）：
//   A) 用与插件修复方案相同的机制（WinRT PackageManager）枚举 ScreenSketch 包目录，验证机制可行；
//   B) 反射调用插件的 OneOcrLocator.Ensure()，要求返回「三件套齐全」的缓存目录。
// 修复前：A 成功、B 返回 null → 退出码 3（红）。修复后：B 成功 → 退出码 0（绿）。
// 插件 dll 路径：argv[0] 或环境变量 LT_PLUGIN_DLL，默认取 build/Release 产物。
internal static class Program
{
    private static readonly string[] Required = { "oneocr.dll", "onnxruntime.dll", "oneocr.onemodel" };

    private static int Main(string[] argv)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var dll = argv.Length > 0 ? argv[0]
            : Environment.GetEnvironmentVariable("LT_PLUGIN_DLL")
            ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "..\\..\\..\\..\\..\\build\\Release\\QuickLook.Plugin\\QuickLook.Plugin.LiveText\\QuickLook.Plugin.LiveText.dll"));
        Console.WriteLine("plugin dll: " + dll);

        Console.WriteLine("== A) WinRT PackageManager 枚举 Microsoft.ScreenSketch ==");
        var registered = RegisteredDirs().ToList();
        foreach (var d in registered)
        {
            var trio = Required.All(f => File.Exists(Path.Combine(d, "SnippingTool", f)));
            Console.WriteLine("  " + d + (trio ? "   [SnippingTool\\ 三件套齐全]" : "   [无三件套]"));
        }
        if (registered.Count == 0) Console.WriteLine("  (一个都没找到)");

        Console.WriteLine("== B) OneOcrLocator.Ensure() ==");
        string dir;
        try
        {
            dir = CallLocatorEnsure(dll);
        }
        catch (Exception ex)
        {
            Console.WriteLine("  调用异常: " + ex);
            return 2;
        }
        if (string.IsNullOrEmpty(dir))
        {
            Console.WriteLine("  RESULT: FAIL —— Ensure() 返回 null（定位失败）");
            return 3;
        }
        var missing = Required.Where(f => !File.Exists(Path.Combine(dir, f))).ToList();
        if (missing.Count > 0)
        {
            Console.WriteLine("  RESULT: FAIL —— 目录存在但缺文件: " + string.Join(",", missing));
            return 4;
        }
        var sizeMb = Required.Sum(f => new FileInfo(Path.Combine(dir, f)).Length) / 1048576.0;
        Console.WriteLine("  RESULT: PASS —— " + dir + "（共 " + sizeMb.ToString("F0") + " MB）");
        return 0;
    }

    private static IEnumerable<string> RegisteredDirs()
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value;
        var pm = new PackageManager();
        foreach (var p in pm.FindPackagesForUser(sid))
        {
            string name;
            try { name = p.Id.Name; } catch { continue; }
            if (!string.Equals(name, "Microsoft.ScreenSketch", StringComparison.OrdinalIgnoreCase)) continue;
            string loc = null;
            try { loc = p.InstalledLocation.Path; } catch { }
            if (!string.IsNullOrEmpty(loc)) yield return loc;
        }
    }

    private static string CallLocatorEnsure(string pluginDll)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var simple = new AssemblyName(e.Name).Name;
            var roots = new[]
            {
                Path.GetDirectoryName(pluginDll),
                Environment.GetEnvironmentVariable("LT_EXTRA_PROBE")
            };
            foreach (var r in roots)
            {
                if (string.IsNullOrEmpty(r)) continue;
                var cand = Path.Combine(r, simple + ".dll");
                if (File.Exists(cand)) return Assembly.LoadFrom(cand);
            }
            return null;
        };
        var asm = Assembly.LoadFrom(pluginDll);
        var t = asm.GetType("QuickLook.Plugin.ImageViewer.LiveText.OneOcrLocator", true);
        var m = t.GetMethod("Ensure", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        return (string)m.Invoke(null, null);
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct OneOcrImageInfo
    {
        public int type;
        public int width;
        public int height;
        public int reserved;
        public long step;
        public IntPtr data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct OneOcrBox
    {
        public float x1, y1, x2, y2, x3, y3, x4, y4;
    }

    internal sealed class OneOcrWordResult
    {
        public string Text;
        public OneOcrBox Box;
        public float Confidence;
    }

    internal sealed class OneOcrLineResult
    {
        public string Text;
        public OneOcrBox Box;
        public float Confidence;
        public int WordCount;
        public List<OneOcrWordResult> Words = new List<OneOcrWordResult>();
    }

    /// <summary>
    /// Windows 截图工具（Snipping Tool）内置的 OneOCR 引擎（照片应用的"扫描文本"同源）。
    /// 模型随系统预装（oneocr.dll + oneocr.onemodel + onnxruntime.dll），无需下载分发；
    /// 这里用 LoadLibraryEx + GetProcAddress 直接绑定未公开导出，失败时由上层回退 Windows OCR。
    /// ABI 参考：Coxxs/sp-oneocr、AuroraWright/oneocr。
    /// </summary>
    internal sealed class OneOcrNative : IDisposable
    {
        private const string ModelKey = "kj)TGtrK>f]b[Piow.gU+nC@s\"\"\"\"\"\"4";
        private const uint LoadWithAlteredSearchPath = 0x8;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32.dll")]
        private static extern bool FreeLibrary(IntPtr module);

        private delegate uint CreateInitOptionsFn(out long handle);
        private delegate uint SetDelayLoadFn(long handle, byte value);
        private delegate uint CreatePipelineFn(string modelPath, string key, long initOptions, out long pipeline);
        private delegate uint CreateProcessOptionsFn(out long handle);
        private delegate uint SetMaxLineCountFn(long handle, uint count);
        private delegate uint RunPipelineFn(long pipeline, ref OneOcrImageInfo image, long processOptions, out long result);
        private delegate uint GetLineCountFn(long result, out ulong count);
        private delegate uint GetLineFn(long result, ulong index, out long line);
        private delegate uint GetLineContentFn(long line, out IntPtr text);
        private delegate uint GetLineBoxFn(long line, out IntPtr box);
        private delegate uint GetLineStyleFn(long line, out int style, out float confidence);
        private delegate uint GetLineWordCountFn(long line, out ulong count);
        private delegate uint GetWordFn(long line, ulong index, out long word);
        private delegate uint GetWordConfidenceFn(long word, out float confidence);
        private delegate uint GetWordContentFn(long word, out IntPtr text);
        private delegate uint GetWordBoxFn(long word, out IntPtr box);
        private delegate void ReleaseFn(long handle);

        private IntPtr _module;
        private long _initOptions;
        private long _pipeline;
        private long _processOptions;
        private RunPipelineFn _run;
        private GetLineCountFn _getLineCount;
        private GetLineFn _getLine;
        private GetLineContentFn _getLineContent;
        private GetLineBoxFn _getLineBox;
        private GetLineStyleFn _getLineStyle;
        private GetLineWordCountFn _getLineWordCount;
        private GetWordFn _getWord;
        private GetWordConfidenceFn _getWordConfidence;
        private GetWordContentFn _getWordContent;
        private GetWordBoxFn _getWordBox;
        private ReleaseFn _releaseResult;

        public string EngineDir { get; private set; }

        public OneOcrNative(string engineDir)
        {
            EngineDir = engineDir;
            var dll = Path.Combine(engineDir, "oneocr.dll");
            _module = LoadLibraryExW(dll, IntPtr.Zero, LoadWithAlteredSearchPath);
            if (_module == IntPtr.Zero) throw new DllNotFoundException("oneocr.dll: " + Marshal.GetLastWin32Error());

            _run = Bind<RunPipelineFn>("RunOcrPipeline");
            _getLineCount = Bind<GetLineCountFn>("GetOcrLineCount");
            _getLine = Bind<GetLineFn>("GetOcrLine");
            _getLineContent = Bind<GetLineContentFn>("GetOcrLineContent");
            _getLineBox = Bind<GetLineBoxFn>("GetOcrLineBoundingBox");
            _getLineStyle = Bind<GetLineStyleFn>("GetOcrLineStyle");
            _getLineWordCount = Bind<GetLineWordCountFn>("GetOcrLineWordCount");
            _getWord = Bind<GetWordFn>("GetOcrWord");
            _getWordConfidence = Bind<GetWordConfidenceFn>("GetOcrWordConfidence");
            _getWordContent = Bind<GetWordContentFn>("GetOcrWordContent");
            _getWordBox = Bind<GetWordBoxFn>("GetOcrWordBoundingBox");
            _releaseResult = Bind<ReleaseFn>("ReleaseOcrResult");

            var createInit = Bind<CreateInitOptionsFn>("CreateOcrInitOptions");
            var setDelay = Bind<SetDelayLoadFn>("OcrInitOptionsSetUseModelDelayLoad");
            var createPipeline = Bind<CreatePipelineFn>("CreateOcrPipeline");
            var createPo = Bind<CreateProcessOptionsFn>("CreateOcrProcessOptions");
            var setMax = Bind<SetMaxLineCountFn>("OcrProcessOptionsSetMaxRecognitionLineCount");

            Check(createInit(out _initOptions), "CreateOcrInitOptions");
            setDelay(_initOptions, 0);
            var model = Path.Combine(engineDir, "oneocr.onemodel");
            Check(createPipeline(model, ModelKey, _initOptions, out _pipeline), "CreateOcrPipeline");
            Check(createPo(out _processOptions), "CreateOcrProcessOptions");
            setMax(_processOptions, 1000);
        }

        private T Bind<T>(string name) where T : class
        {
            var p = GetProcAddress(_module, name);
            if (p == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T));
        }

        private static void Check(uint status, string what)
        {
            if (status != 0) throw new InvalidOperationException(Loc.F("{0} 失败，错误码 {1}", "{0} failed with code {1}", what, status));
        }

        public List<OneOcrLineResult> Recognize(byte[] bgra, int width, int height, int stride, int maxLines)
        {
            var list = new List<OneOcrLineResult>();
            var handle = GCHandle.Alloc(bgra, GCHandleType.Pinned);
            try
            {
                var image = new OneOcrImageInfo
                {
                    type = 3,
                    width = width,
                    height = height,
                    step = stride,
                    data = handle.AddrOfPinnedObject()
                };
                long result;
                Check(_run(_pipeline, ref image, _processOptions, out result), "RunOcrPipeline");
                try
                {
                    ulong count;
                    if (_getLineCount(result, out count) != 0) return list;
                    for (ulong i = 0; i < count && list.Count < maxLines; i++)
                    {
                        long line;
                        if (_getLine(result, i, out line) != 0) continue;
                        var item = new OneOcrLineResult();
                        IntPtr text;
                        if (_getLineContent(line, out text) == 0) item.Text = PtrToUtf8(text);
                        IntPtr box;
                        if (_getLineBox(line, out box) == 0 && box != IntPtr.Zero)
                            item.Box = (OneOcrBox)Marshal.PtrToStructure(box, typeof(OneOcrBox));
                        // 行样式(手写/印刷)的 confidence 不是识别质量（实测大量行为 0.04），
                        // 真正可用的是词级置信度，取行内均值。
                        ulong wc = 0;
                        _getLineWordCount(line, out wc);
                        item.WordCount = (int)wc;
                        float wsum = 0f;
                        var wcnt = 0;
                        for (ulong wi = 0; wi < wc; wi++)
                        {
                            long wh;
                            float wcf;
                            if (_getWord(line, wi, out wh) != 0) continue;
                            if (_getWordConfidence(wh, out wcf) != 0) continue;
                            wsum += wcf;
                            wcnt++;
                        }
                        if (wcnt > 0)
                        {
                            item.Confidence = wsum / wcnt;
                        }
                        else
                        {
                            int style;
                            item.Confidence = _getLineStyle(line, out style, out var sc) == 0 && sc > 0.5f ? sc : 0.9f;
                        }
                        for (ulong wi = 0; wi < wc; wi++)
                        {
                            long wh;
                            if (_getWord(line, wi, out wh) != 0) continue;
                            var wr = new OneOcrWordResult();
                            IntPtr wt, wb;
                            if (_getWordContent(wh, out wt) == 0) wr.Text = PtrToUtf8(wt);
                            if (_getWordBox(wh, out wb) == 0 && wb != IntPtr.Zero)
                                wr.Box = (OneOcrBox)Marshal.PtrToStructure(wb, typeof(OneOcrBox));
                            float wcf2;
                            if (_getWordConfidence(wh, out wcf2) == 0) wr.Confidence = wcf2;
                            if (!string.IsNullOrEmpty(wr.Text)) item.Words.Add(wr);
                        }
                        if (string.IsNullOrWhiteSpace(item.Text)) continue;
                        list.Add(item);
                    }
                }
                finally
                {
                    _releaseResult(result);
                }
            }
            finally
            {
                handle.Free();
            }
            return list;
        }

        private static string PtrToUtf8(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            var len = 0;
            while (Marshal.ReadByte(p, len) != 0) len++;
            if (len == 0) return "";
            var buf = new byte[len];
            Marshal.Copy(p, buf, 0, len);
            return Encoding.UTF8.GetString(buf);
        }

        public void Dispose()
        {
            try
            {
                if (_processOptions != 0) Bind<ReleaseFn>("ReleaseOcrProcessOptions")(_processOptions);
                if (_pipeline != 0) Bind<ReleaseFn>("ReleaseOcrPipeline")(_pipeline);
                if (_initOptions != 0) Bind<ReleaseFn>("ReleaseOcrInitOptions")(_initOptions);
            }
            catch
            {
                // 释放失败不影响退出
            }
            if (_module != IntPtr.Zero)
            {
                FreeLibrary(_module);
                _module = IntPtr.Zero;
            }
        }
    }

    /// <summary>定位并准备 OneOCR 引擎文件：优先本机缓存，其次从截图工具（或照片）安装包复制。</summary>
    internal static class OneOcrLocator
    {
        private static readonly string[] Required = { "oneocr.dll", "onnxruntime.dll", "oneocr.onemodel" };

        public static string CacheDir
        {
            get
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "QuickLook", "LiveText", "oneocr");
                return root;
            }
        }

        public static string Ensure()
        {
            var cache = CacheDir;
            if (IsComplete(cache)) return cache;

            foreach (var src in Candidates())
            {
                if (!IsComplete(src)) continue;
                try
                {
                    Directory.CreateDirectory(cache);
                    foreach (var f in Required)
                        File.Copy(Path.Combine(src, f), Path.Combine(cache, f), true);
                    if (IsComplete(cache)) return cache;
                }
                catch
                {
                    // 复制失败就试下一个候选源
                }
            }
            return null;
        }

        private static bool IsComplete(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            foreach (var f in Required)
                if (!File.Exists(Path.Combine(dir, f))) return false;
            return true;
        }

        private static IEnumerable<string> Candidates()
        {
            foreach (var pkg in ScanPackages())
            {
                yield return Path.Combine(pkg, "SnippingTool");
                yield return Path.Combine(pkg, "SnippingTool", "SnippingTool.Vision.Interop");
                yield return pkg;
            }
        }

        private static IEnumerable<string> ScanPackages()
        {
            // WindowsApps 默认 ACL 下普通用户「不可枚举目录、但可按完整路径读文件」：
            // 必须先从商店注册信息拿包目录，枚举目录只作为 ACL 已放宽机器的兜底。
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pkg in RegisteredPackageDirs())
                if (seen.Add(pkg)) yield return pkg;

            var roots = new[] { @"C:\Program Files\WindowsApps" };
            foreach (var root in roots)
            {
                string[] dirs;
                try { dirs = Directory.GetDirectories(root, "Microsoft.ScreenSketch_*"); }
                catch { continue; }
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (var i = dirs.Length - 1; i >= 0; i--)
                    if (seen.Add(dirs[i])) yield return dirs[i];
            }
        }

        /// <summary>Windows.Management.Deployment 查当前用户已注册的截图工具包目录（项目已引用 SDK Contracts 投影）。</summary>
        private static IEnumerable<string> RegisteredPackageDirs()
        {
            var found = new List<string>();
            try
            {
                var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
                var pm = new Windows.Management.Deployment.PackageManager();
                foreach (var p in pm.FindPackagesForUser(sid))
                {
                    try
                    {
                        if (!string.Equals(p.Id.Name, "Microsoft.ScreenSketch", StringComparison.OrdinalIgnoreCase))
                            continue;
                        var loc = p.InstalledLocation != null ? p.InstalledLocation.Path : null;
                        if (!string.IsNullOrEmpty(loc)) found.Add(loc);
                    }
                    catch { }
                }
                // 多版本并存时优先新包（目录名含版本号，倒序近似按版本）
                found.Sort((a, b) => string.CompareOrdinal(b, a));
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[LiveText] PackageManager 枚举包失败: " + ex.Message);
            }
            return found;
        }
    }
}

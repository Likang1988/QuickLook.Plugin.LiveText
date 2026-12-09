using System;
using System.Diagnostics;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>OCR 引擎创建：默认 OneOCR（截图工具内置），不可用时回退 Windows OCR。</summary>
    internal static class OcrEngineFactory
    {
        public static IOcrEngine Create(LiveTextSettings settings)
        {
            var pref = (settings?.OcrEngine ?? "oneocr").Trim().ToLowerInvariant();
            if (pref != "winocr")
            {
                try
                {
                    return new OneOcrEngine();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[LiveText] OneOCR 引擎不可用，回退 Windows OCR: " + ex.Message);
                }
            }
            return new WindowsOcrEngine();
        }
    }

    /// <summary>引擎显示名：徽标要区分 OneOCR / WinOCR（回退来源）。</summary>
    internal static class OcrEngineLabel
    {
        public static string Of(IOcrEngine engine)
        {
            if (engine is OneOcrEngine) return "OneOCR";
            if (engine is WindowsOcrEngine) return "WinOCR";
            return engine?.EngineName ?? "OCR";
        }

        /// <summary>OcrRecognitionResult.EngineName（"Snipping Tool OCR" / "Windows OCR"）→ 短名。</summary>
        public static string ByName(string name)
        {
            if (string.Equals(name, "Snipping Tool OCR", StringComparison.OrdinalIgnoreCase)) return "OneOCR";
            if (string.Equals(name, "Windows OCR", StringComparison.OrdinalIgnoreCase)) return "WinOCR";
            return string.IsNullOrEmpty(name) ? "OCR" : name;
        }
    }
}

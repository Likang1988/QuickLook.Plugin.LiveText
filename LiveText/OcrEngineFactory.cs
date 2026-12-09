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
}

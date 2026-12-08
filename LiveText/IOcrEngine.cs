using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>
    /// OCR 引擎接口。约定：返回的 TextRegion 一律处于「输入位图的像素坐标系」，
    /// 显示坐标映射由调用方负责；引擎内部的分块/放大/反色等过程量通过
    /// OcrRecognitionResult 回传，便于上层缓存与状态展示。
    /// </summary>
    public interface IOcrEngine
    {
        Task<OcrRecognitionResult> RecognizeDetailedAsync(BitmapSource image, OcrOptions options,
            CancellationToken cancellationToken = default);

        /// <summary>兼容旧调用：只要区域列表。language 传 "auto" 走自动语言策略。</summary>
        Task<List<TextRegion>> RecognizeTextAsync(BitmapSource image, string language = "auto",
            CancellationToken cancellationToken = default);

        bool IsAvailable { get; }
        Task<bool> IsAvailableAsync();
        List<string> SupportedLanguages { get; }
        string EngineName { get; }
    }
}

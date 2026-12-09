using QuickLook.Common.Helpers;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>
    /// 实况文本设置。v0.6 扩充 OCR 相关项：语言策略、质量档位、预处理开关、诊断输出。
    /// 既有键语义不变，只调整了 MaxImageSize / MinConfidence 的默认值。
    /// </summary>
    public class LiveTextSettings
    {
        private const string NS = "QuickLook.Plugin.ImageViewer.LiveText";

        public bool IsEnabled
        {
            get => SettingHelper.Get("LiveTextEnabled", false, NS);
            set => SettingHelper.Set("LiveTextEnabled", value, NS);
        }

        /// <summary>首选识别语言；保留兼容，实际读取走 OcrLanguages。</summary>
        public string PreferredLanguage
        {
            get => SettingHelper.Get("LiveTextLanguage", "auto", NS);
            set => SettingHelper.Set("LiveTextLanguage", value, NS);
        }

        /// <summary>"auto"，或逗号分隔的语言优先级，例如 "zh-Hans,en"。</summary>
        public string OcrLanguages
        {
            get => SettingHelper.Get("LiveTextOcrLanguages", PreferredLanguage ?? "auto", NS);
            set => SettingHelper.Set("LiveTextOcrLanguages", value, NS);
        }

        /// <summary>0=Fast 1=Balanced 2=Best。</summary>
        public int OcrQualityLevel
        {
            get => SettingHelper.Get("LiveTextOcrQuality", 1, NS);
            set => SettingHelper.Set("LiveTextOcrQuality", value, NS);
        }

        /// <summary>auto 策略下是否让 CJK 与拉丁识别器投票合并（中英混排）。</summary>
        public bool OcrMultilingual
        {
            get => SettingHelper.Get("LiveTextOcrMultilingual", true, NS);
            set => SettingHelper.Set("LiveTextOcrMultilingual", value, NS);
        }

        public bool OcrContrastStretch
        {
            get => SettingHelper.Get("LiveTextOcrContrast", true, NS);
            set => SettingHelper.Set("LiveTextOcrContrast", value, NS);
        }

        public bool OcrAutoInvert
        {
            get => SettingHelper.Get("LiveTextOcrAutoInvert", true, NS);
            set => SettingHelper.Set("LiveTextOcrAutoInvert", value, NS);
        }

        /// <summary>OTSU 二值化，默认关；用于扫描件与严重低对比。</summary>
        public bool OcrBinarize
        {
            get => SettingHelper.Get("LiveTextOcrBinarize", false, NS);
            set => SettingHelper.Set("LiveTextOcrBinarize", value, NS);
        }

        public bool OcrTiling
        {
            get => SettingHelper.Get("LiveTextOcrTiling", true, NS);
            set => SettingHelper.Set("LiveTextOcrTiling", value, NS);
        }

        /// <summary>识别引擎：oneocr（截图工具内置，默认）| winocr（Windows.Media.Ocr 兜底）。</summary>
        public string OcrEngine
        {
            get => SettingHelper.Get("LiveTextOcrEngine", "oneocr", NS);
            set => SettingHelper.Set("LiveTextOcrEngine", value, NS);
        }

        /// <summary>打开图片即自动识别文字，无需点实况文本按钮（类微信/照片体验）。</summary>
        public bool AutoLiveText
        {
            get => SettingHelper.Get("LiveTextAuto", true, NS);
            set => SettingHelper.Set("LiveTextAuto", value, NS);
        }

        /// <summary>识别后压暗图片背景（默认关闭：微信/照片式体验不改变画面）。</summary>
        public bool DimTextBackground
        {
            get => SettingHelper.Get("LiveTextDim", false, NS);
            set => SettingHelper.Set("LiveTextDim", value, NS);
        }

        /// <summary>多路预处理取并集：灰度主路 + OTSU 二值化 + 反色，召回小字与低对比。</summary>
        public bool OcrMultiPass
        {
            get => SettingHelper.Get("LiveTextOcrMultiPass", true, NS);
            set => SettingHelper.Set("LiveTextOcrMultiPass", value, NS);
        }

        /// <summary>把识别摘要写进调试输出并显示到状态条。</summary>
        public bool OcrVerbose
        {
            get => SettingHelper.Get("LiveTextOcrVerbose", true, NS);
            set => SettingHelper.Set("LiveTextOcrVerbose", value, NS);
        }

        /// <summary>目标字高（像素），低于它允许 Fant 放大后重识别。</summary>
        public int MinTextHeightPx
        {
            get => SettingHelper.Get("LiveTextMinTextHeight", 24, NS);
            set => SettingHelper.Set("LiveTextMinTextHeight", value, NS);
        }

        public bool AutoDetectText
        {
            get => SettingHelper.Get("LiveTextAutoDetect", false, NS);
            set => SettingHelper.Set("LiveTextAutoDetect", value, NS);
        }

        public bool ShowTextBounds
        {
            get => SettingHelper.Get("LiveTextShowBounds", true, NS);
            set => SettingHelper.Set("LiveTextShowBounds", value, NS);
        }

        public double BoundsOpacity
        {
            get => SettingHelper.Get("LiveTextBoundsOpacity", 0.3, NS);
            set => SettingHelper.Set("LiveTextBoundsOpacity", value, NS);
        }

        public uint SelectionColor
        {
            get => SettingHelper.Get("LiveTextSelectionColor", 0x500078D4u, NS);
            set => SettingHelper.Set("LiveTextSelectionColor", value, NS);
        }

        public uint BoundsColor
        {
            get => SettingHelper.Get("LiveTextBoundsColor", 0x80ADD8E6u, NS);
            set => SettingHelper.Set("LiveTextBoundsColor", value, NS);
        }

        public double MinConfidence
        {
            get => SettingHelper.Get("LiveTextMinConfidence", 0.45, NS);
            set => SettingHelper.Set("LiveTextMinConfidence", value, NS);
        }

        public bool EnableHotkeys
        {
            get => SettingHelper.Get("LiveTextEnableHotkeys", true, NS);
            set => SettingHelper.Set("LiveTextEnableHotkeys", value, NS);
        }

        /// <summary>送识别前的长边上限。v0.6 起真正生效（v0.5 里这行是死的），默认抬到 2600。</summary>
        public int MaxImageSize
        {
            get => SettingHelper.Get("LiveTextMaxImageSize", 2600, NS);
            set => SettingHelper.Set("LiveTextMaxImageSize", value, NS);
        }

        /// <summary>结果缓存。v0.6 起真正生效（v0.5 里同样是死设置）。</summary>
        public bool EnableCache
        {
            get => SettingHelper.Get("LiveTextEnableCache", true, NS);
            set => SettingHelper.Set("LiveTextEnableCache", value, NS);
        }

        public void ResetToDefaults()
        {
            IsEnabled = false;
            PreferredLanguage = "auto";
            OcrLanguages = "auto";
            OcrQualityLevel = 1;
            OcrMultilingual = true;
            OcrContrastStretch = true;
            OcrAutoInvert = true;
            OcrBinarize = false;
            OcrTiling = true;
            OcrMultiPass = true;
            OcrEngine = "oneocr";
            AutoLiveText = true;
            DimTextBackground = false;
            OcrVerbose = true;
            MinTextHeightPx = 24;
            AutoDetectText = false;
            ShowTextBounds = true;
            BoundsOpacity = 0.3;
            SelectionColor = 0x500078D4u;
            BoundsColor = 0x80ADD8E6u;
            MinConfidence = 0.45;
            EnableHotkeys = true;
            MaxImageSize = 2600;
            EnableCache = true;
        }
    }
}

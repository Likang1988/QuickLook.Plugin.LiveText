using System;
using System.Collections.Generic;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>
    /// 识别质量档位：Fast 整图一次；Balanced 允许字高不足时二次放大；
    /// Best 在 Balanced 之上强开分块与多语言投票。
    /// </summary>
    public enum OcrQuality
    {
        Fast = 0,
        Balanced = 1,
        Best = 2
    }

    /// <summary>一次识别请求的参数。默认值即 LiveTextSettings 的出厂口径。</summary>
    public class OcrOptions
    {
        /// <summary>语言优先级；["auto"] 表示按系统 UI 文化 → zh-Hans → en 顺序挑。</summary>
        public List<string> Languages = new List<string> { "auto" };

        public OcrQuality Quality = OcrQuality.Balanced;

        /// <summary>送识别前的长边上限，超过只降采样（Fant），不放大。</summary>
        public int MaxImageSize = 2600;

        /// <summary>目标字高（像素）。低于它视为小字，允许放大。</summary>
        public int MinTextHeightPx = 24;

        /// <summary>放大倍率上限。</summary>
        public double MaxUpscale = 3.0;

        /// <summary>放大后的总像素上限，超出则自动压低倍率。</summary>
        public long MaxUpscaledPixels = 8000000L;

        public bool PercentileStretch = true;
        public bool AutoInvert = true;
        public bool Binarize;
        public bool MultilingualVoting = true;
        public bool TwoPassScale = true;
        public bool Tiling = true;
        public bool MultiPass = true;
        public bool Verbose = true;

        /// <summary>从用户设置构造；语言为空或 auto 时走自动策略。</summary>
        public static OcrOptions FromSettings(LiveTextSettings s)
        {
            var o = new OcrOptions();
            if (s == null) return o;

            switch (s.OcrQualityLevel)
            {
                case 0: o.Quality = OcrQuality.Fast; break;
                case 2: o.Quality = OcrQuality.Best; break;
                default: o.Quality = OcrQuality.Balanced; break;
            }
            o.MaxImageSize = Math.Max(600, s.MaxImageSize);
            o.MinTextHeightPx = Math.Max(10, s.MinTextHeightPx);
            o.PercentileStretch = s.OcrContrastStretch;
            o.AutoInvert = s.OcrAutoInvert;
            o.Binarize = s.OcrBinarize;
            o.Tiling = s.OcrTiling;
            o.MultiPass = s.OcrMultiPass;
            o.Verbose = s.OcrVerbose;

            var lang = (s.OcrLanguages ?? "").Trim();
            if (lang.Length > 0 && !lang.StartsWith("auto", StringComparison.OrdinalIgnoreCase))
                o.Languages = new List<string>(lang.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries));

            o.MultilingualVoting = s.OcrMultilingual && o.Quality >= OcrQuality.Balanced;
            o.TwoPassScale = o.Quality >= OcrQuality.Balanced;
            if (o.Quality == OcrQuality.Best) o.Tiling = true;
            return o;
        }

        /// <summary>参与缓存键的指纹：任何影响结果的开关都必须进这里。</summary>
        public string Fingerprint(string resolvedLanguages)
        {
            var flags = (PercentileStretch ? 1 : 0) | (AutoInvert ? 2 : 0) | (Binarize ? 4 : 0) |
                        (Tiling ? 8 : 0) | (TwoPassScale ? 16 : 0) | (MultilingualVoting ? 32 : 0) | (MultiPass ? 64 : 0);
            return string.Format("{0}|{1}|{2}|{3}|{4}|{5}", resolvedLanguages, (int)Quality, MaxImageSize,
                MinTextHeightPx, flags, MaxUpscale.ToString("0.##"));
        }
    }

    /// <summary>
    /// 一次识别的完整回包。Regions 一律处于「输入位图的像素坐标系」，
    /// 显示坐标映射由调用方负责（见 ImagePanel.MapRegionsToOverlay）。
    /// </summary>
    public class OcrRecognitionResult
    {
        public List<TextRegion> Regions = new List<TextRegion>();
        public string EngineName = string.Empty;

        /// <summary>实际使用的语言标签，多语言投票时以 + 连接。</summary>
        public string LanguagesUsed = string.Empty;

        /// <summary>输入位图像素尺寸，Regions 以此为准。</summary>
        public int InputWidth;
        public int InputHeight;

        /// <summary>相对输入位图实际放大的倍率。</summary>
        public double Upscale = 1.0;

        public int Tiles = 1;
        public bool Inverted;
        public bool Binarized;
        public int Passes = 1;
        public long ElapsedMs;
        public string Notes = string.Empty;

        public bool IsEmpty
        {
            get { return Regions == null || Regions.Count == 0; }
        }

        /// <summary>给 overlay 状态条的一行摘要。</summary>
        public string StatusText
        {
            get
            {
                var n = Regions == null ? 0 : Regions.Count;
                var s = Loc.F("识别到 {0} 处 · {1} · {2} · {3}x", "Recognized {0} regions · {1} · {2} · {3}x", n, OcrEngineLabel.ByName(EngineName),
                    string.IsNullOrEmpty(LanguagesUsed) ? "-" : LanguagesUsed, Upscale.ToString("0.#"));
                if (Tiles > 1) s += Loc.F(" · {0} 块", " · {0} tiles", Tiles);
                if (Passes > 1) s += Loc.F(" · {0}路", " · {0} passes", Passes);
                if (Inverted) s += Loc.Get(" · 反色", " · inverted");
                if (Binarized) s += Loc.Get(" · 二值化", " · binarized");
                s += string.Format(" · {0} ms", ElapsedMs);
                return s;
            }
        }
    }
}

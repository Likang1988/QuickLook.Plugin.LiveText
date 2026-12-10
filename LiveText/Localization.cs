using System;
using System.Globalization;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>
    /// 极简双语层：所有用户可见文案写成 Loc.Get("中文", "English")。
    ///
    /// 为什么不用宿主 QuickLook.Common.TranslationHelper：它的 Translations.config
    /// 以 QuickLook.Common.dll 所在目录（宿主根）为根拼路径，第三方插件装在
    /// UserData\QuickLook.Plugin\QuickLook.Plugin.LiveText\ 下时取不到文件。
    /// 语言判定口径与宿主保持一致：按 UI 语言 CultureInfo.CurrentUICulture。
    ///
    /// 调试/演示可用环境变量 QUICKLOOK_LIVETEXT_LANG=zh|en 强制语言。
    /// </summary>
    internal static class Loc
    {
        /// <summary>当前是否走英文文案。</summary>
        public static readonly bool English;

        static Loc()
        {
            var lang = Override() ?? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            English = !string.Equals(lang, "zh", StringComparison.OrdinalIgnoreCase);
        }

        private static string Override()
        {
            try
            {
                var v = Environment.GetEnvironmentVariable("QUICKLOOK_LIVETEXT_LANG");
                if (string.IsNullOrWhiteSpace(v)) return null;
                v = v.Trim().ToLowerInvariant();
                if (v.StartsWith("zh")) return "zh";
                if (v.StartsWith("en")) return "en";
            }
            catch
            {
                // 环境变量读不到就按系统 UI 语言
            }
            return null;
        }

        /// <summary>按当前语言取文案。</summary>
        public static string Get(string zh, string en)
        {
            return English ? en : zh;
        }

        /// <summary>带格式化参数的文案（占位符两套保持一致）。</summary>
        public static string F(string zh, string en, params object[] args)
        {
            return string.Format(English ? en : zh, args);
        }
    }
}

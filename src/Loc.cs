using System;
using System.Globalization;

namespace AtsHelper
{
    public static class Loc
    {
        public static string CurrentLang = DetectSystemDefault();

        public static bool IsEn
        {
            get { return string.Equals(CurrentLang, "en", StringComparison.OrdinalIgnoreCase); }
        }

        public static string DetectSystemDefault()
        {
            try
            {
                string name = CultureInfo.CurrentUICulture.Name;
                if (!string.IsNullOrEmpty(name) && name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                    return "zh";
                return "en";
            }
            catch
            {
                return "zh";
            }
        }

        public static string Normalize(string lang)
        {
            if (string.IsNullOrEmpty(lang)) return DetectSystemDefault();
            if (lang.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase)) return "en";
            if (lang.Trim().StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "zh";
            return DetectSystemDefault();
        }

        public static void Init(string savedLang)
        {
            CurrentLang = Normalize(savedLang);
        }

        public static string Pick(string zh, string en)
        {
            if (IsEn)
                return !string.IsNullOrEmpty(en) ? en : (zh ?? "");
            return !string.IsNullOrEmpty(zh) ? zh : (en ?? "");
        }
    }
}

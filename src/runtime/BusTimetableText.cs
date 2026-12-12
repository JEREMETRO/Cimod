using System;
using System.Globalization;

namespace CIM2.Bus
{
    internal static class TimetableText
    {
        internal static bool? TestEnglish;
        private static readonly string[] ChineseGroups = { "周一至周四", "周五", "周六", "周日" };
        private static readonly string[] EnglishGroups = { "Mon–Thu", "Fri", "Sat", "Sun" };

        internal static bool English
        {
            get
            {
                if (TestEnglish.HasValue) return TestEnglish.Value;
                string locale = Locale.GetCurrentLocaleCode();
                return !String.IsNullOrEmpty(locale) && locale.StartsWith("en", StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static string Local(string chinese, string english)
        {
            return English ? english : chinese;
        }

        internal static string Group(int index)
        {
            return (English ? EnglishGroups : ChineseGroups)[index];
        }

        internal static string Trips(int count)
        {
            return count.ToString(CultureInfo.InvariantCulture) + Local(" 班", count == 1 ? " trip" : " trips");
        }

        internal static string OperationError(string message)
        {
            if (!English || String.IsNullOrEmpty(message)) return message;
            if (message.StartsWith("读取模板列表", StringComparison.Ordinal)) return "Could not load presets.";
            if (message.StartsWith("读取模板", StringComparison.Ordinal) ||
                message.StartsWith("未找到时刻表模板目录", StringComparison.Ordinal)) return "Could not load the preset.";
            if (message.Contains("CSV") || message.StartsWith("模板必须", StringComparison.Ordinal))
                return "Invalid preset file.";
            if (message.StartsWith("保存模板失败", StringComparison.Ordinal)) return "Preset not saved.";
            if (message.StartsWith("来源线路", StringComparison.Ordinal)) return "Source timetable unavailable.";
            if (message.StartsWith("该默认时刻表", StringComparison.Ordinal)) return "Preset unavailable.";
            if (message.StartsWith("无法转换", StringComparison.Ordinal)) return "Timetable conversion failed.";
            if (message.StartsWith("接续后的时段", StringComparison.Ordinal)) return "Cannot join periods";
            foreach (char character in message)
                if (character >= '\u3400' && character <= '\u9fff') return "Operation could not be completed.";
            return message;
        }

        internal static string PresetKey(string label)
        {
            return label == "Balanced" ? "均衡" : label == "High demand" ? "大客流" : label;
        }
    }
}

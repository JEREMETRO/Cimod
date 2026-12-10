using System;
using System.Globalization;
using System.Threading;

public static partial class CIM2HiDpiV1
{
    internal static void LocaleSelectCulture(Thread thread, CultureInfo candidate, out CultureInfo provider)
    {
        provider = null;
        if (candidate != null && candidate.GetType() == typeof(CultureInfo) && !candidate.IsNeutralCulture)
        {
            provider = candidate;
            return;
        }
        thread.CurrentCulture = candidate;
    }

    internal static string LocaleFormatOne(string format, object first, CultureInfo provider)
    {
        return provider == null ? String.Format(format, first)
                                : String.Format(provider, format, new object[] { first });
    }

    internal static string LocaleFormatTwo(string format, object first, object second, CultureInfo provider)
    {
        if (provider != null && provider.GetType() == typeof(CultureInfo) &&
            format == "{0}:{1:00}" && first is int && second is int)
        {
            int minute = (int)second;
            if (minute >= 0 && minute < 60)
                return String.Concat(((int)first).ToString(provider), ":", minute.ToString("D2", provider));
        }
        return provider == null ? String.Format(format, first, second)
                                : String.Format(provider, format, new object[] { first, second });
    }

    internal static void LocaleRestoreCulture(Thread thread, CultureInfo old, CultureInfo provider)
    {
        if (provider == null) thread.CurrentCulture = old;
    }

    // Only the exact templates at the three native StopData call sites.
    internal static string StopFormatOne(string format, object number)
    {
        if (!(number is int))
            return String.Format(format, number);
        string prefix = StopOnePrefix(format);
        if (prefix == null)
            return String.Format(format, number);
        CultureInfo culture = Thread.CurrentThread.CurrentCulture;
        if (culture.GetType() != typeof(CultureInfo) || culture.IsNeutralCulture)
            return String.Format(format, number);
        return String.Concat(prefix, ((int)number).ToString(null, culture));
    }

    internal static string StopFormatTwo(string format, object number, object name)
    {
        if (!(number is int) || !(name is string))
            return String.Format(format, number, name);
        string prefix = StopTwoPrefix(format);
        if (prefix == null)
            return String.Format(format, number, name);
        CultureInfo culture = Thread.CurrentThread.CurrentCulture;
        if (culture.GetType() != typeof(CultureInfo) || culture.IsNeutralCulture)
            return String.Format(format, number, name);
        string delimiter = format == "Haltestelle {0} \u2013 {1}" ||
                           format == "Zwischenstation {0} \u2013 {1}" ||
                           format == "Zast\u00e1vka {0} \u2013 {1}" ||
                           format == "Bod trasy {0} \u2013 {1}" ? " \u2013 " : " - ";
        return String.Concat(prefix, ((int)number).ToString(null, culture), delimiter, (string)name);
    }

    private static string StopOnePrefix(string format)
    {
        if (format == "Stop {0}") return "Stop ";
        if (format == "Waypoint {0}") return "Waypoint ";
        if (format == "Haltestelle {0}") return "Haltestelle ";
        if (format == "Zwischenstation {0}") return "Zwischenstation ";
        if (format == "Bod trasy {0}") return "Bod trasy ";
        if (format == "Przystanek {0}") return "Przystanek ";
        if (format == "Punkt kierunkowy {0}") return "Punkt kierunkowy ";
        if (format == "\u8f66\u7ad9 {0}") return "\u8f66\u7ad9 ";
        if (format == "\u8def\u5f84\u70b9 {0}") return "\u8def\u5f84\u70b9 ";
        if (format == "Passengers waiting: {0}") return "Passengers waiting: ";
        if (format == "Wartende Fahrg\u00e4ste: {0}") return "Wartende Fahrg\u00e4ste: ";
        if (format == "\u010cekaj\u00edc\u00ed cestuj\u00edc\u00ed: {0}") return "\u010cekaj\u00edc\u00ed cestuj\u00edc\u00ed: ";
        if (format == "Oczekuj\u0105cy pasa\u017cerowie: {0}") return "Oczekuj\u0105cy pasa\u017cerowie: ";
        if (format == "\u4e58\u5ba2\u7b49\u5f85\u4e2d: {0}") return "\u4e58\u5ba2\u7b49\u5f85\u4e2d: ";
        return null;
    }

    private static string StopTwoPrefix(string format)
    {
        if (format == "Stop {0} - {1}") return "Stop ";
        if (format == "Waypoint {0} - {1}") return "Waypoint ";
        if (format == "Haltestelle {0} \u2013 {1}") return "Haltestelle ";
        if (format == "Zwischenstation {0} \u2013 {1}") return "Zwischenstation ";
        if (format == "Zast\u00e1vka {0} \u2013 {1}") return "Zast\u00e1vka ";
        if (format == "Bod trasy {0} \u2013 {1}") return "Bod trasy ";
        if (format == "Przystanek {0} - {1}") return "Przystanek ";
        if (format == "Punkt kierunkowy {0} - {1}") return "Punkt kierunkowy ";
        if (format == "\u8f66\u7ad9 {0} - {1}") return "\u8f66\u7ad9 ";
        if (format == "\u8def\u5f84\u70b9 {0} - {1}") return "\u8def\u5f84\u70b9 ";
        return null;
    }
}

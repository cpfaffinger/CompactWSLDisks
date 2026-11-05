using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CompactWSLDisks.Util;

/// <summary>
/// Minimal JSON serializer for the report output. Supports dictionaries (ordered),
/// lists, strings, numbers, booleans, DateTime and null. No external dependencies.
/// </summary>
internal static class JsonWriter
{
    public static string Serialize(object? value, bool indented = true)
    {
        var sb = new StringBuilder();
        Write(sb, value, indented, 0);
        return sb.ToString();
    }

    /// <summary>Convenience: an insertion-ordered dictionary for building report objects.</summary>
    public static Dictionary<string, object?> Obj() => new Dictionary<string, object?>();

    private static void Write(StringBuilder sb, object? value, bool indented, int depth)
    {
        switch (value)
        {
            case null:
                sb.Append("null");
                break;
            case string s:
                WriteString(sb, s);
                break;
            case bool b:
                sb.Append(b ? "true" : "false");
                break;
            case DateTime dt:
                WriteString(sb, dt.ToString("o", CultureInfo.InvariantCulture));
                break;
            case TimeSpan ts:
                sb.Append(ts.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture));
                break;
            case Enum e:
                WriteString(sb, e.ToString());
                break;
            case double d:
                sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture));
                break;
            case float f:
                sb.Append(((double)f).ToString("R", CultureInfo.InvariantCulture));
                break;
            case decimal m:
                sb.Append(m.ToString(CultureInfo.InvariantCulture));
                break;
            case int or long or short or byte or uint or ulong or ushort or sbyte:
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
            case IDictionary dict:
                WriteObject(sb, dict, indented, depth);
                break;
            case IEnumerable list:
                WriteArray(sb, list, indented, depth);
                break;
            default:
                WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
                break;
        }
    }

    private static void WriteObject(StringBuilder sb, IDictionary dict, bool indented, int depth)
    {
        sb.Append('{');
        bool first = true;
        foreach (DictionaryEntry entry in dict)
        {
            if (!first)
            {
                sb.Append(',');
            }

            first = false;
            NewLine(sb, indented, depth + 1);
            WriteString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty);
            sb.Append(indented ? ": " : ":");
            Write(sb, entry.Value, indented, depth + 1);
        }

        if (!first)
        {
            NewLine(sb, indented, depth);
        }

        sb.Append('}');
    }

    private static void WriteArray(StringBuilder sb, IEnumerable list, bool indented, int depth)
    {
        sb.Append('[');
        bool first = true;
        foreach (object? item in list)
        {
            if (!first)
            {
                sb.Append(',');
            }

            first = false;
            NewLine(sb, indented, depth + 1);
            Write(sb, item, indented, depth + 1);
        }

        if (!first)
        {
            NewLine(sb, indented, depth);
        }

        sb.Append(']');
    }

    private static void NewLine(StringBuilder sb, bool indented, int depth)
    {
        if (!indented)
        {
            return;
        }

        sb.AppendLine();
        sb.Append(' ', depth * 2);
    }

    private static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                case '\b':
                    sb.Append("\\b");
                    break;
                case '\f':
                    sb.Append("\\f");
                    break;
                default:
                    if (c < 0x20)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
    }
}

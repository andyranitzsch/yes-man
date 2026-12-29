using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

namespace ClaudeGate
{
    /// <summary>Shared JSON helpers. JavaScriptSerializer keeps this build free of NuGet dependencies.</summary>
    internal static class JsonUtil
    {
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();

        public static object Parse(string json)
        {
            return Serializer.DeserializeObject(json);
        }

        public static T Deserialize<T>(string json)
        {
            return Serializer.Deserialize<T>(json);
        }

        public static string ToCompact(object value)
        {
            return Serializer.Serialize(value);
        }

        public static string ToPretty(object value)
        {
            var sb = new StringBuilder();
            WritePretty(sb, value, 0);
            sb.Append('\n');
            return sb.ToString();
        }

        private static void WritePretty(StringBuilder sb, object value, int depth)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }

            if (value is string)
            {
                sb.Append(Serializer.Serialize(value));
                return;
            }

            if (value is bool)
            {
                sb.Append(((bool)value) ? "true" : "false");
                return;
            }

            if (value is IDictionary<string, object>)
            {
                var dict = (IDictionary<string, object>)value;
                if (dict.Count == 0)
                {
                    sb.Append("{}");
                    return;
                }
                sb.Append("{\n");
                int i = 0;
                foreach (var pair in dict)
                {
                    if (i++ > 0) sb.Append(",\n");
                    Indent(sb, depth + 1);
                    sb.Append(Serializer.Serialize(pair.Key));
                    sb.Append(": ");
                    WritePretty(sb, pair.Value, depth + 1);
                }
                sb.Append('\n');
                Indent(sb, depth);
                sb.Append('}');
                return;
            }

            if (value is IDictionary)
            {
                var dict = (IDictionary)value;
                if (dict.Count == 0)
                {
                    sb.Append("{}");
                    return;
                }
                sb.Append("{\n");
                int i = 0;
                foreach (DictionaryEntry entry in dict)
                {
                    if (i++ > 0) sb.Append(",\n");
                    Indent(sb, depth + 1);
                    sb.Append(Serializer.Serialize(Convert.ToString(entry.Key, CultureInfo.InvariantCulture)));
                    sb.Append(": ");
                    WritePretty(sb, entry.Value, depth + 1);
                }
                sb.Append('\n');
                Indent(sb, depth);
                sb.Append('}');
                return;
            }

            if (value is IEnumerable)
            {
                var items = (IEnumerable)value;
                bool any = false;
                var local = new StringBuilder();
                foreach (var item in items)
                {
                    if (any) local.Append(",\n");
                    any = true;
                    Indent(local, depth + 1);
                    WritePretty(local, item, depth + 1);
                }
                if (!any)
                {
                    sb.Append("[]");
                    return;
                }
                sb.Append("[\n");
                sb.Append(local);
                sb.Append('\n');
                Indent(sb, depth);
                sb.Append(']');
                return;
            }

            if (value is IFormattable)
            {
                sb.Append(((IFormattable)value).ToString(null, CultureInfo.InvariantCulture));
                return;
            }

            sb.Append(Serializer.Serialize(value));
        }

        private static void Indent(StringBuilder sb, int depth)
        {
            sb.Append(' ', depth * 2);
        }
    }
}

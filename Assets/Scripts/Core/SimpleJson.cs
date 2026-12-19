using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GlobalFire.Core
{
    /// <summary>
    /// 极简只读 JSON 解析器，仅用于 counters.json 这类嵌套对象。
    /// 不处理数组/转义之外的复杂结构，够用即可。
    /// </summary>
    public static class SimpleJson
    {
        public static Dictionary<string, object> ParseObject(string json)
        {
            var i = 0;
            var result = ParseObj(json, ref i);
            return result;
        }

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        static Dictionary<string, object> ParseObj(string s, ref int i)
        {
            var dict = new Dictionary<string, object>();
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '{') i++;
            while (i < s.Length)
            {
                SkipWs(s, ref i);
                if (i >= s.Length) break;
                if (s[i] == '}') { i++; break; }
                if (s[i] == ',') { i++; continue; }

                var key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ':') i++;
                SkipWs(s, ref i);

                object val;
                if (s[i] == '{') val = ParseObj(s, ref i);
                else if (s[i] == '"') val = ParseString(s, ref i);
                else val = ParseNumber(s, ref i);

                dict[key] = val;
            }
            return dict;
        }

        static string ParseString(string s, ref int i)
        {
            SkipWs(s, ref i);
            if (s[i] != '"') throw new FormatException($"期望字符串，位置 {i}");
            i++;
            var sb = new StringBuilder();
            while (i < s.Length && s[i] != '"')
            {
                if (s[i] == '\\') { i++; if (i < s.Length) sb.Append(s[i]); }
                else sb.Append(s[i]);
                i++;
            }
            i++; // closing quote
            return sb.ToString();
        }

        static object ParseNumber(string s, ref int i)
        {
            var start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' ||
                                    s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
            var text = s.Substring(start, i - start);
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                return d;
            return text;
        }
    }
}

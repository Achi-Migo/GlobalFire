using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace GlobalFire.Core
{
    /// <summary>
    /// Minimal static localization service loading flat key-value JSON tables
    /// from Resources/Loc/{lang}. Safe in headless EditMode and without Unity resources.
    /// </summary>
    public static class Loc
    {
        public const string DefaultLanguage = "zh-CN";

        static readonly object LockObj = new();
        static readonly Dictionary<string, string> Table = new(StringComparer.Ordinal);
        static Func<string, string> _loader;

        public static string CurrentLanguage { get; private set; } = DefaultLanguage;
        public static bool IsInitialized { get; private set; }

        /// <summary>Initialize localization with optional language code and custom JSON loader.</summary>
        public static void Init(string lang = null, Func<string, string> loader = null)
        {
            lock (LockObj)
            {
                _loader = loader ?? DefaultLoader;
                IsInitialized = true;
                SetLanguageInternal(string.IsNullOrEmpty(lang) ? DefaultLanguage : lang);
            }
        }

        /// <summary>Switch active language and reload its string table. Returns true if loaded.</summary>
        public static bool SetLanguage(string lang)
        {
            lock (LockObj)
            {
                _loader ??= DefaultLoader;
                IsInitialized = true;
                return SetLanguageInternal(string.IsNullOrEmpty(lang) ? DefaultLanguage : lang);
            }
        }

        /// <summary>Get localized string for key, formatting args safely; falls back to key if missing.</summary>
        public static string Get(string key, params object[] args)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;

            string template;
            lock (LockObj)
            {
                if (!IsInitialized)
                {
                    _loader ??= DefaultLoader;
                    IsInitialized = true;
                    SetLanguageInternal(CurrentLanguage);
                }
                template = Table.TryGetValue(key, out var val) ? val : key;
            }
            return SafeFormat(template, args);
        }

        /// <summary>Get localized string for key, or fall back to explicit fallback text if key is missing.</summary>
        public static string GetOr(string key, string fallback, params object[] args)
        {
            string template;
            lock (LockObj)
            {
                if (!IsInitialized)
                {
                    _loader ??= DefaultLoader;
                    IsInitialized = true;
                    SetLanguageInternal(CurrentLanguage);
                }
                if (!string.IsNullOrEmpty(key) && Table.TryGetValue(key, out var val))
                    template = val;
                else
                    template = fallback ?? key ?? string.Empty;
            }
            return SafeFormat(template, args);
        }

        public static bool HasKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            lock (LockObj)
            {
                if (!IsInitialized)
                {
                    _loader ??= DefaultLoader;
                    IsInitialized = true;
                    SetLanguageInternal(CurrentLanguage);
                }
                return Table.ContainsKey(key);
            }
        }

        public static IReadOnlyCollection<string> GetKeys()
        {
            lock (LockObj)
            {
                if (!IsInitialized)
                {
                    _loader ??= DefaultLoader;
                    IsInitialized = true;
                    SetLanguageInternal(CurrentLanguage);
                }
                return new List<string>(Table.Keys);
            }
        }

        /// <summary>Reset cached state for deterministic unit tests.</summary>
        public static void ResetForTest(Func<string, string> loader = null)
        {
            lock (LockObj)
            {
                Table.Clear();
                CurrentLanguage = DefaultLanguage;
                IsInitialized = false;
                _loader = loader;
            }
        }

        static bool SetLanguageInternal(string lang)
        {
            CurrentLanguage = lang;
            Table.Clear();
            string raw = null;
            try
            {
                raw = _loader?.Invoke(lang);
            }
            catch
            {
                raw = null;
            }

            if (string.IsNullOrWhiteSpace(raw))
                return false;

            try
            {
                ParseFlatStringObject(raw, Table);
                return Table.Count > 0;
            }
            catch
            {
                Table.Clear();
                return false;
            }
        }

        static string DefaultLoader(string lang)
        {
            try
            {
                var ta = Resources.Load<TextAsset>("Loc/" + lang);
                if (ta != null) return ta.text;
            }
            catch
            {
                // Ignore when running outside Unity Resources context.
            }

            try
            {
                var diskPath = Path.Combine("Assets", "Resources", "Loc", lang + ".json");
                if (File.Exists(diskPath))
                    return File.ReadAllText(diskPath, Encoding.UTF8);
            }
            catch
            {
                // Ignore file access errors and fall back cleanly.
            }

            return null;
        }

        static string SafeFormat(string template, object[] args)
        {
            if (args == null || args.Length == 0) return template;
            try
            {
                return string.Format(CultureInfo.InvariantCulture, template, args);
            }
            catch (FormatException)
            {
                return template;
            }
        }

        internal static void ParseFlatStringObject(string json, Dictionary<string, string> dest)
        {
            int i = 0;
            SkipWs(json, ref i);
            if (i >= json.Length || json[i] != '{')
                throw new FormatException("Expected JSON object");
            i++;

            while (i < json.Length)
            {
                SkipWs(json, ref i);
                if (i >= json.Length) break;
                if (json[i] == '}') { i++; break; }
                if (json[i] == ',') { i++; continue; }

                string key = ReadString(json, ref i);
                SkipWs(json, ref i);
                if (i >= json.Length || json[i] != ':')
                    throw new FormatException($"Expected ':' at {i}");
                i++;
                SkipWs(json, ref i);
                string val = ReadString(json, ref i);
                dest[key] = val;
            }
        }

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        static string ReadString(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"')
                throw new FormatException($"Expected string at {i}");
            i++;
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                if (i >= s.Length) break;
                char esc = s[i++];
                switch (esc)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 <= s.Length &&
                            ushort.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                        {
                            sb.Append((char)code);
                            i += 4;
                        }
                        break;
                    default:
                        sb.Append(esc);
                        break;
                }
            }
            throw new FormatException("Unterminated string literal");
        }
    }
}

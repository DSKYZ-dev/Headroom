using System;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace Headroom
{
    /// <summary>A small fluent dictionary used for outbound JSON objects.</summary>
    internal sealed class JObj : Dictionary<string, object>
    {
        public JObj Set(string key, object value)
        {
            this[key] = value;
            return this;
        }
    }

    internal sealed class ApiException : Exception
    {
        public string Code { get; private set; }
        public ApiException(string code, string message) : base(message) { Code = code; }
    }

    internal static class JsonUtil
    {
        private static JavaScriptSerializer NewSerializer()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            s.RecursionLimit = 100;
            return s;
        }

        public static string Serialize(object value)
        {
            return NewSerializer().Serialize(value);
        }

        public static Dictionary<string, object> DeserializeDict(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, object> d = NewSerializer().Deserialize<Dictionary<string, object>>(json);
            if (d == null) return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            return new Dictionary<string, object>(d, StringComparer.OrdinalIgnoreCase);
        }

        public static T Deserialize<T>(string json)
        {
            return NewSerializer().Deserialize<T>(json);
        }

        public static string Str(Dictionary<string, object> d, string key, string fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            return Convert.ToString(v);
        }

        public static bool Bool(Dictionary<string, object> d, string key, bool fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            if (v is bool) return (bool)v;
            bool b;
            if (bool.TryParse(Convert.ToString(v), out b)) return b;
            return fallback;
        }

        public static int Int(Dictionary<string, object> d, string key, int fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToInt32(v); } catch { return fallback; }
        }

        public static long Long(Dictionary<string, object> d, string key, long fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToInt64(v); } catch { return fallback; }
        }

        public static double Double(Dictionary<string, object> d, string key, double fallback)
        {
            if (d == null) return fallback;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToDouble(v); } catch { return fallback; }
        }

        public static List<string> StringList(Dictionary<string, object> d, string key)
        {
            List<string> list = new List<string>();
            if (d == null) return list;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return list;
            IEnumerable seq = v as IEnumerable;
            if (seq == null || v is string) return list;
            foreach (object o in seq)
            {
                if (o != null) list.Add(Convert.ToString(o));
            }
            return list;
        }

        public static Dictionary<string, object> Dict(object value)
        {
            Dictionary<string, object> d = value as Dictionary<string, object>;
            if (d == null) return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            return new Dictionary<string, object>(d, StringComparer.OrdinalIgnoreCase);
        }
    }
}

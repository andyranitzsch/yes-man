using System.Web.Script.Serialization;

namespace ClaudeGate
{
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
    }
}


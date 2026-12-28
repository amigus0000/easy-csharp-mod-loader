using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using UnityEngine.Events;

namespace EasyModLoader
{
    // Json.NET makes objects of whatever type it is told to, also "a stream on this file". Here it only gets types that the
    // mod could have made itself.
    public static partial class Guard
    {
        private sealed class CarefulResolver : IContractResolver
        {
            private readonly IContractResolver inner;
            private readonly Sandbox box;
            public CarefulResolver(IContractResolver inner, Sandbox box) { this.inner = inner; this.box = box; }

            public JsonContract ResolveContract(Type type)
            {
                Type plain = Nullable.GetUnderlyingType(type) ?? type;
                while (plain.IsArray) plain = plain.GetElementType();
                if (typeof(UnityEventBase).IsAssignableFrom(plain)) throw box.Refuse("code", "read a " + plain.FullName + " from JSON");
                TypeOf(plain, box);
                return inner.ResolveContract(type);
            }
        }

        /// <summary>Texts can name the type they want to become, together with the library it is in.</summary>
        private sealed class CarefulBinder : DefaultSerializationBinder
        {
            private readonly ISerializationBinder inner;
            private readonly Sandbox box;
            public CarefulBinder(ISerializationBinder inner, Sandbox box) { this.inner = inner; this.box = box; }
            public override Type BindToType(string assembly, string type)
            {
                CodeName(assembly, box);
                CodeName(type, box);
                if (inner != null) return inner.BindToType(assembly, type);
                // The names of the mod's own libraries change with their content, and a saved file may be older.
                return box.Assemblies.Select(a => a.GetType(type)).FirstOrDefault(t => t != null) ?? base.BindToType(assembly, type);
            }
            public override void BindToName(Type type, out string assembly, out string name)
            {
                if (inner != null) { inner.BindToName(type, out assembly, out name); return; }
                base.BindToName(type, out assembly, out name);
                assembly = assembly == null ? null : Loading.PlainName(assembly);
                name = name == null ? null : Loading.PlainName(name);
            }
        }

        private static JsonSerializerSettings Careful(JsonSerializerSettings given, Sandbox box)
        {
            JsonSerializerSettings usual = JsonConvert.DefaultSettings?.Invoke() ?? new JsonSerializerSettings(), from = given ?? usual;
            var settings = new JsonSerializerSettings
            {
                CheckAdditionalContent = from.CheckAdditionalContent, ConstructorHandling = from.ConstructorHandling, Context = from.Context, Culture = from.Culture,
                DateFormatHandling = from.DateFormatHandling, DateFormatString = from.DateFormatString, DateParseHandling = from.DateParseHandling,
                DateTimeZoneHandling = from.DateTimeZoneHandling, DefaultValueHandling = from.DefaultValueHandling, Error = from.Error,
                FloatFormatHandling = from.FloatFormatHandling, FloatParseHandling = from.FloatParseHandling, Formatting = from.Formatting,
                MaxDepth = from.MaxDepth, MetadataPropertyHandling = from.MetadataPropertyHandling, MissingMemberHandling = from.MissingMemberHandling,
                NullValueHandling = from.NullValueHandling, ObjectCreationHandling = from.ObjectCreationHandling,
                PreserveReferencesHandling = from.PreserveReferencesHandling, ReferenceLoopHandling = from.ReferenceLoopHandling,
                StringEscapeHandling = from.StringEscapeHandling, TypeNameHandling = from.TypeNameHandling
            };
            foreach (JsonConverter converter in from.Converters) settings.Converters.Add(converter);
            if (given != null) foreach (JsonConverter converter in usual.Converters.Where(c => settings.Converters.All(s => s.GetType() != c.GetType()))) settings.Converters.Add(converter);
            settings.SerializationBinder = new CarefulBinder(given?.SerializationBinder, box);
            settings.ContractResolver = new CarefulResolver(usual.ContractResolver ?? new DefaultContractResolver(), box);
            return settings;
        }

        public static object JsonDeserialize(string text, Sandbox box) => JsonConvert.DeserializeObject(text, Careful(null as JsonSerializerSettings, box));
        public static object JsonDeserialize(string text, JsonSerializerSettings settings, Sandbox box) => JsonConvert.DeserializeObject(text, Careful(settings, box));
        public static object JsonDeserialize(string text, Type type, Sandbox box) => JsonConvert.DeserializeObject(text, type, Careful(null as JsonSerializerSettings, box));
        public static object JsonDeserialize(string text, Type type, JsonSerializerSettings settings, Sandbox box) => JsonConvert.DeserializeObject(text, type, Careful(settings, box));
        public static object JsonDeserialize(string text, Type type, JsonConverter[] converters, Sandbox box) => JsonConvert.DeserializeObject(text, type, With(converters, box));
        public static T JsonDeserialize<T>(string text, Sandbox box) => JsonConvert.DeserializeObject<T>(text, Careful(null as JsonSerializerSettings, box));
        public static T JsonDeserialize<T>(string text, JsonSerializerSettings settings, Sandbox box) => JsonConvert.DeserializeObject<T>(text, Careful(settings, box));
        public static T JsonDeserialize<T>(string text, JsonConverter[] converters, Sandbox box) => JsonConvert.DeserializeObject<T>(text, With(converters, box));
        public static T JsonDeserializeLike<T>(string text, T like, Sandbox box) => JsonDeserialize<T>(text, box);
        public static T JsonDeserializeLike<T>(string text, T like, JsonSerializerSettings settings, Sandbox box) => JsonDeserialize<T>(text, settings, box);
        public static void JsonPopulate(string text, object target, Sandbox box) => JsonConvert.PopulateObject(text, Target(target, box), Careful(null as JsonSerializerSettings, box));
        public static void JsonPopulate(string text, object target, JsonSerializerSettings settings, Sandbox box) => JsonConvert.PopulateObject(text, Target(target, box), Careful(settings, box));

        private static JsonSerializerSettings With(IEnumerable<JsonConverter> converters, Sandbox box)
        {
            JsonSerializerSettings settings = Careful(null as JsonSerializerSettings, box);
            foreach (JsonConverter converter in converters ?? new JsonConverter[0]) settings.Converters.Insert(0, converter);
            return settings;
        }

        public static T JsonToObject<T>(JToken token, Sandbox box) => token.ToObject<T>(Careful(null as JsonSerializer, box));
        public static object JsonToObject(JToken token, Type type, Sandbox box) => token.ToObject(type, Careful(null as JsonSerializer, box));
        public static T JsonToObject<T>(JToken token, JsonSerializer serializer, Sandbox box) => token.ToObject<T>(Careful(serializer, box));
        public static object JsonToObject(JToken token, Type type, JsonSerializer serializer, Sandbox box) => token.ToObject(type, Careful(serializer, box));

        // A mod gets hold of a serializer inside of its own converters. If it was the game that has started it, it is not a careful one.
        private static JsonSerializer Careful(JsonSerializer given, Sandbox box) => given?.ContractResolver is CarefulResolver ? given : JsonSerializer.Create(Careful(null as JsonSerializerSettings, box));

        public static object ReadJson(JsonSerializer serializer, JsonReader reader, Sandbox box) => Careful(serializer, box).Deserialize(reader);
        public static T ReadJson<T>(JsonSerializer serializer, JsonReader reader, Sandbox box) => Careful(serializer, box).Deserialize<T>(reader);
        public static object ReadJson(JsonSerializer serializer, JsonReader reader, Type type, Sandbox box) => Careful(serializer, box).Deserialize(reader, type);
        public static object ReadJson(JsonSerializer serializer, TextReader reader, Type type, Sandbox box) => Careful(serializer, box).Deserialize(reader, type);
        public static void FillJson(JsonSerializer serializer, JsonReader reader, object target, Sandbox box) => Careful(serializer, box).Populate(reader, Target(target, box));
        public static void FillJson(JsonSerializer serializer, TextReader reader, object target, Sandbox box) => Careful(serializer, box).Populate(reader, Target(target, box));
    }
}

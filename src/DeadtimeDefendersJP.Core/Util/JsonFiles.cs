using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;

namespace DeadtimeDefendersJP.Core
{
    /// <summary>
    /// JSON の読み書き。.NET Framework 標準の DataContractJsonSerializer を使う
    /// （外部ライブラリを同梱せずに済ませるため）。
    /// </summary>
    public static class JsonFiles
    {
        /// <summary>
        /// JSON 文字列を指定の型として読む。型に無い項目は無視される。
        /// JSON として不正な場合は、壊れ方によらず <see cref="SerializationException"/>。
        /// </summary>
        public static T? Deserialize<T>(string json)
            where T : class
        {
            // 先頭に BOM が付いているファイルがあるため取り除く。
            string text = json.Length > 0 && json[0] == '\uFEFF' ? json.Substring(1) : json;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            using (MemoryStream stream = new MemoryStream(bytes))
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(T));
                try
                {
                    return serializer.ReadObject(stream) as T;
                }
                catch (Exception ex) when (!(ex is SerializationException) && !(ex is OutOfMemoryException))
                {
                    // .NET Framework の JSON 読み取りは、壊れた入力の一部（例: 「{ "a": 1 } ] }」）に対して
                    // SerializationException ではなく IndexOutOfRangeException などを投げることがある。
                    // 呼び出し側が「JSON として不正」とまとめて扱えるよう、原因を添えて SerializationException に包む
                    // （包まないと、ランチャーの設定ファイルが壊れているだけで、起動時の検出ごと異常終了してしまう）。
                    throw new SerializationException("JSON として読み取れません: " + ex.Message, ex);
                }
            }
        }

        /// <summary>オブジェクトを、人が読める字下げ付きの JSON 文字列にする。</summary>
        public static string Serialize<T>(T value)
            where T : class
        {
            using (MemoryStream stream = new MemoryStream())
            {
                using (XmlDictionaryWriter writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, false, true))
                {
                    DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(T));
                    serializer.WriteObject(writer, value);
                    writer.Flush();
                }

                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
    }
}

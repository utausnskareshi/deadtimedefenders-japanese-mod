using System;
using System.IO;
using System.Reflection;
using DeadtimeDefendersJP.Core;
using DeadtimeDefendersJP.Core.Patching;

namespace DeadtimeDefendersJP.PatcherApp
{
    /// <summary>
    /// exe に埋め込んだ同梱データ（BepInEx の公式 zip と、日本語化プラグイン一式の zip）の読み出し。
    /// </summary>
    internal static class AppPayload
    {
        private const string LoaderZipResource = "DeadtimeDefendersJP.Payload.bepinex.zip";
        private const string PluginZipResource = "DeadtimeDefendersJP.Payload.plugin.zip";

        /// <summary>このツールのバージョン（例: 1.0.0）。</summary>
        public static string PatcherVersion
        {
            get
            {
                Assembly assembly = typeof(AppPayload).Assembly;
                AssemblyInformationalVersionAttribute? informational =
                    (AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(assembly, typeof(AssemblyInformationalVersionAttribute));
                return informational != null && !string.IsNullOrEmpty(informational.InformationalVersion)
                    ? informational.InformationalVersion
                    : assembly.GetName().Version.ToString(3);
            }
        }

        /// <summary>
        /// 同梱データを読み込み、ビルド時に exe に埋め込んだ SHA-256 と照合する。
        /// BepInEx の zip の値は、ビルド時に公式リリースの SHA-256 と照合済みのもの。日本語化プラグインの zip の値は、ビルド時に計算したもの。
        /// ダウンロード中の破損など、exe の中の同梱データが壊れたことに気づくための照合で、exe ごと作り直された場合は検出できない
        /// （.NET Framework の zip の読み取りは CRC を確かめないため、照合しないと壊れた内容をそのままゲームフォルダに書いてしまう）。
        /// </summary>
        public static Payload Load()
        {
            byte[] loaderZip = ReadResource(LoaderZipResource);
            byte[] pluginZip = ReadResource(PluginZipResource);

            if (!HashMatches(loaderZip, ReadMetadata("BepInExZipSha256")))
            {
                throw new PatchException(
                    "同梱の BepInEx が公式リリースと一致しません。ツールのファイルが壊れているか、書き換えられた可能性があります。"
                    + "配布ページからダウンロードし直してください。");
            }

            if (!HashMatches(pluginZip, ReadMetadata("PluginZipSha256")))
            {
                throw new PatchException(
                    "同梱の日本語化プラグインのデータが、ビルドしたときの内容と一致しません。ツールのファイルが壊れているか、書き換えられた可能性があります。"
                    + "配布ページからダウンロードし直してください。");
            }

            return PayloadBuilder.Build(loaderZip, pluginZip, ReadMetadata("BepInExVersion"), PatcherVersion);
        }

        /// <summary>データの SHA-256 が、期待する値（16 進数。大文字小文字は問わない）と一致するか。</summary>
        private static bool HashMatches(byte[] data, string expectedSha256)
        {
            return string.Equals(Hashing.Sha256Hex(data), expectedSha256, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>exe に埋め込んだリソースをバイト列として読む。見つからなければ <see cref="PatchException"/>。</summary>
        private static byte[] ReadResource(string name)
        {
            using (Stream? stream = typeof(AppPayload).Assembly.GetManifestResourceStream(name))
            {
                if (stream == null)
                {
                    throw new PatchException("同梱データ '" + name + "' が見つかりません。ツールのファイルが壊れている可能性があります。");
                }

                using (MemoryStream buffer = new MemoryStream())
                {
                    stream.CopyTo(buffer);
                    return buffer.ToArray();
                }
            }
        }

        /// <summary>ビルド時に埋め込んだ値（AssemblyMetadata）を読む。</summary>
        private static string ReadMetadata(string key)
        {
            foreach (Attribute attribute in Attribute.GetCustomAttributes(typeof(AppPayload).Assembly, typeof(AssemblyMetadataAttribute)))
            {
                AssemblyMetadataAttribute metadata = (AssemblyMetadataAttribute)attribute;
                if (metadata.Key == key && !string.IsNullOrEmpty(metadata.Value))
                {
                    return metadata.Value;
                }
            }

            throw new PatchException("ビルド情報 '" + key + "' が見つかりません。ツールのビルドに問題があります。");
        }
    }
}

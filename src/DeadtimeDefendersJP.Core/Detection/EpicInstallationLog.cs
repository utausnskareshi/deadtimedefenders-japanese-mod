using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace DeadtimeDefendersJP.Core.Detection
{
    /// <summary>
    /// 新しい Epic Games Launcher（2026 年に公開された版。データフォルダは %LOCALAPPDATA%\com.epicgames.eglv2）の
    /// インストール情報（installations.jsonl）のうち、1 つのインストールの最新の記録。不変。
    /// 旧ランチャーの Manifests\*.item に当たるもの。
    /// </summary>
    public sealed class EpicInstallationRecord
    {
        /// <summary>記録の値から作る。</summary>
        /// <param name="installationId">インストールの ID（PC のインストールごとに異なる値）。</param>
        /// <param name="installDirectory">インストール先のフォルダ（記録に無ければ null）。</param>
        /// <param name="artifactId">アプリ名（記録に無ければ null）。</param>
        /// <param name="isIncomplete">インストール・更新・削除の途中か。</param>
        public EpicInstallationRecord(string installationId, string? installDirectory, string? artifactId, bool isIncomplete)
        {
            InstallationId = installationId;
            InstallDirectory = installDirectory;
            ArtifactId = artifactId;
            IsIncomplete = isIncomplete;
        }

        /// <summary>インストールの ID（PC のインストールごとに異なる値。ゲームフォルダの .egstore 内のファイル名にも使われる）。</summary>
        public string InstallationId { get; }

        /// <summary>インストール先のフォルダ（記録に無ければ null）。</summary>
        public string? InstallDirectory { get; }

        /// <summary>アプリ名（旧ランチャーの AppName に当たり、ストアの商品ごとに固定。Deadtime Defenders は「23cbdd44de914e9caec216acefc51f9b」）。</summary>
        public string? ArtifactId { get; }

        /// <summary>インストール・更新・削除の途中か（"complete": false の記録）。</summary>
        public bool IsIncomplete { get; }
    }

    /// <summary>
    /// installations.jsonl を読んだ結果。不変。
    /// </summary>
    public sealed class EpicInstallationLogContent
    {
        /// <summary>読んだ結果から作る（一覧は複製して保持する）。</summary>
        /// <param name="records">いまインストールされているもの（削除されていないもの）の最新の記録。</param>
        /// <param name="unreadableLineCount">JSON のオブジェクトとして読めなかった行の数。</param>
        /// <param name="headerVersion">見出し行の形式の版（見出しが無い、または版を数値として読めない場合は null）。</param>
        public EpicInstallationLogContent(IEnumerable<EpicInstallationRecord> records, int unreadableLineCount, int? headerVersion = null)
        {
            Records = new List<EpicInstallationRecord>(records).AsReadOnly();
            UnreadableLineCount = unreadableLineCount;
            HeaderVersion = headerVersion;
        }

        /// <summary>いまインストールされているもの（削除されていないもの）の最新の記録。記録があった行の順に並ぶ。</summary>
        public IList<EpicInstallationRecord> Records { get; }

        /// <summary>
        /// JSON のオブジェクトとして読めなかったため飛ばした行の数。
        /// ランチャーの書き込みの途中で切れた最後の行や、形式が変わった行がこれに当たる。
        /// </summary>
        public int UnreadableLineCount { get; }

        /// <summary>
        /// 見出し行（1 行目）に書かれた形式の版。見出しが無い、または版を数値として読めない場合は null。
        /// <see cref="EpicInstallationLog.KnownVersion"/> と違う場合は、形式が変わって正しく読めていない可能性がある。
        /// </summary>
        public int? HeaderVersion { get; }
    }

    /// <summary>
    /// 新しい Epic Games Launcher のインストール情報（installations.jsonl）を読む。副作用のない関数だけを置く。
    /// </summary>
    /// <remarks>
    /// 形式は公開されていないため、実機（2026-12 時点、ランチャーの版 0.129.0）の内容に合わせて読む。
    /// ・1 行に 1 つの JSON を追記していく形式（JSON Lines。UTF-8、改行は LF）
    /// ・1 行目は見出し（{"version":1,"writtenAt":…,"entries":…}。installationId が無い）
    /// ・以降はインストール 1 件ごとの記録で、同じ installationId の記録は後の行ほど新しい
    /// ・"deleted": true の行は、その installationId の削除（アンインストール）
    /// ・"complete": false はインストール・更新・削除の途中（終わると "complete": true の行か、削除の行が追記される）
    /// </remarks>
    public static class EpicInstallationLog
    {
        /// <summary>インストール情報のファイル名（新しいランチャーのデータフォルダの直下にある）。</summary>
        public const string FileName = "installations.jsonl";

        /// <summary>このツールが実機で確かめた形式の版（見出し行の "version"）。</summary>
        public const int KnownVersion = 1;

        /// <summary>
        /// 内容から、いまインストールされているもの（削除されていないもの）の最新の記録を返す。
        /// 見出し・空の行・installationId の無い行は記録ではないので飛ばす。
        /// JSON のオブジェクトとして読めない行も飛ばし、その数を結果に含める
        /// （1 行が読めないだけで、ほかの行にある Deadtime Defenders の検出まで止めないため。例外にはしない）。
        /// </summary>
        /// <param name="text">installations.jsonl の内容（改行は LF・CRLF のどちらでもよい）。</param>
        public static EpicInstallationLogContent Parse(string text)
        {
            // installationId ごとの最新の記録と、その記録があった行の番号（返す順序に使う）
            Dictionary<string, KeyValuePair<int, EpicInstallationRecord>> latest =
                new Dictionary<string, KeyValuePair<int, EpicInstallationRecord>>(StringComparer.OrdinalIgnoreCase);
            int unreadableLineCount = 0;
            int? headerVersion = null;
            bool isFirstLine = true;

            string[] lines = text.Split('\n');
            for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                // 改行が CRLF の場合の CR や、前後の空白を除く。
                // ファイルの先頭に BOM が付いている場合は、それも除く（string.Trim は BOM を空白として扱わない）
                string line = lines[lineIndex].Trim();
                if (line.Length > 0 && line[0] == '\uFEFF')
                {
                    line = line.Substring(1).TrimStart();
                }

                if (line.Length == 0)
                {
                    continue;
                }

                bool isHeaderCandidate = isFirstLine;
                isFirstLine = false;

                LogLine? entry = ParseLine(line);
                if (entry == null)
                {
                    unreadableLineCount++;
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.InstallationId))
                {
                    // 見出し行など、インストールの記録ではない行。
                    // 1 行目の見出しからは形式の版だけを読む（形式が変わったことに気づけるようにするため）
                    if (isHeaderCandidate)
                    {
                        headerVersion = ParseHeaderVersion(line);
                    }

                    continue;
                }

                string id = entry.InstallationId!;
                if (entry.Deleted == true)
                {
                    // 削除（アンインストール）の記録。同じ ID で入れ直すと、後の行に新しい記録が追記される
                    latest.Remove(id);
                    continue;
                }

                // 途中とみなすのは「"complete": false」と明記された場合だけ（明記が無ければ完了とする）
                EpicInstallationRecord record = new EpicInstallationRecord(id, entry.Dir, entry.ArtifactId, entry.Complete == false);
                latest[id] = new KeyValuePair<int, EpicInstallationRecord>(lineIndex, record);
            }

            List<KeyValuePair<int, EpicInstallationRecord>> ordered = new List<KeyValuePair<int, EpicInstallationRecord>>(latest.Values);
            ordered.Sort((left, right) => left.Key.CompareTo(right.Key));
            return new EpicInstallationLogContent(ordered.ConvertAll(pair => pair.Value), unreadableLineCount, headerVersion);
        }

        /// <summary>
        /// 見出し行から形式の版（"version"）を読む。版が無い、または数値として読めない場合は null。
        /// 記録の行の "version" はゲームの版（文字列）なので、見出し専用の型で読む（記録の行の読み取りには影響させない）。
        /// </summary>
        private static int? ParseHeaderVersion(string line)
        {
            try
            {
                LogHeader? header = JsonFiles.Deserialize<LogHeader>(line);
                return header == null ? null : header.Version;
            }
            catch (SerializationException)
            {
                // 版が数値でないなど。版が分からないことは null として呼び出し元に伝わる
                return null;
            }
        }

        /// <summary>
        /// 1 行を JSON のオブジェクトとして読む。読めない場合（壊れた行、オブジェクトでない行、項目の型が違う行）は null。
        /// </summary>
        private static LogLine? ParseLine(string line)
        {
            // オブジェクト（「{」で始まる行）だけを読む。.NET Framework の JSON 読み取りは、配列（「[1,2]」など）を
            // 項目の無いオブジェクトとして例外なしに読んでしまうため、先に形で見分ける
            if (line.Length == 0 || line[0] != '{')
            {
                return null;
            }

            try
            {
                return JsonFiles.Deserialize<LogLine>(line);
            }
            catch (SerializationException)
            {
                // 読めなかったことは、呼び出し元が行の数として利用者に伝える
                return null;
            }
        }

        /// <summary>installations.jsonl の見出し行（1 行目）。形式の版だけを読む。</summary>
        [DataContract]
        private sealed class LogHeader
        {
            [DataMember(Name = "version")]
            public int? Version { get; set; }
        }

        /// <summary>installations.jsonl の 1 行。検出に使う項目だけを読む（ほかの項目は無視される）。</summary>
        [DataContract]
        private sealed class LogLine
        {
            [DataMember(Name = "installationId")]
            public string? InstallationId { get; set; }

            [DataMember(Name = "deleted")]
            public bool? Deleted { get; set; }

            [DataMember(Name = "complete")]
            public bool? Complete { get; set; }

            [DataMember(Name = "dir")]
            public string? Dir { get; set; }

            [DataMember(Name = "artifactId")]
            public string? ArtifactId { get; set; }
        }
    }
}

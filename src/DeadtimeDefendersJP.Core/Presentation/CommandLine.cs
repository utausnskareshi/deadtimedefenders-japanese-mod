using System;
using System.Collections.Generic;
using System.Text;

namespace DeadtimeDefendersJP.Core.Presentation
{
    /// <summary>コマンドラインで指定できる操作。</summary>
    public enum CommandKind
    {
        /// <summary>使い方を表示する。</summary>
        Help,

        /// <summary>検出結果と状態を表示する。</summary>
        Status,

        /// <summary>日本語化する。</summary>
        Apply,

        /// <summary>元に戻す。</summary>
        Restore,

        /// <summary>修復する（要修復のとき）、または更新する（古い版のツールで日本語化していたとき）。</summary>
        Repair,
    }

    /// <summary>解釈したコマンドライン。不変。</summary>
    public sealed class Command
    {
        /// <summary>操作の種類と対象の版から作る。</summary>
        public Command(CommandKind kind, IEnumerable<StoreEdition> targets)
        {
            Kind = kind;
            Targets = new List<StoreEdition>(targets).AsReadOnly();
        }

        /// <summary>操作の種類。</summary>
        public CommandKind Kind { get; }

        /// <summary>対象の版（Apply / Restore / Repair のとき）。</summary>
        public IList<StoreEdition> Targets { get; }
    }

    /// <summary>
    /// コマンドライン引数の解釈（純粋関数）。
    /// 引数なしで起動した場合は画面を表示するので、ここは引数があるときだけ使う。
    /// </summary>
    public static class CommandLine
    {
        /// <summary>
        /// 対応しているすべての版。対象を省略したときはこれらすべてが対象になる。
        /// 現在は Epic Games版だけだが、将来ほかのストアの版に対応したときはここに加える。
        /// </summary>
        public static readonly IList<StoreEdition> AllEditions = Array.AsReadOnly(new[] { StoreEdition.Epic });

        /// <summary>使い方の説明。</summary>
        public const string Usage =
            "使い方:\r\n" +
            "  DeadtimeDefendersJP-Patcher.exe              画面を表示します\r\n" +
            "  DeadtimeDefendersJP-Patcher.exe --status     検出したゲームと現在の状態を表示します\r\n" +
            "  DeadtimeDefendersJP-Patcher.exe --apply      日本語化します\r\n" +
            "  DeadtimeDefendersJP-Patcher.exe --restore    元に戻します\r\n" +
            "  DeadtimeDefendersJP-Patcher.exe --repair     修復します（古い版で日本語化していた場合は更新します）\r\n" +
            "  DeadtimeDefendersJP-Patcher.exe --help       この説明を表示します\r\n" +
            "\r\n" +
            "--apply / --restore / --repair のあとには対象の版（epic）を指定できます（省略時は epic）。\r\n" +
            "\r\n" +
            "終了コード: 0=成功  1=ゲームが見つからない  2=失敗  3=ゲームが起動中  5=権限不足  64=引数の誤り\r\n" +
            "\r\n" +
            "このツールは画面のあるアプリなので、コマンド プロンプトや PowerShell で直接実行すると、終了を待たずに次の入力に戻ります\r\n" +
            "（バッチファイルの中では終了を待ちます）。終了を待って終了コードを受け取るには、次のように実行してください。\r\n" +
            "  コマンド プロンプト: start \"\" /wait DeadtimeDefendersJP-Patcher.exe --apply （終了コードは %ERRORLEVEL%）\r\n" +
            "  PowerShell: (Start-Process .\\DeadtimeDefendersJP-Patcher.exe -ArgumentList '--apply' -Wait -PassThru -NoNewWindow).ExitCode";

        /// <summary>
        /// 管理者として起動し直すときに、検出済みのゲームのフォルダを渡すための内部用の引数（使い方には載せない）。
        /// 画面から起動し直すときだけ使い、コマンドラインの操作としては扱わない（<see cref="ParseElevatedRoot"/>）。
        /// </summary>
        public const string ElevatedRootOption = "--elevated-root";

        /// <summary>
        /// 引数を解釈する。誤りがある場合は null を返し、<paramref name="error"/> に理由を入れる。
        /// </summary>
        public static Command? Parse(string[] args, out string error)
        {
            error = string.Empty;
            if (args.Length == 0)
            {
                error = "操作が指定されていません。";
                return null;
            }

            string verb = args[0].ToLowerInvariant();
            switch (verb)
            {
                case "--help":
                case "-h":
                case "/?":
                    return new Command(CommandKind.Help, new StoreEdition[0]);

                case "--status":
                    if (args.Length != 1)
                    {
                        error = "--status に余分な引数があります。";
                        return null;
                    }

                    return new Command(CommandKind.Status, new StoreEdition[0]);

                case "--apply":
                case "--restore":
                case "--repair":
                    if (args.Length > 2)
                    {
                        error = verb + " に余分な引数があります。対象の版は 1 つだけ指定できます。";
                        return null;
                    }

                    IList<StoreEdition>? targets = args.Length == 1 ? AllEditions : ParseTargets(args[1]);
                    if (targets == null)
                    {
                        error = "対象 '" + args[1] + "' は指定できません。epic を指定するか、省略してください。";
                        return null;
                    }

                    return new Command(KindOf(verb), targets);

                default:
                    // 空の引数（"" のように引用符だけを渡した場合）は、何が不明なのか分かるように別の文にする
                    error = args[0].Trim().Length == 0 ? "空の引数は指定できません。" : "不明な引数です: " + args[0];
                    return null;
            }
        }

        /// <summary>
        /// 管理者として起動し直した画面かを調べる（<see cref="ElevatedRootOption"/> とフォルダの 2 つだけの引数か）。
        /// そうなら引き継いだゲームのフォルダを、そうでなければ null を返す（純粋関数）。
        /// </summary>
        public static string? ParseElevatedRoot(string[] args)
        {
            return args.Length == 2
                && string.Equals(args[0], ElevatedRootOption, StringComparison.OrdinalIgnoreCase)
                && args[1].Trim().Length > 0
                ? args[1]
                : null;
        }

        /// <summary>
        /// 管理者として起動し直すときの引数の文字列を作る（純粋関数）。
        /// <see cref="ParseElevatedRoot"/> で、渡したフォルダがそのまま取り出せる形にする。
        /// </summary>
        public static string FormatElevatedRoot(string gameRoot)
        {
            return ElevatedRootOption + " " + QuoteArgument(gameRoot);
        }

        /// <summary>
        /// 1 つの引数を、Windows の標準の解釈（CommandLineToArgvW と同じ規則）で元に戻せるよう引用符で囲む（純粋関数）。
        /// 「"」の直前の「\」は打ち消しの記号として扱われるため、末尾や「"」の前に続く「\」は二重にする
        /// （例: ドライブ直下の「D:\」をそのまま囲むと「"D:\"」の「\"」が引用符の打ち消しになり、正しく渡らない）。
        /// </summary>
        public static string QuoteArgument(string value)
        {
            StringBuilder result = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char c in value)
            {
                if (c == '\\')
                {
                    // 後に「"」が来るかどうかで書き方が変わるため、続く「\」の数だけ数えておく
                    backslashes++;
                    continue;
                }

                if (c == '"')
                {
                    // 「\」を二重にし、「"」自体も打ち消して文字として渡す（Windows のパスには「"」は使えないが、規則どおりに扱う）
                    result.Append('\\', backslashes * 2 + 1);
                    result.Append('"');
                }
                else
                {
                    result.Append('\\', backslashes);
                    result.Append(c);
                }

                backslashes = 0;
            }

            // 閉じる引用符の直前の「\」も二重にする
            result.Append('\\', backslashes * 2);
            result.Append('"');
            return result.ToString();
        }

        /// <summary>操作の引数（--apply など）を操作の種類にする。</summary>
        private static CommandKind KindOf(string verb)
        {
            switch (verb)
            {
                case "--apply": return CommandKind.Apply;
                case "--restore": return CommandKind.Restore;
                default: return CommandKind.Repair;
            }
        }

        /// <summary>対象の指定（epic、大文字小文字は区別しない）を版の一覧にする。不明な値なら null。</summary>
        private static IList<StoreEdition>? ParseTargets(string value)
        {
            switch (value.ToLowerInvariant())
            {
                case "epic": return new[] { StoreEdition.Epic };
                default: return null;
            }
        }
    }
}

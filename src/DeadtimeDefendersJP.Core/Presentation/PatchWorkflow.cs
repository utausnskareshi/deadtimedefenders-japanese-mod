using System;
using DeadtimeDefendersJP.Core.Patching;

namespace DeadtimeDefendersJP.Core.Presentation
{
    /// <summary>1 回の操作（日本語化・元に戻す・修復）の結果。不変。</summary>
    public sealed class WorkflowResult
    {
        /// <summary>結果を作る。外からは下のファクトリーメソッドを使う。</summary>
        private WorkflowResult(bool success, string message, bool requiresElevation, bool gameRunning)
        {
            Success = success;
            Message = message;
            RequiresElevation = requiresElevation;
            GameRunning = gameRunning;
        }

        /// <summary>成功したか。</summary>
        public bool Success { get; }

        /// <summary>利用者に見せる文（成功時は結果、失敗時は理由と対処）。</summary>
        public string Message { get; }

        /// <summary>書き込み権限が無くて失敗したか（管理者として実行し直せば成功する可能性がある）。</summary>
        public bool RequiresElevation { get; }

        /// <summary>ゲームが起動中だったため、何もしなかったか。</summary>
        public bool GameRunning { get; }

        /// <summary>成功した結果（<paramref name="message"/> は利用者に見せる結果の文）。</summary>
        public static WorkflowResult Succeeded(string message)
        {
            return new WorkflowResult(true, message, false, false);
        }

        /// <summary>想定内の失敗の結果。例外のメッセージと「管理者なら成功しうるか」を引き継ぐ。</summary>
        public static WorkflowResult Failed(PatchException ex)
        {
            return new WorkflowResult(false, ex.Message, ex.RequiresElevation, false);
        }

        /// <summary>ゲームが起動中だったため、何もしなかった結果。</summary>
        public static WorkflowResult BlockedByRunningGame(GameInstallation game)
        {
            return new WorkflowResult(
                false,
                game.DisplayName + "のゲームが起動中です。ゲームを終了してから、もう一度実行してください。",
                false,
                true);
        }
    }

    /// <summary>
    /// 画面とコマンドラインの両方から呼ばれる操作の流れ。
    /// 「ゲームが起動中なら何もしない」「想定内の失敗は文にして返す」という共通の決まりをここで守る。
    /// </summary>
    public static class PatchWorkflow
    {
        /// <summary>日本語化する。</summary>
        /// <param name="isRunning">ゲームが起動中かを返す関数（テストで差し替えられるよう引数にしている）。</param>
        public static WorkflowResult Apply(GameInstallation game, Payload payload, Func<GameInstallation, bool> isRunning, DateTime utcNow)
        {
            return Run(game, isRunning, () => StatusText.DescribeApply(game, Patcher.Apply(game, payload, utcNow)));
        }

        /// <summary>元に戻す。</summary>
        public static WorkflowResult Restore(GameInstallation game, Payload payload, Func<GameInstallation, bool> isRunning)
        {
            return Run(game, isRunning, () => StatusText.DescribeRestore(game, Patcher.Restore(game, payload)));
        }

        /// <summary>修復する（適用記録に従い、欠けた・内容が変わったこのツールのファイルだけを書き直す。設定ファイルには触れない）。</summary>
        public static WorkflowResult Repair(GameInstallation game, Payload payload, Func<GameInstallation, bool> isRunning, DateTime utcNow)
        {
            return Run(game, isRunning, () => StatusText.DescribeRepair(game, Patcher.Repair(game, payload, utcNow)));
        }

        /// <summary>
        /// 更新する（古い版のツールで適用した内容を、このツールの内容に入れ替える）。
        /// 手順は修復と同じで、内容が違うファイルだけを書き直し、使わなくなった古いファイルを消す（設定ファイルには触れない）。
        /// </summary>
        public static WorkflowResult Update(GameInstallation game, Payload payload, Func<GameInstallation, bool> isRunning, DateTime utcNow)
        {
            return Run(game, isRunning, () => StatusText.DescribeUpdate(game, Patcher.Repair(game, payload, utcNow), payload.PatcherVersion));
        }

        /// <summary>
        /// 操作の共通の流れ: ゲームが起動中なら何もせずに知らせ、そうでなければ実行して結果の文を返す。
        /// </summary>
        /// <param name="operation">実際の操作。成功時は利用者に見せる文を返し、想定内の失敗は <see cref="PatchException"/> を投げる。</param>
        private static WorkflowResult Run(GameInstallation game, Func<GameInstallation, bool> isRunning, Func<string> operation)
        {
            if (isRunning(game))
            {
                return WorkflowResult.BlockedByRunningGame(game);
            }

            try
            {
                return WorkflowResult.Succeeded(operation());
            }
            catch (PatchException ex)
            {
                // 想定内の失敗（権限不足、使用中のファイル、適用できない状態など）は、理由を文にして返す。
                // それ以外の例外はプログラムの不具合なので、握りつぶさず呼び出し元へ伝える。
                return WorkflowResult.Failed(ex);
            }
        }
    }
}

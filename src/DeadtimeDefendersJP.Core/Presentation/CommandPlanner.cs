using System;
using DeadtimeDefendersJP.Core.Patching;

namespace DeadtimeDefendersJP.Core.Presentation
{
    /// <summary>
    /// コマンドラインの終了コード（使い方の説明 <see cref="CommandLine.Usage"/> に載せている値と同じ）。
    /// 複数の版を処理したときは、値の大きい方（より深刻な方）を採る。
    /// </summary>
    public static class ExitCodes
    {
        /// <summary>成功（既に目的の状態で、何もしなかった場合を含む）。</summary>
        public const int Success = 0;

        /// <summary>ゲームが見つからない（ランチャーの処理の途中で対象外にした場合を含む）。</summary>
        public const int GameNotFound = 1;

        /// <summary>失敗（状態を確認できない場合、適用できない状態の場合を含む）。</summary>
        public const int Failed = 2;

        /// <summary>ゲームが起動中のため、何もしなかった。</summary>
        public const int GameRunning = 3;

        /// <summary>権限不足（管理者として実行し直せば成功する可能性がある）。</summary>
        public const int AccessDenied = 5;

        /// <summary>引数の誤り。</summary>
        public const int Usage = 64;

        /// <summary>1 つの版の操作結果を終了コードにする。</summary>
        public static int Of(WorkflowResult result)
        {
            if (result.Success)
            {
                return Success;
            }

            if (result.RequiresElevation)
            {
                return AccessDenied;
            }

            return result.GameRunning ? GameRunning : Failed;
        }

        /// <summary>状態の確認に失敗したときの終了コード（権限不足なら 5、それ以外は 2）。</summary>
        public static int OfFailure(PatchException failure)
        {
            return failure.RequiresElevation ? AccessDenied : Failed;
        }
    }

    /// <summary>コマンドラインで 1 つの版に対して行う操作。</summary>
    public enum PlannedOperation
    {
        /// <summary>何もしない（既に目的の状態）。</summary>
        None,

        /// <summary>日本語化する。</summary>
        Apply,

        /// <summary>元に戻す。</summary>
        Restore,

        /// <summary>修復する。</summary>
        Repair,

        /// <summary>更新する。</summary>
        Update,
    }

    /// <summary>コマンドラインで 1 つの版に対して行うこと（操作するか、何もせずに伝えるだけか）。不変。</summary>
    public sealed class CommandStep
    {
        /// <summary>操作と伝える文から作る。外からは下のファクトリーメソッドを使う。</summary>
        private CommandStep(PlannedOperation operation, string message)
        {
            Operation = operation;
            Message = message;
        }

        /// <summary>行う操作（何もしないときは <see cref="PlannedOperation.None"/>）。</summary>
        public PlannedOperation Operation { get; }

        /// <summary>何もしないときに伝える文（操作するときは空文字。結果の文は操作の側が作る）。</summary>
        public string Message { get; }

        /// <summary>操作を行う。</summary>
        public static CommandStep Run(PlannedOperation operation)
        {
            return new CommandStep(operation, string.Empty);
        }

        /// <summary>既に目的の状態なので何もせず、<paramref name="message"/> を伝える（終了コードは 0）。</summary>
        public static CommandStep Skip(string message)
        {
            return new CommandStep(PlannedOperation.None, message);
        }
    }

    /// <summary>
    /// コマンドラインの操作と現在の状態から、1 つの版に対して行うことを決める（純粋関数）。
    ///
    /// 既に目的の状態なら何もしない（何度実行しても同じ結果になるようにするため。終了コードは 0）。
    /// それ以外は操作を行い、できない状態なら操作の側（<see cref="Patcher"/>）が理由と対処を示して断る
    /// （画面と同じ判定・同じ文にするため、ここでは断らない）。
    /// </summary>
    public static class CommandPlanner
    {
        /// <summary>行うことを決める。</summary>
        /// <param name="kind">コマンドラインの操作（<see cref="CommandKind.Apply"/>・<see cref="CommandKind.Restore"/>・<see cref="CommandKind.Repair"/>）。</param>
        /// <param name="game">対象の版。</param>
        /// <param name="status">対象の版の現在の状態。</param>
        public static CommandStep Plan(CommandKind kind, GameInstallation game, PatchStatus status)
        {
            switch (kind)
            {
                case CommandKind.Apply:
                    if (status.State == PatchState.Patched)
                    {
                        return CommandStep.Skip(game.DisplayName + "は既に日本語化されています。"
                            + (status.CanUpdate ? "古い版のツールで日本語化されているため、--repair で更新できます。" : string.Empty));
                    }

                    return CommandStep.Run(PlannedOperation.Apply);

                case CommandKind.Restore:
                    if (status.State == PatchState.NotPatched)
                    {
                        return CommandStep.Skip(game.DisplayName + "は日本語化されていません（元に戻すものはありません）。");
                    }

                    return CommandStep.Run(PlannedOperation.Restore);

                case CommandKind.Repair:
                    if (status.State == PatchState.NotPatched)
                    {
                        return CommandStep.Skip(game.DisplayName + "は日本語化されていません（修復するものはありません）。日本語化するには --apply を使ってください。");
                    }

                    if (status.CanRepair)
                    {
                        return CommandStep.Run(PlannedOperation.Repair);
                    }

                    if (status.CanUpdate)
                    {
                        // 古い版のツールで日本語化していた場合（手順は修復と同じで、伝える文だけが違う）
                        return CommandStep.Run(PlannedOperation.Update);
                    }

                    if (status.State == PatchState.Patched)
                    {
                        return CommandStep.Skip(status.ManagedByNewerTool
                            ? game.DisplayName + "は、このツールより新しい版のツール"
                                + (status.NewerToolVersion.Length > 0 ? "（" + status.NewerToolVersion + "）" : string.Empty)
                                + "で日本語化されています。修復や更新が必要な場合は、その版のツールで行ってください。"
                            : game.DisplayName + "は日本語化済みで、修復や更新の必要はありません。");
                    }

                    // 要修復だが修復できない状態や、新しい形式の適用記録では、修復の処理が理由と対処を示して断る
                    return CommandStep.Run(PlannedOperation.Repair);

                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "版に対する操作ではありません（使い方の表示や状態の表示は、この判断を使いません）。");
            }
        }
    }
}

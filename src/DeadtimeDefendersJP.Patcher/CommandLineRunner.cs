using System;
using System.Collections.Generic;
using System.IO;
using DeadtimeDefendersJP.Core;
using DeadtimeDefendersJP.Core.Detection;
using DeadtimeDefendersJP.Core.Patching;
using DeadtimeDefendersJP.Core.Presentation;

namespace DeadtimeDefendersJP.PatcherApp
{
    /// <summary>
    /// コマンドラインからの実行（画面を出さない）。
    /// 自動化や動作確認のためのもので、行う処理は画面のボタンと同じ。
    /// 状態や結果の文は画面と共通なので、操作の名前（「元に戻す」など）はオプション名（--restore など）に置き換えて出力する。
    /// </summary>
    internal static class CommandLineRunner
    {
        /// <summary>
        /// 引数を解釈して実行し、終了コード（<see cref="ExitCodes"/>）を返す
        /// （0=成功、1=ゲームが見つからない、2=失敗、3=ゲームが起動中、5=権限不足、64=引数の誤り）。
        /// </summary>
        /// <param name="args">コマンドライン引数（1 つ以上）。</param>
        /// <param name="output">結果の出力先（通常はコンソール）。</param>
        /// <param name="ignoreCancelKey">日本語化などの処理中に、コンソールの Ctrl+C・Ctrl+Break を無効にするか（コンソールに接続しているとき true）。</param>
        public static int Run(string[] args, TextWriter output, bool ignoreCancelKey)
        {
            string error;
            Command? command = CommandLine.Parse(args, out error);
            if (command == null)
            {
                output.WriteLine(error);
                output.WriteLine();
                output.WriteLine(CommandLine.Usage);
                return ExitCodes.Usage;
            }

            if (command.Kind == CommandKind.Help)
            {
                output.WriteLine(CommandLine.Usage);
                return ExitCodes.Success;
            }

            Payload payload;
            try
            {
                payload = AppPayload.Load();
            }
            catch (PatchException ex)
            {
                output.WriteLine(ex.Message);
                return ExitCodes.Failed;
            }

            DetectionResult detection = GameDetector.Search(DetectionSources.FromSystem(), output.WriteLine);
            if (detection.Games.Count == 0)
            {
                // ランチャーの処理の途中で対象外にした場合は、「見つからない」と言い切らずに理由を伝える
                output.WriteLine(detection.InProgressDirectories.Count > 0
                    ? "Deadtime Defenders（Epic Games版）は、Epic Games Launcher でのインストール・更新・削除のいずれかが終わっていないため、"
                        + "対象にできません。終わってから、もう一度実行してください。"
                    : "Deadtime Defenders（Epic Games版）が見つかりませんでした。");
                return ExitCodes.GameNotFound;
            }

            return command.Kind == CommandKind.Status
                ? PrintStatus(detection.Games, payload, output)
                : RunOperation(command, detection.Games, payload, output, ignoreCancelKey);
        }

        /// <summary>
        /// 検出したゲームと、それぞれの状態を表示する。
        /// 状態を確認できなかった版があれば、終了コードで伝える（権限不足なら 5、それ以外は 2）。
        /// </summary>
        private static int PrintStatus(IList<GameInstallation> games, Payload payload, TextWriter output)
        {
            int exitCode = ExitCodes.Success;
            foreach (StoreEdition edition in CommandLine.AllEditions)
            {
                GameInstallation? game = Find(games, edition);
                if (game == null)
                {
                    output.WriteLine(EditionName(edition) + ": インストールされていません");
                    continue;
                }

                output.WriteLine(game.DisplayName + ": " + game.RootPath);
                try
                {
                    StatusView view = StatusText.Describe(Inspect(game, payload));
                    output.WriteLine(CommandLineText.ForConsole(
                        "  状態: " + view.Label + (view.Detail.Length > 0 ? " - " + view.Detail : string.Empty)));
                }
                catch (PatchException ex)
                {
                    output.WriteLine("  " + ex.Message);
                    exitCode = Math.Max(exitCode, ExitCodes.OfFailure(ex));
                }
            }

            return exitCode;
        }

        /// <summary>指定された版に対して、日本語化・元に戻す・修復（更新）を行う。</summary>
        private static int RunOperation(Command command, IList<GameInstallation> games, Payload payload, TextWriter output, bool ignoreCancelKey)
        {
            int exitCode = ExitCodes.Success;
            bool anyTarget = false;

            foreach (StoreEdition edition in command.Targets)
            {
                GameInstallation? game = Find(games, edition);
                if (game == null)
                {
                    // 複数の版を対象にしたときに一部だけ入っていない場合も、何をしなかったかが分かるように伝える。
                    if (command.Targets.Count > 1)
                    {
                        output.WriteLine(EditionName(edition) + "はインストールされていないため、飛ばします。");
                    }

                    continue;
                }

                anyTarget = true;
                WorkflowResult? result = Execute(command.Kind, game, payload, output, ignoreCancelKey);
                if (result == null)
                {
                    continue; // 既に目的の状態で、何もする必要が無かった
                }

                output.WriteLine(CommandLineText.ForConsole(result.Message));
                exitCode = Math.Max(exitCode, ExitCodes.Of(result));
            }

            if (!anyTarget)
            {
                output.WriteLine("指定された版の Deadtime Defenders は見つかりませんでした。");
                return ExitCodes.GameNotFound;
            }

            return exitCode;
        }

        /// <summary>
        /// 1 つの版に対する操作。行うことは <see cref="CommandPlanner"/> で決める。
        /// 既に目的の状態になっている場合は何もせず null を返す（何度実行しても同じ結果になるようにするため）。
        /// </summary>
        private static WorkflowResult? Execute(CommandKind kind, GameInstallation game, Payload payload, TextWriter output, bool ignoreCancelKey)
        {
            PatchStatus status;
            try
            {
                status = Inspect(game, payload);
            }
            catch (PatchException ex)
            {
                return WorkflowResult.Failed(ex);
            }

            CommandStep step = CommandPlanner.Plan(kind, game, status);
            if (step.Operation == PlannedOperation.None)
            {
                output.WriteLine(CommandLineText.ForConsole(step.Message));
                return null;
            }

            using (CancelKeyGuard.Start(ignoreCancelKey, output))
            {
                switch (step.Operation)
                {
                    case PlannedOperation.Apply:
                        return PatchWorkflow.Apply(game, payload, GameProcess.IsRunning, DateTime.UtcNow);
                    case PlannedOperation.Restore:
                        return PatchWorkflow.Restore(game, payload, GameProcess.IsRunning);
                    case PlannedOperation.Repair:
                        return PatchWorkflow.Repair(game, payload, GameProcess.IsRunning, DateTime.UtcNow);
                    default:
                        return PatchWorkflow.Update(game, payload, GameProcess.IsRunning, DateTime.UtcNow);
                }
            }
        }

        /// <summary>
        /// 状態を調べる。調べられない場合は、理由を伝える <see cref="PatchException"/> を投げる
        /// （権限不足が原因なら、管理者として実行し直せば成功しうる失敗として。終了コードは 5 になる）。
        /// </summary>
        private static PatchStatus Inspect(GameInstallation game, Payload payload)
        {
            try
            {
                return PatchInspector.Inspect(game.RootPath, payload);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is PatchException)
            {
                // 使用中で読めなかった場合は、その可能性と対処も伝える（StatusText.DescribeInspectionFailure）。
                string message = game.DisplayName + "の状態を確認できません: " + StatusText.DescribeInspectionFailure(ex);
                bool accessDenied = ex is UnauthorizedAccessException || (ex is PatchException patch && patch.RequiresElevation);
                throw accessDenied ? PatchException.AccessDenied(message, ex) : new PatchException(message, ex);
            }
        }

        /// <summary>画面表示用の版の名前（インストールされていない版にも使えるよう、版の種類だけから決める）。</summary>
        private static string EditionName(StoreEdition edition)
        {
            return GameInstallation.DisplayNameOf(edition);
        }

        /// <summary>検出結果から指定の版を探す。無ければ null。</summary>
        private static GameInstallation? Find(IList<GameInstallation> games, StoreEdition edition)
        {
            foreach (GameInstallation game in games)
            {
                if (game.Edition == edition)
                {
                    return game;
                }
            }

            return null;
        }

        /// <summary>
        /// 日本語化・元に戻すなどの処理の間だけ、コンソールの Ctrl+C と Ctrl+Break を無効にする（Dispose で元に戻す）。
        /// 処理の途中で打ち切られると、ゲームフォルダが中途半端な状態になるため。
        /// Ctrl+Break は、.NET Framework の版によっては取り消せない（取り消すと例外になる）。その場合は、打ち切られることと、
        /// その後の確かめ方を伝える。コンソールを閉じる操作は、Windows の決まりで止められない。
        /// </summary>
        private sealed class CancelKeyGuard : IDisposable
        {
            private readonly ConsoleCancelEventHandler? _handler;
            private readonly TextWriter _output;

            /// <summary>登録した処理（無効にしないときは null）と出力先から作る。外からは <see cref="Start"/> を使う。</summary>
            private CancelKeyGuard(ConsoleCancelEventHandler? handler, TextWriter output)
            {
                _handler = handler;
                _output = output;
            }

            /// <summary>Ctrl+C・Ctrl+Break の無効化を始める。<paramref name="enabled"/> が false なら何もしない。</summary>
            public static CancelKeyGuard Start(bool enabled, TextWriter output)
            {
                if (!enabled)
                {
                    return new CancelKeyGuard(null, output);
                }

                ConsoleCancelEventHandler handler = (sender, e) =>
                {
                    try
                    {
                        e.Cancel = true;
                        output.WriteLine("処理中のため中断できません。終わるまでお待ちください。");
                    }
                    catch (InvalidOperationException)
                    {
                        // この .NET Framework では Ctrl+Break を取り消せず、このあと打ち切られる。次に何をすればよいかを伝える。
                        output.WriteLine("Ctrl+Break による中断は止められませんでした。処理が途中で終わった場合は、"
                            + "--status で状態を確かめてください（要修復なら --repair で直せます）。");
                    }
                };

                try
                {
                    Console.CancelKeyPress += handler;
                    return new CancelKeyGuard(handler, output);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // Ctrl+C・Ctrl+Break を受け取る仕組みを登録できなかった。処理は続けられるので、注意だけを伝える
                    output.WriteLine("Ctrl+C・Ctrl+Break による中断を無効にできませんでした（処理中は押さないでください）: " + ex.Message);
                    return new CancelKeyGuard(null, output);
                }
            }

            /// <summary>Ctrl+C・Ctrl+Break の無効化をやめる。</summary>
            public void Dispose()
            {
                if (_handler == null)
                {
                    return;
                }

                try
                {
                    Console.CancelKeyPress -= _handler;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // 処理は終わっているので結果には影響しない。登録を外せなかったことだけを伝える
                    _output.WriteLine("Ctrl+C・Ctrl+Break の扱いを元に戻せませんでした: " + ex.Message);
                }
            }
        }
    }
}

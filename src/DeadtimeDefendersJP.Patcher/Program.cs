using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using DeadtimeDefendersJP.Core;
using DeadtimeDefendersJP.Core.Detection;
using DeadtimeDefendersJP.Core.Patching;
using DeadtimeDefendersJP.Core.Presentation;

namespace DeadtimeDefendersJP.PatcherApp
{
    /// <summary>起動処理。引数があればコマンドラインとして、無ければ画面を表示して動く。</summary>
    internal static class Program
    {
        /// <summary>
        /// 入口。終了コードはコマンドラインのときは操作の結果（<see cref="ExitCodes"/>）、
        /// 画面のときは 0（ゲームが無ければ 1、同梱データの異常や起動中の想定外のエラーは 2）。
        /// </summary>
        [STAThread]
        private static int Main(string[] args)
        {
            // 管理者として起動し直した画面（起動し直す前に検出したゲームのフォルダを引き継ぐ）
            string? elevatedRoot = CommandLine.ParseElevatedRoot(args);
            if (elevatedRoot != null)
            {
                return RunWindow(elevatedRoot);
            }

            if (args.Length > 0)
            {
                // コンソールへの接続は、Console を最初に使う前に済ませておく必要がある。
                bool attached = NativeMethods.AttachToParentConsole();
                if (!attached && !NativeMethods.HasStandardOutput() && Environment.UserInteractive)
                {
                    // エクスプローラーやショートカットから引数付きで起動された場合など、出力の行き先が無い。
                    // 何も表示されずに終わらないよう、結果をメッセージボックスで伝える
                    // （画面を表示できない環境では、メッセージボックスで止まらないよう、この方法は使わない）。
                    return RunCommandLineWithDialog(args);
                }

                return RunCommandLine(args, attached);
            }

            return RunWindow(null);
        }

        /// <summary>
        /// コマンドラインとして動かす。想定していないエラー（プログラムの不具合など）も、
        /// 異常終了させずに内容を表示し、終了コード 2（失敗）で伝える（自動化した手順で原因を追えるようにするため）。
        /// </summary>
        /// <param name="consoleAttached">起動元のコンソールに接続できたか（処理中の Ctrl+C・Ctrl+Break を無効にするかどうかに使う）。</param>
        private static int RunCommandLine(string[] args, bool consoleAttached)
        {
            try
            {
                return CommandLineRunner.Run(args, Console.Out, consoleAttached);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("予期しないエラーが発生しました: " + ex);
                return ExitCodes.Failed;
            }
        }

        /// <summary>
        /// 出力の行き先が無いときのコマンドライン。処理の内容はコマンドラインと同じで、出力をまとめてメッセージボックスで伝える。
        /// </summary>
        private static int RunCommandLineWithDialog(string[] args)
        {
            Application.EnableVisualStyles();
            using (StringWriter output = new StringWriter(CultureInfo.InvariantCulture))
            {
                int exitCode;
                try
                {
                    exitCode = CommandLineRunner.Run(args, output, false);
                }
                catch (Exception ex)
                {
                    output.WriteLine("予期しないエラーが発生しました: " + ex);
                    exitCode = ExitCodes.Failed;
                }

                MessageBox.Show(
                    output.ToString().TrimEnd() + Environment.NewLine + Environment.NewLine
                    + "（終了コード: " + exitCode.ToString(CultureInfo.InvariantCulture) + "）",
                    MainForm.AppTitle,
                    MessageBoxButtons.OK,
                    exitCode == ExitCodes.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                return exitCode;
            }
        }

        /// <summary>
        /// 画面として動かす。同梱データを確かめ、ゲームを検出し、見つからなければメッセージを表示して終了する。
        /// </summary>
        /// <param name="elevatedRoot">管理者として起動し直す前に検出したゲームのフォルダ（通常の起動では null）。</param>
        private static int RunWindow(string? elevatedRoot)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 想定していないエラーも、黙って終了させずに内容を表示する。
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

            MainForm form;
            try
            {
                Payload payload = AppPayload.Load();

                // 検出中の補足（読めなかった設定ファイルなど）は、画面の実行記録に表示する。
                List<string> notes = new List<string>();
                DetectionResult detection = GameDetector.SearchWithKnownRoot(elevatedRoot, DetectionSources.FromSystem, notes.Add);
                if (detection.Games.Count == 0)
                {
                    MessageBox.Show(NotFoundMessage(detection, notes), MainForm.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return ExitCodes.GameNotFound;
                }

                form = new MainForm(payload, detection.Games, notes, elevatedRoot);
            }
            catch (PatchException ex)
            {
                // 同梱データの異常（破損など）。利用者が対処できる内容なので、そのまま伝える
                MessageBox.Show(ex.Message, MainForm.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return ExitCodes.Failed;
            }
            catch (Exception ex)
            {
                // 起動の途中（同梱データの読み込み・検出・画面の組み立て）で想定していないエラーが起きた。
                // メッセージループの開始前なので Application.ThreadException では捕まらない。異常終了させずに内容を伝える
                MessageBox.Show(
                    "起動中に予期しないエラーが発生しました。" + Environment.NewLine + Environment.NewLine + ex,
                    MainForm.AppTitle,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return ExitCodes.Failed;
            }

            using (form)
            {
                Application.Run(form);
            }

            return ExitCodes.Success;
        }

        /// <summary>ゲームが見つからなかったときの文（理由と、次にすること）。終了することも伝える。</summary>
        private static string NotFoundMessage(DetectionResult detection, IList<string> notes)
        {
            string message = detection.InProgressDirectories.Count > 0
                ? "Deadtime Defenders を日本語化の対象にできませんでした。" + Environment.NewLine + Environment.NewLine
                    + "Epic Games Launcher でゲームのインストール・更新・削除のいずれかが終わっていないため、終了します。" + Environment.NewLine
                    + "ランチャーでの処理が終わってから、もう一度このツールを実行してください。"
                : "Deadtime Defenders が見つかりませんでした。" + Environment.NewLine + Environment.NewLine
                    + "Epic Games版の Deadtime Defenders がインストールされていないため、終了します。" + Environment.NewLine
                    + "Epic Games Launcher でゲームをインストールしてから、もう一度このツールを実行してください。";
            return notes.Count > 0
                ? message + Environment.NewLine + Environment.NewLine + "補足:" + Environment.NewLine + string.Join(Environment.NewLine, notes)
                : message;
        }

        /// <summary>画面の処理中に想定外の例外が起きたとき、内容をそのまま表示する（黙って落ちないようにするため）。</summary>
        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            MessageBox.Show(
                "予期しないエラーが発生しました。" + Environment.NewLine + Environment.NewLine + e.Exception,
                MainForm.AppTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        /// <summary>
        /// 画面のスレッド以外で想定外の例外が起きたとき、終了する前に内容を表示する（黙って落ちないようにするため）。
        /// この後のプロセスの終了は止められない。
        /// </summary>
        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            MessageBox.Show(
                "予期しないエラーが発生したため、終了します。" + Environment.NewLine + Environment.NewLine + e.ExceptionObject,
                MainForm.AppTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}

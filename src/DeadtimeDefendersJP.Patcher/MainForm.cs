using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using DeadtimeDefendersJP.Core;
using DeadtimeDefendersJP.Core.Detection;
using DeadtimeDefendersJP.Core.Patching;
using DeadtimeDefendersJP.Core.Presentation;

namespace DeadtimeDefendersJP.PatcherApp
{
    /// <summary>
    /// メイン画面。検出した版（現在は Epic Games版だけ）の状態と操作ボタン、実行記録を表示する。
    /// </summary>
    internal sealed class MainForm : Form
    {
        internal const string AppTitle = "Deadtime Defenders 日本語化パッチャー（非公式）";

        /// <summary>どのボタンも押せない注意の状態を実行記録に書くときに添える、対処した後の確かめ方。</summary>
        private const string RescanHint = "（対処した後は「再検出」を押すと、状態を確かめ直します。）";

        private readonly Payload _payload;
        private readonly Dictionary<StoreEdition, EditionCard> _cards = new Dictionary<StoreEdition, EditionCard>();
        private readonly Dictionary<StoreEdition, GameInstallation> _games = new Dictionary<StoreEdition, GameInstallation>();

        /// <summary>版ごとに、最後に実行記録へ書いた注意の内容（同じ内容を状態の確認のたびに繰り返さないため）。</summary>
        private readonly Dictionary<StoreEdition, string> _reportedWarnings = new Dictionary<StoreEdition, string>();

        private readonly TextBox _logBox;
        private readonly Button _rescanButton;

        /// <summary>管理者として起動し直す前に検出したゲームのフォルダ（通常の起動では null）。「再検出」でも優先して使う。</summary>
        private readonly string? _elevatedRoot;

        /// <summary>
        /// 別スレッドで適用・復元を実行している最中か。この間は閉じる要求を断る
        /// （閉じるとプロセスが終了し、別スレッドの処理が途中で打ち切られて、ゲームフォルダが中途半端な状態になるため）。
        /// </summary>
        private bool _operationRunning;

        /// <summary>処理中に、利用者の操作以外（Windows の終了・外からの終了要求）で閉じるよう求められたか。処理が終わりしだい閉じる。</summary>
        private bool _closeAfterOperation;

        /// <summary>
        /// 処理中に、Windows の終了・サインアウトで閉じるよう求められたか。
        /// その終了が取り消された（WM_ENDSESSION で終わらないと知らされた）ら、閉じる予定を取り消すために覚えておく。
        /// </summary>
        private bool _closeRequestedByShutdown;

        /// <summary>処理中に、Windows の終了以外の外からの要求（タスク マネージャーなど）で閉じるよう求められたか。</summary>
        private bool _closeRequestedByOther;

        /// <summary>Windows のセッションの終了の結果を知らせるメッセージ（wParam が 0 なら、終了は取り消された）。</summary>
        private const int WmEndSession = 0x0016;

        /// <summary>Windows の終了を待ってもらう理由を登録しているか（登録できたときだけ取り消すため）。</summary>
        private bool _shutdownBlocked;

        /// <summary>
        /// 画面を組み立て、起動時の検出結果と各版の状態を表示する。
        /// </summary>
        /// <param name="payload">ゲームフォルダに追加するファイル一式。</param>
        /// <param name="games">起動時に検出したインストール（1 つ以上）。</param>
        /// <param name="startupNotes">検出中の補足（実行記録に表示する）。</param>
        /// <param name="elevatedRoot">管理者として起動し直す前に検出したゲームのフォルダ（通常の起動では null）。</param>
        public MainForm(Payload payload, IList<GameInstallation> games, IList<string> startupNotes, string? elevatedRoot)
        {
            _payload = payload;
            _elevatedRoot = elevatedRoot;

            Text = AppTitle;
            Font = SystemFonts.MessageBoxFont;

            // 配置は表示倍率 100%（96 DPI）を基準の値で組み立て、最後に 1 回だけ実際の倍率に合わせて広げる（ScaleToDeviceDpi）。
            // 文字はポイントで指定しているので倍率に応じて大きく描かれ、配置も同じ割合で広げないと文字が切れる。
            // 自動の拡大（AutoScaleMode.Dpi）は、子を追加する前に設定するとその場で拡大済みの扱いになり、
            // 後から追加した子が拡大されなかったため使わない。
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(660, 356);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            Label titleLabel = new Label
            {
                Location = new Point(16, 12),
                AutoSize = true,
                Font = new Font(Font.FontFamily, 12F, FontStyle.Bold),
                Text = "Deadtime Defenders 日本語化パッチャー",
            };
            Label subtitleLabel = new Label
            {
                Location = new Point(16, 42),
                Size = new Size(628, 34),
                // 自動の折り返しだと「取り／除けます」のように語の途中で行が分かれるため、文の区切りで改行する
                Text = "ゲームの文章を日本語で表示する MOD を導入します。" + Environment.NewLine
                    + "ゲームのファイルは書き換えず、追加したファイルは「元に戻す」でいつでも取り除けます。",
            };

            EditionCard epicCard = CreateCard(StoreEdition.Epic, GameInstallation.DisplayNameOf(StoreEdition.Epic), new Point(16, 84));

            _logBox = new TextBox
            {
                Location = new Point(16, 216),
                Size = new Size(628, 96),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = SystemColors.Window,
                TabStop = false,
            };
            Label footerLabel = new Label
            {
                Location = new Point(16, 326),
                // 「再検出」ボタン（x=544 から）に重ならない幅に固定し、収まらない場合は末尾を「…」で省略する
                Size = new Size(520, 20),
                AutoEllipsis = true,
                ForeColor = SystemColors.GrayText,
                Text = "バージョン " + payload.PatcherVersion + "　／　BepInEx " + payload.LoaderVersion
                    + " 同梱　／　Arcane Embers とは無関係の非公式ツールです",
            };
            _rescanButton = new Button
            {
                Location = new Point(544, 320),
                Size = new Size(100, 28),
                Text = "再検出",
            };
            _rescanButton.Click += (sender, e) => Rescan();

            // 先に追加したものほど前面に表示される。「再検出」はフッターより前面に置く（万一重なっても押せるように）
            Controls.AddRange(new Control[] { titleLabel, subtitleLabel, epicCard, _logBox, _rescanButton, footerLabel });

            ScaleToDeviceDpi();

            foreach (string note in startupNotes)
            {
                Log(note);
            }

            SetGames(games);
            RefreshCards();
        }

        /// <summary>
        /// 96 DPI を基準に組み立てた配置を、実際の表示倍率に合わせて 1 回だけ広げる（位置と大きさだけで、文字の大きさは変えない）。
        /// このツールは DPI 対応を宣言している（app.manifest）ので、表示倍率が 100% でなければ DeviceDpi は 96 以外になる。
        /// </summary>
        private void ScaleToDeviceDpi()
        {
            float factor = DeviceDpi / 96F;
            if (Math.Abs(factor - 1F) > 0.001F)
            {
                Scale(new SizeF(factor, factor));
            }
        }

        /// <summary>1 つの版の枠を作り、ボタンが押されたときの処理（日本語化・元に戻す・修復・更新・フォルダを開く）をつなぐ。</summary>
        private EditionCard CreateCard(StoreEdition edition, string title, Point location)
        {
            EditionCard card = new EditionCard(title) { Location = location };
            card.ApplyRequested += async (sender, e) => await RunAsync(
                edition, "日本語化", game => PatchWorkflow.Apply(game, _payload, GameProcess.IsRunning, DateTime.UtcNow));
            card.RestoreRequested += async (sender, e) => await RunAsync(
                edition, "元に戻す処理", game => PatchWorkflow.Restore(game, _payload, GameProcess.IsRunning));
            card.RepairRequested += async (sender, e) => await RunAsync(
                edition, "修復", game => PatchWorkflow.Repair(game, _payload, GameProcess.IsRunning, DateTime.UtcNow));
            card.UpdateRequested += async (sender, e) => await RunAsync(
                edition, "更新", game => PatchWorkflow.Update(game, _payload, GameProcess.IsRunning, DateTime.UtcNow));
            card.OpenFolderRequested += (sender, e) => OpenFolder(edition);
            _cards[edition] = card;
            return card;
        }

        /// <summary>検出結果を保持し直す。</summary>
        private void SetGames(IEnumerable<GameInstallation> games)
        {
            _games.Clear();
            foreach (GameInstallation game in games)
            {
                _games[game.Edition] = game;
                Log(game.DisplayName + "を検出しました: " + game.RootPath);
            }
        }

        /// <summary>
        /// 各版の現在の状態を調べ、表示とボタンを更新する。
        /// 注意が必要な状態は、内容を実行記録にも書く（枠の補足は 2 行で切れるため。同じ内容は繰り返さない）。
        /// </summary>
        private void RefreshCards()
        {
            foreach (KeyValuePair<StoreEdition, EditionCard> pair in _cards)
            {
                GameInstallation? game;
                if (!_games.TryGetValue(pair.Key, out game))
                {
                    pair.Value.ShowNotInstalled();
                    ReportWarning(pair.Key, null);
                    continue;
                }

                try
                {
                    StatusView view = StatusText.Describe(PatchInspector.Inspect(game.RootPath, _payload));
                    pair.Value.ShowStatus(game, view);
                    ReportWarning(pair.Key, view.Tone == StatusTone.Warning ? DescribeWarning(game, view) : null);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is PatchException)
                {
                    // 状態が分からないまま操作させると危険なので、ボタンを無効にして理由を表示する。
                    // 使用中で読めなかった場合は、その可能性と対処も伝える（StatusText.DescribeInspectionFailure）。
                    string reason = StatusText.DescribeInspectionFailure(ex);
                    pair.Value.ShowInspectionFailure(game, reason);
                    ReportWarning(pair.Key, game.DisplayName + "の状態を確認できませんでした: " + reason + RescanHint);
                }
            }
        }

        /// <summary>注意の内容を実行記録に書く。前回と同じ内容なら書かない。null なら記憶を消す（注意の状態が解消した）。</summary>
        private void ReportWarning(StoreEdition edition, string? message)
        {
            if (message == null)
            {
                _reportedWarnings.Remove(edition);
                return;
            }

            string? previous;
            if (_reportedWarnings.TryGetValue(edition, out previous) && previous == message)
            {
                return;
            }

            _reportedWarnings[edition] = message;
            Log(message);
        }

        /// <summary>注意の状態を、実行記録に書く文にする。どのボタンも押せない状態なら、対処した後の確かめ方を添える。</summary>
        private static string DescribeWarning(GameInstallation game, StatusView view)
        {
            string text = game.DisplayName + ": " + view.Label + (view.Detail.Length > 0 ? " - " + view.Detail : string.Empty);
            bool noAction = !view.CanApply && !view.CanRestore && !view.CanRepair && !view.CanUpdate;
            return noAction ? text + RescanHint : text;
        }

        /// <summary>
        /// 操作を別スレッドで実行し、結果を記録・表示する。
        /// 実行中は画面が固まらないようにしつつ、二重実行を防ぐためボタンを無効にする。
        /// </summary>
        private async Task RunAsync(StoreEdition edition, string actionName, Func<GameInstallation, WorkflowResult> operation)
        {
            GameInstallation? game;
            if (!_games.TryGetValue(edition, out game))
            {
                return;
            }

            SetBusy(true);
            Log(game.DisplayName + "の" + actionName + "を開始します。");
            try
            {
                GameInstallation target = game;
                WorkflowResult result;
                BeginOperation();
                try
                {
                    result = await Task.Run(() => operation(target));
                }
                finally
                {
                    // 結果の表示中（管理者として起動し直すために閉じる場合を含む）は、閉じてもよい。
                    EndOperation();
                }

                Log(result.Message);
                if (_closeAfterOperation)
                {
                    // 処理中に Windows の終了などで閉じるよう求められていた。結果は実行記録に残し、ダイアログは出さずに閉じる
                    Close();
                    return;
                }

                RefreshCards();
                ShowResult(result, target);
            }
            catch (Exception ex)
            {
                // ここに来るのは想定していない失敗（プログラムの不具合など）。内容をそのまま伝える。
                Log(actionName + "中に予期しないエラーが発生しました: " + ex);
                if (_closeAfterOperation)
                {
                    Close();
                    return;
                }

                RefreshCards();
                MessageBox.Show(
                    this,
                    actionName + "中に予期しないエラーが発生しました。" + Environment.NewLine + Environment.NewLine + ex.Message,
                    AppTitle,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                // 画面を閉じた場合（管理者として起動し直した場合、処理後に閉じた場合）は、もう表示を更新しない。
                if (!IsDisposed)
                {
                    SetBusy(false);
                }
            }
        }

        /// <summary>
        /// 処理の開始。閉じる要求を断るようにし、Windows の終了を待ってもらうときに表示される理由を登録する。
        /// </summary>
        private void BeginOperation()
        {
            _operationRunning = true;
            string? error = NativeMethods.BlockShutdown(Handle, "Deadtime Defenders 日本語化パッチャーが処理中です。終わるまでお待ちください。");
            _shutdownBlocked = error == null;
            if (error != null)
            {
                // 理由が表示されないだけで、閉じる要求は断る（OnFormClosing）。原因を追えるよう記録だけ残す
                Log("Windows の終了を待ってもらう理由を登録できませんでした（処理中は閉じません）: " + error);
            }
        }

        /// <summary>処理の終了。閉じる要求を受け付けるように戻し、登録した理由を取り消す。</summary>
        private void EndOperation()
        {
            _operationRunning = false;
            if (!_shutdownBlocked)
            {
                return;
            }

            _shutdownBlocked = false;
            string? error = NativeMethods.AllowShutdown(Handle);
            if (error != null)
            {
                Log("Windows の終了を待ってもらう理由を取り消せませんでした: " + error);
            }
        }

        /// <summary>
        /// ウィンドウを閉じようとしたときに呼ばれる。適用・復元の処理中は、閉じる理由によらず断って待ってもらう
        /// （Windows の終了・サインアウトや、外からの終了要求でも、途中で打ち切るとゲームフォルダが中途半端な状態になるため）。
        /// Windows の終了のときは、登録した理由（<see cref="BeginOperation"/>）が終了の画面に表示される。
        /// 利用者の操作以外で閉じるよう求められた場合は、処理が終わりしだい閉じる。
        /// </summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_operationRunning)
            {
                e.Cancel = true;
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    Log("処理中のため閉じられません。終わるまでお待ちください。");
                }
                else
                {
                    // Windows の終了は、利用者が終了の画面で取り消すことがある（WndProc で取り消しを受け取る）。
                    if (e.CloseReason == CloseReason.WindowsShutDown)
                    {
                        _closeRequestedByShutdown = true;
                    }
                    else
                    {
                        _closeRequestedByOther = true;
                    }

                    if (!_closeAfterOperation)
                    {
                        _closeAfterOperation = true;
                        Log("処理中に閉じるよう求められたため、処理が終わりしだい閉じます。");
                    }
                }
            }

            base.OnFormClosing(e);
        }

        /// <summary>
        /// Windows のメッセージを処理する。Windows の終了が取り消された（WM_ENDSESSION の wParam が 0）ときは、
        /// 終了のために予定した「処理の後に閉じる」を取り消し、通常どおり処理の結果を表示する
        /// （取り消さないと、終了を取り消したのに、処理の後に結果を出さずに画面が閉じてしまう）。
        /// ほかの外からの要求でも閉じるよう求められていれば、そちらに従って閉じる。
        /// </summary>
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != WmEndSession || m.WParam != IntPtr.Zero || !_closeRequestedByShutdown)
            {
                return;
            }

            _closeRequestedByShutdown = false;
            if (_closeAfterOperation && !_closeRequestedByOther)
            {
                _closeAfterOperation = false;
                Log("Windows の終了が取り消されたため、処理が終わっても画面を閉じません。");
            }
        }

        /// <summary>操作の結果をダイアログで伝える。権限不足のときは管理者としての再実行を提案する。</summary>
        /// <param name="result">操作の結果。</param>
        /// <param name="game">操作したゲーム（管理者として起動し直すときに、検出済みのフォルダとして引き継ぐ）。</param>
        private void ShowResult(WorkflowResult result, GameInstallation game)
        {
            if (result.Success)
            {
                MessageBox.Show(this, result.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!result.RequiresElevation)
            {
                MessageBox.Show(this, result.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (Elevation.IsElevated())
            {
                // 既に管理者なら、起動し直しても結果は変わらない（勧めると同じ失敗を繰り返すだけになる）。
                MessageBox.Show(
                    this,
                    result.Message + Environment.NewLine + Environment.NewLine
                    + "既に管理者として実行しています。ゲームフォルダのファイルが他のソフトに使用されていないか、"
                    + "読み取り専用になっていないかを確認してください。",
                    AppTitle,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            DialogResult answer = MessageBox.Show(
                this,
                result.Message + Environment.NewLine + Environment.NewLine + "管理者としてこのツールを起動し直しますか？",
                AppTitle,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes)
            {
                return;
            }

            try
            {
                if (Elevation.TryRestartElevated(game.RootPath))
                {
                    Close();
                }
                else
                {
                    Log("管理者としての起動は取り消されました。");
                }
            }
            catch (Win32Exception ex)
            {
                Log("管理者として起動できませんでした: " + ex.Message);
                MessageBox.Show(this, "管理者として起動できませんでした。" + Environment.NewLine + ex.Message, AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// ゲームを探し直す（ツールを開いたままインストール・移動した場合や、妨げになっていたファイルを片付けた場合のため）。
        /// 管理者として起動し直した画面では、起動し直す前に検出したフォルダを優先して使う。
        /// </summary>
        private void Rescan()
        {
            Log("ゲームを再検出します。");
            DetectionResult detection = GameDetector.SearchWithKnownRoot(_elevatedRoot, DetectionSources.FromSystem, Log);
            SetGames(detection.Games);
            if (_games.Count == 0)
            {
                Log(detection.InProgressDirectories.Count > 0
                    ? "Epic Games Launcher でのインストール・更新・削除のいずれかが終わっていないため、Deadtime Defenders を対象にできません。"
                        + "終わってから、もう一度「再検出」を押してください。"
                    : "Deadtime Defenders が見つかりませんでした。");
            }

            RefreshCards();
        }

        /// <summary>指定した版のゲームフォルダをエクスプローラーで開く。開けなければ実行記録に理由を残す。</summary>
        private void OpenFolder(StoreEdition edition)
        {
            GameInstallation? game;
            if (!_games.TryGetValue(edition, out game))
            {
                return;
            }

            try
            {
                using (Process.Start("explorer.exe", "\"" + game.RootPath + "\""))
                {
                }
            }
            catch (Win32Exception ex)
            {
                Log("フォルダを開けませんでした: " + ex.Message);
            }
        }

        /// <summary>
        /// 処理中の表示に切り替える（true）か、元に戻す（false）。
        /// 処理中は待機カーソルにして、二重実行を防ぐため操作ボタンと「再検出」を押せなくする。
        /// </summary>
        private void SetBusy(bool busy)
        {
            UseWaitCursor = busy;
            _rescanButton.Enabled = !busy;
            if (busy)
            {
                foreach (EditionCard card in _cards.Values)
                {
                    card.DisableActions();
                }
            }
            else
            {
                // 処理後の状態に合ったボタン表示へ戻す。
                RefreshCards();
            }
        }

        /// <summary>実行記録に 1 件追加する。時刻の書式は和暦設定などに左右されないよう固定する。</summary>
        private void Log(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message.Replace(Environment.NewLine, Environment.NewLine + "          ");
            _logBox.AppendText(line + Environment.NewLine);
        }
    }
}

using System;
using System.Drawing;
using System.Windows.Forms;
using DeadtimeDefendersJP.Core;
using DeadtimeDefendersJP.Core.Presentation;

namespace DeadtimeDefendersJP.PatcherApp
{
    /// <summary>
    /// 1 つの版（Epic Games版）の状態と操作ボタンをまとめた枠。
    ///
    /// 主ボタンは状態に応じて働きが変わる（割り当ては <see cref="CardButtonRules"/> で決める）。
    ///   未適用 → 「日本語化する」、日本語化済み → 「元に戻す」、
    ///   要修復 → 「修復する」、古い版のツールで日本語化済み → 「更新する」。
    /// 要修復・更新ありのときは、主ボタンの下に小さな「元に戻す」ボタンも表示する（修復や更新をせずに取り除きたい場合のため）。
    /// 実際の処理は行わず、押されたことをイベントで知らせるだけにしている。
    /// </summary>
    internal sealed class EditionCard : GroupBox
    {
        private static readonly Color GoodColor = Color.FromArgb(0, 120, 60);
        private static readonly Color WarningColor = Color.FromArgb(190, 80, 0);

        private readonly Label _pathLabel;
        private readonly Label _statusLabel;
        private readonly Label _detailLabel;
        private readonly Button _mainButton;
        private readonly Button _secondaryButton;
        private readonly LinkLabel _openFolderLink;

        /// <summary>主ボタンを押したときに行う操作（状態によって変わる）。</summary>
        private Action? _mainAction;

        /// <summary>状態表示に使う太字フォント（この枠が作って持つもの。作り直すときに古いものを破棄する）。</summary>
        private Font _statusFont;

        /// <summary>枠と中の部品を作る。最初は「インストールされていません」の表示にしておく。</summary>
        /// <param name="title">枠の見出し（例: Epic Games版）。</param>
        public EditionCard(string title)
        {
            Text = title;
            Size = new Size(628, 122);

            // 枠の文字（パス・状態・補足）は、「&」をアクセスキーの印として扱わず、そのまま表示する
            // （既定のままだと、「D:\Games & Apps」のようなパスの「&」が消える）。
            _pathLabel = new Label
            {
                Location = new Point(12, 22),
                Size = new Size(432, 18),
                AutoEllipsis = true,
                ForeColor = SystemColors.GrayText,
                UseMnemonic = false,
            };
            // この時点ではまだ画面に配置されていないため、Font は Windows の既定フォント。
            // 画面に配置されて画面のフォントを受け継いだときに、OnFontChanged で作り直す。
            _statusFont = new Font(Font, FontStyle.Bold);
            _statusLabel = new Label
            {
                Location = new Point(12, 42),
                Size = new Size(432, 20),
                Font = _statusFont,
                UseMnemonic = false,
            };
            _detailLabel = new Label
            {
                Location = new Point(12, 63),
                Size = new Size(432, 32),
                // 2 行に収まらない補足は末尾を「…」で省略する（全文はマウスを重ねると表示され、注意の状態なら実行記録にも残る）
                AutoEllipsis = true,
                UseMnemonic = false,
            };
            _openFolderLink = new LinkLabel
            {
                Location = new Point(12, 97),
                AutoSize = true,
                Text = "フォルダを開く",
                Visible = false,
            };
            _mainButton = new Button
            {
                Location = new Point(456, 24),
                Size = new Size(160, 36),
                Text = "日本語化する",
                Enabled = false,
            };
            _secondaryButton = new Button
            {
                Location = new Point(456, 66),
                Size = new Size(160, 28),
                Text = "元に戻す",
                Visible = false,
            };

            _mainButton.Click += (sender, e) =>
            {
                Action? action = _mainAction;
                if (action != null)
                {
                    action();
                }
            };
            _secondaryButton.Click += (sender, e) => Raise(RestoreRequested);
            _openFolderLink.LinkClicked += (sender, e) => Raise(OpenFolderRequested);

            Controls.AddRange(new Control[] { _pathLabel, _statusLabel, _detailLabel, _openFolderLink, _mainButton, _secondaryButton });
            ShowNotInstalled();
        }

        /// <summary>「日本語化する」が押された。</summary>
        public event EventHandler? ApplyRequested;

        /// <summary>「元に戻す」が押された。</summary>
        public event EventHandler? RestoreRequested;

        /// <summary>「修復する」が押された。</summary>
        public event EventHandler? RepairRequested;

        /// <summary>「更新する」が押された。</summary>
        public event EventHandler? UpdateRequested;

        /// <summary>「フォルダを開く」が押された。</summary>
        public event EventHandler? OpenFolderRequested;

        /// <summary>この版がインストールされていないときの表示にする。</summary>
        public void ShowNotInstalled()
        {
            _pathLabel.Text = string.Empty;
            _statusLabel.Text = "インストールされていません";
            _statusLabel.ForeColor = SystemColors.GrayText;
            _detailLabel.Text = string.Empty;
            _openFolderLink.Visible = false;
            _secondaryButton.Visible = false;
            SetMain(CardButtons.LabelOf(CardAction.Apply), false, null);
        }

        /// <summary>見つかったインストールと、その状態を表示する。</summary>
        public void ShowStatus(GameInstallation game, StatusView view)
        {
            _pathLabel.Text = game.RootPath;
            _statusLabel.Text = view.Label;
            _statusLabel.ForeColor = ColorOf(view.Tone);
            _detailLabel.Text = view.Detail;
            _openFolderLink.Visible = true;

            // 修復・更新ができるときはそれを主ボタンにし、「元に戻す」を下の小さいボタンにする。
            CardButtons buttons = CardButtonRules.For(view);
            _secondaryButton.Visible = buttons.ShowSecondaryRestore;
            _secondaryButton.Enabled = buttons.ShowSecondaryRestore;
            SetMain(buttons.MainLabel, buttons.MainEnabled, buttons.MainEnabled ? ActionOf(buttons.MainAction) : null);
        }

        /// <summary>主ボタンの操作に対応する、押されたときに発生させるイベント。</summary>
        private Action ActionOf(CardAction action)
        {
            switch (action)
            {
                case CardAction.Restore: return () => Raise(RestoreRequested);
                case CardAction.Repair: return () => Raise(RepairRequested);
                case CardAction.Update: return () => Raise(UpdateRequested);
                default: return () => Raise(ApplyRequested);
            }
        }

        /// <summary>主ボタンの文言・押せるか・押したときの操作をまとめて設定する。</summary>
        private void SetMain(string text, bool enabled, Action? action)
        {
            _mainButton.Text = text;
            _mainButton.Enabled = enabled;
            _mainAction = action;
        }

        /// <summary>状態を調べられなかったときの表示にする（操作はできない）。</summary>
        public void ShowInspectionFailure(GameInstallation game, string reason)
        {
            _pathLabel.Text = game.RootPath;
            _statusLabel.Text = "状態を確認できません";
            _statusLabel.ForeColor = WarningColor;
            _detailLabel.Text = reason;
            _openFolderLink.Visible = true;
            _secondaryButton.Visible = false;
            SetMain(CardButtons.LabelOf(CardAction.Apply), false, null);
        }

        /// <summary>処理中はボタンを押せなくする。処理後は <see cref="ShowStatus"/> で状態に合った表示に戻す。</summary>
        public void DisableActions()
        {
            _mainButton.Enabled = false;
            _secondaryButton.Enabled = false;
        }

        /// <summary>
        /// 枠のフォントが変わったとき（画面に配置されて画面のフォントを受け継いだときなど）に呼ばれる。
        /// 状態表示の太字だけは明示的に指定しているので、ほかの文字と同じ書体になるよう作り直す。
        /// </summary>
        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);

            // 基底クラスの構築中に呼ばれた場合は、まだ部品が無いので何もしない。
            if (_statusLabel == null)
            {
                return;
            }

            Font previous = _statusFont;
            _statusFont = new Font(Font, FontStyle.Bold);
            _statusLabel.Font = _statusFont;
            previous.Dispose();
        }

        /// <summary>枠が破棄されるときに、自分で作ったフォントも破棄する。</summary>
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                _statusFont.Dispose();
            }
        }

        /// <summary>イベントを発生させる（登録が無ければ何もしない）。</summary>
        private void Raise(EventHandler? handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        /// <summary>状態の区分に対応する文字色を返す。</summary>
        private static Color ColorOf(StatusTone tone)
        {
            switch (tone)
            {
                case StatusTone.Good: return GoodColor;
                case StatusTone.Warning: return WarningColor;
                default: return SystemColors.ControlText;
            }
        }
    }
}

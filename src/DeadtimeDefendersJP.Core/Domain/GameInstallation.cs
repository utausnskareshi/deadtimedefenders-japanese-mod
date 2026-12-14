using System;
using System.IO;

namespace DeadtimeDefendersJP.Core
{
    /// <summary>
    /// ゲームを入手したストア。
    /// 今回の対象は Epic Games版だけだが、将来ほかのストアの版に対応するときに検出結果を区別できるよう、種類として残している。
    /// </summary>
    public enum StoreEdition
    {
        /// <summary>Epic Games版。</summary>
        Epic,
    }

    /// <summary>
    /// PC 上で見つかった Deadtime Defenders の 1 つのインストール。不変。
    /// </summary>
    public sealed class GameInstallation
    {
        /// <summary>版とルートフォルダから作る。フォルダのパスは絶対パスに正規化して保持する。</summary>
        public GameInstallation(StoreEdition edition, string rootPath)
        {
            Edition = edition;
            RootPath = PathRules.NormalizeDirectory(rootPath);
        }

        /// <summary>どのストアの版か。</summary>
        public StoreEdition Edition { get; }

        /// <summary>ゲームのルートフォルダ（DeadtimeDefenders.exe があるフォルダ）。末尾に区切り文字は付かない。</summary>
        public string RootPath { get; }

        /// <summary>ゲーム本体の exe のフルパス。</summary>
        public string ExePath
        {
            get { return Path.Combine(RootPath, GameLayout.ExeName); }
        }

        /// <summary>画面表示用の名前。</summary>
        public string DisplayName
        {
            get { return DisplayNameOf(Edition); }
        }

        /// <summary>版の種類から、画面表示用の名前を返す（インストールされていない版の表示にも使う）。</summary>
        public static string DisplayNameOf(StoreEdition edition)
        {
            switch (edition)
            {
                case StoreEdition.Epic:
                    return "Epic Games版";
                default:
                    throw new ArgumentOutOfRangeException(nameof(edition), edition, "表示名が定義されていない版です。");
            }
        }
    }
}

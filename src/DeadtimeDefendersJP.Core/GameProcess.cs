using System;
using System.ComponentModel;
using System.Diagnostics;

namespace DeadtimeDefendersJP.Core
{
    /// <summary>ゲームが起動中かどうかの判定。</summary>
    public static class GameProcess
    {
        /// <summary>
        /// 指定したインストールのゲームが起動中かを返す。
        ///
        /// 起動中にファイルを追加・削除すると、使用中のファイルで失敗したり中途半端な状態になったりするため、
        /// 適用・復元の前に確認する。別の場所にある同じゲームは exe の場所で区別する。
        /// </summary>
        public static bool IsRunning(GameInstallation game)
        {
            Process[] processes = Process.GetProcessesByName(GameLayout.ProcessName);
            try
            {
                foreach (Process process in processes)
                {
                    if (IsSameExecutable(process, game.ExePath))
                    {
                        return true;
                    }
                }

                return false;
            }
            finally
            {
                foreach (Process process in processes)
                {
                    process.Dispose();
                }
            }
        }

        /// <summary>
        /// プロセスの exe が指定のパスと同じか。終了済みなら false、権限の都合で調べられなければ安全側に倒して true。
        ///
        /// まずパスの文字列で比べ、違っていれば、ファイルそのものが同じか（ボリュームとファイル ID）で比べ直す。
        /// ゲームをジャンクション・8.3 形式の短い名前・subst したドライブなど、このツールとは別の書き方のパスで
        /// 起動していても、起動中と分かるようにするため（分からなければ、文字列の比較どおり別のものとみなす）。
        /// </summary>
        private static bool IsSameExecutable(Process process, string exePath)
        {
            try
            {
                if (process.HasExited)
                {
                    return false;
                }

                ProcessModule? module = process.MainModule;
                if (module == null)
                {
                    return true;
                }

                string running = module.FileName;
                return PathRules.Comparer.Equals(PathRules.NormalizeDirectory(running), PathRules.NormalizeDirectory(exePath))
                    || NativeFiles.IsSameFile(running, exePath) == true;
            }
            catch (InvalidOperationException)
            {
                // 調べている間に終了した。
                return false;
            }
            catch (Win32Exception)
            {
                // 権限の都合で exe の場所を調べられない。どの版か分からないので、安全側に倒して「起動中」とみなす。
                return true;
            }
        }
    }
}

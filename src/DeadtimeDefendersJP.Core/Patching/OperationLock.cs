using System;
using System.Text;
using System.Threading;

namespace DeadtimeDefendersJP.Core.Patching
{
    /// <summary>
    /// 1 つのゲームフォルダに対する操作（適用・元に戻す・修復）を、同時に 1 つだけにするための排他。
    ///
    /// パッチツールを 2 つ同時に起動したり、画面とコマンドラインで同時に操作したりすると、
    /// 片方が書いている途中のファイルをもう片方が消すなどして、どちらの記録とも合わない状態になりうる。
    /// ゲームのルートのパスから作った名前付き Mutex で、操作の間だけ排他する。
    /// Mutex はそれを取ったスレッドで解放する必要があるため、取得から <see cref="Dispose"/> までは同じスレッドで行うこと。
    /// </summary>
    public sealed class OperationLock : IDisposable
    {
        /// <summary>Mutex の名前の先頭。同じログオンセッションの中だけで共有される名前空間（Local）を使う。</summary>
        private const string NamePrefix = @"Local\DeadtimeDefendersJP-";

        /// <summary>取得した Mutex。</summary>
        private readonly Mutex _mutex;

        /// <summary>解放済みか（二重に解放しないため）。</summary>
        private bool _released;

        private OperationLock(Mutex mutex)
        {
            _mutex = mutex;
        }

        /// <summary>
        /// 指定したゲームフォルダの排他を取る。別の操作が実行中なら待たずに <see cref="PatchException"/>。
        /// </summary>
        /// <param name="gameRoot">ゲームのルートフォルダ。</param>
        public static OperationLock Acquire(string gameRoot)
        {
            string name = NameFor(gameRoot);
            Mutex mutex;
            try
            {
                mutex = new Mutex(false, name);
            }
            catch (UnauthorizedAccessException ex)
            {
                // 管理者として実行中の別のパッチツールが作った Mutex は、管理者でないプロセスからは開けない。
                // 開けないこと自体が「別の操作が実行中」を意味する。
                throw Busy(ex);
            }
            catch (WaitHandleCannotBeOpenedException ex)
            {
                // 同じ名前で、Mutex ではない別の種類のオブジェクト（イベントなど）が作られている。
                // このツールが作ることはなく、排他を取れないので、何も変えずに「実行中」として止める
                // （想定外の例外のまま伝えると、画面では理由の分からない「予期しないエラー」になる）。
                throw Busy(ex);
            }

            bool acquired;
            try
            {
                acquired = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                // 前に操作していたパッチツールが、解放せずに終了した（強制終了など）。所有はこちらに移っている。
                // 中断された操作の結果は、続く状態の確認（適用記録と実際のファイルの照合）で判断される。
                acquired = true;
            }

            if (!acquired)
            {
                mutex.Dispose();
                throw Busy(null);
            }

            return new OperationLock(mutex);
        }

        /// <summary>排他を解放する。</summary>
        public void Dispose()
        {
            if (_released)
            {
                return;
            }

            _released = true;
            _mutex.ReleaseMutex();
            _mutex.Dispose();
        }

        /// <summary>
        /// ゲームのルートのパスから Mutex の名前を作る。
        /// パスの大文字小文字・末尾の区切り・「\\?\」の有無の違いで別の名前にならないよう正規化する。
        /// さらにフォルダが今あれば、ジャンクションやシンボリックリンク・subst をたどった最終的な場所にそろえる
        /// （別の書き方のパスで起動した 2 つのパッチツールが、同じフォルダを同時に操作しないようにするため）。
        /// フォルダが無い・開けない場合は、正規化だけで名前を作る。名前に使えない文字を避けるため、ハッシュにする。
        /// </summary>
        public static string NameFor(string gameRoot)
        {
            string finalPath = NativeFiles.TryGetFinalPath(gameRoot) ?? gameRoot;
            string normalized = PathRules.NormalizeDirectory(finalPath).ToUpperInvariant();
            return NamePrefix + Hashing.Sha256Hex(Encoding.UTF8.GetBytes(normalized));
        }

        /// <summary>別の操作が実行中であることを伝える例外を作る。</summary>
        private static PatchException Busy(Exception? innerException)
        {
            const string message = "別のパッチツールが、このゲームフォルダを処理中です。その処理が終わってから、もう一度実行してください。";
            return innerException == null ? new PatchException(message) : new PatchException(message, innerException);
        }
    }
}

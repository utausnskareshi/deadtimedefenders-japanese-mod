using System;

namespace DeadtimeDefendersJP.Core
{
    /// <summary>
    /// 適用・復元を続けられない事情を、利用者にそのまま見せられる日本語メッセージで伝える例外。
    /// </summary>
    public sealed class PatchException : Exception
    {
        /// <summary>利用者向けのメッセージだけで作る。</summary>
        public PatchException(string message)
            : base(message)
        {
        }

        /// <summary>利用者向けのメッセージと、原因になった例外から作る。</summary>
        public PatchException(string message, Exception innerException)
            : base(message, innerException)
        {
        }

        /// <summary>
        /// 書き込み権限が無いことが原因か。true のとき、管理者として実行し直せば成功する可能性がある。
        /// </summary>
        public bool RequiresElevation { get; private set; }

        /// <summary>権限不足が原因の例外を作る。</summary>
        public static PatchException AccessDenied(string message, Exception innerException)
        {
            return new PatchException(message, innerException) { RequiresElevation = true };
        }
    }
}

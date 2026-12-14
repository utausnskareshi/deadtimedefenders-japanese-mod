using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using DeadtimeDefendersJP.Core.Presentation;

namespace DeadtimeDefendersJP.PatcherApp
{
    /// <summary>管理者として起動し直す処理。</summary>
    internal static class Elevation
    {
        /// <summary>利用者が UAC の確認で「いいえ」を選んだときのエラーコード。</summary>
        private const int ErrorCancelled = 1223;

        /// <summary>
        /// このツールが既に管理者として実行されているか。
        /// 管理者でも書き込めない場合（ファイルが使用中、読み取り専用など）に、意味の無い再起動を勧めないために使う。
        /// </summary>
        public static bool IsElevated()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        /// <summary>
        /// このツールを管理者として起動し直す（UAC の確認が表示される）。
        /// 検出済みのゲームのフォルダを内部用の引数で渡す（UAC で別のアカウントの資格情報を入力すると、
        /// そのアカウントの設定を読むことになり、起動し直した側で探し直すと見つからないことがあるため）。
        /// </summary>
        /// <param name="gameRoot">起動し直す前に検出したゲームのフォルダ。</param>
        /// <returns>起動できたら true。利用者が取り消した場合は false。</returns>
        public static bool TryRestartElevated(string gameRoot)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = ExecutablePath(),
                Arguments = CommandLine.FormatElevatedRoot(gameRoot),
                UseShellExecute = true,
                Verb = "runas",
            };

            try
            {
                using (Process.Start(startInfo))
                {
                    return true;
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
            {
                return false;
            }
        }

        /// <summary>
        /// このツールの exe のフルパス。
        /// Application.ExecutablePath は URI から作られ、フォルダ名に「%41」のような並びがあると別のパスになるため、
        /// 読み込まれたファイルの場所（Assembly.Location）を使う（exe 1 つの配布なので、exe 自身の場所になる）。
        /// </summary>
        private static string ExecutablePath()
        {
            return typeof(Elevation).Assembly.Location;
        }
    }

    /// <summary>コンソールへの接続と、Windows の終了を待たせる理由の表示に使う Windows API。</summary>
    internal static class NativeMethods
    {
        private const int AttachParentProcess = -1;
        private const int StdOutputHandle = -11;
        private const int StdErrorHandle = -12;

        /// <summary>GetFileType の結果: ディスク上のファイル。</summary>
        private const int FileTypeDisk = 1;

        /// <summary>GetFileType の結果: パイプ（「| findstr」など）。</summary>
        private const int FileTypePipe = 3;

        /// <summary>指定したプロセスのコンソールに接続する Windows API（-1 で起動元のプロセス）。</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachConsole(int processId);

        /// <summary>標準入出力のハンドルを返す Windows API。</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int standardHandle);

        /// <summary>標準入出力のハンドルを差し替える Windows API。</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetStdHandle(int standardHandle, IntPtr handle);

        /// <summary>ハンドルの種類（ファイル・コンソール・パイプなど）を返す Windows API。</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern int GetFileType(IntPtr handle);

        /// <summary>Windows の終了を待たせている理由を登録する Windows API。</summary>
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShutdownBlockReasonCreate(IntPtr windowHandle, string reason);

        /// <summary>Windows の終了を待たせている理由を取り消す Windows API。</summary>
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShutdownBlockReasonDestroy(IntPtr windowHandle);

        /// <summary>
        /// 起動元（コマンドプロンプトや PowerShell）のコンソールに接続する。
        /// このツールは画面アプリとしてビルドしているため、接続しないと文字を出力できない。
        ///
        /// 起動元が出力をファイルやパイプにつないでいる場合（cmd の「&gt; out.txt」「| findstr」など）、
        /// コンソールに接続すると標準出力・標準エラーがコンソールに置き換わり、出力がファイルやパイプに届かなくなる。
        /// そのため接続する前のハンドルを控え、ファイルかパイプだったものは、接続した後に元に戻す。
        /// 戻せなかった場合は、今までどおりコンソールに出る（出力そのものは失われない）。
        /// </summary>
        /// <returns>接続できたら true。起動元にコンソールが無い場合（エクスプローラーやショートカットから起動など）は false。</returns>
        public static bool AttachToParentConsole()
        {
            IntPtr output = RedirectedHandle(StdOutputHandle);
            IntPtr error = RedirectedHandle(StdErrorHandle);
            if (!AttachConsole(AttachParentProcess))
            {
                return false;
            }

            if (output != IntPtr.Zero)
            {
                SetStdHandle(StdOutputHandle, output);
            }

            if (error != IntPtr.Zero)
            {
                SetStdHandle(StdErrorHandle, error);
            }

            return true;
        }

        /// <summary>
        /// 標準出力・標準エラーが、起動元によってファイルかパイプにつながれていれば、そのハンドルを返す。
        /// つながれていない（ハンドルが無い、コンソールなど）場合は IntPtr.Zero。
        /// </summary>
        private static IntPtr RedirectedHandle(int standardHandle)
        {
            IntPtr handle = GetStdHandle(standardHandle);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                return IntPtr.Zero;
            }

            int type = GetFileType(handle);
            return type == FileTypeDisk || type == FileTypePipe ? handle : IntPtr.Zero;
        }

        /// <summary>
        /// 標準出力の行き先があるか（起動元がファイルやパイプに出力をつないでいるか）。
        /// コンソールに接続できなくても行き先があれば、出力はそこへ届く（自動化した手順で出力を受け取る場合）。
        /// </summary>
        public static bool HasStandardOutput()
        {
            IntPtr handle = GetStdHandle(StdOutputHandle);
            return handle != IntPtr.Zero && handle != new IntPtr(-1);
        }

        /// <summary>
        /// Windows の終了やサインアウトを待ってもらうときに表示される理由を登録する。
        /// 登録できなかった場合は理由（Win32 のエラーコード）を返す（終了を待たせること自体は、閉じる要求を断ることで行う）。
        /// </summary>
        /// <returns>登録できたら null、できなければ理由の文。</returns>
        public static string? BlockShutdown(IntPtr windowHandle, string reason)
        {
            return ShutdownBlockReasonCreate(windowHandle, reason) ? null : new Win32Exception(Marshal.GetLastWin32Error()).Message;
        }

        /// <summary>
        /// <see cref="BlockShutdown"/> で登録した理由を取り消す。
        /// </summary>
        /// <returns>取り消せたら null、できなければ理由の文。</returns>
        public static string? AllowShutdown(IntPtr windowHandle)
        {
            return ShutdownBlockReasonDestroy(windowHandle) ? null : new Win32Exception(Marshal.GetLastWin32Error()).Message;
        }
    }
}

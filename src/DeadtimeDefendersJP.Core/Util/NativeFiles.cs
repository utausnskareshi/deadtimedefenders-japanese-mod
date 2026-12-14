using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DeadtimeDefendersJP.Core
{
    /// <summary>
    /// .NET Framework の API では扱えないファイル操作（ファイルの同一性、リンクをたどった最終的なパス、
    /// 属性を変えない削除）を、Windows API で行う。
    ///
    /// どの関数も、Windows API が使えない場合（古い Windows、対応していないファイルシステム、権限が足りないなど）は
    /// 例外にせず「できなかった」「分からない」を返す。呼び出し側は、その場合に従来の方法へ戻る。
    /// </summary>
    internal static class NativeFiles
    {
        /// <summary>CreateFile のアクセス権: 削除。</summary>
        private const uint AccessDelete = 0x00010000;

        /// <summary>CreateFile のアクセス権: 属性の読み取り。</summary>
        private const uint AccessReadAttributes = 0x0080;

        /// <summary>CreateFile の共有モード: 読み取り・書き込み・削除をすべて許す（他のプロセスの邪魔をしない）。</summary>
        private const uint ShareAll = 0x00000001 | 0x00000002 | 0x00000004;

        /// <summary>CreateFile の作成方法: 既にあるものだけを開く。</summary>
        private const uint OpenExisting = 3;

        /// <summary>CreateFile のフラグ: フォルダも開けるようにする。</summary>
        private const uint FlagBackupSemantics = 0x02000000;

        /// <summary>CreateFile のフラグ: シンボリックリンクなどをたどらず、リンクそのものを開く。</summary>
        private const uint FlagOpenReparsePoint = 0x00200000;

        /// <summary>SetFileInformationByHandle の情報の種類: FILE_DISPOSITION_INFO_EX（削除の指定）。</summary>
        private const int FileDispositionInfoExClass = 21;

        /// <summary>FILE_DISPOSITION_INFO_EX: 削除する。</summary>
        private const uint DispositionDelete = 0x00000001;

        /// <summary>FILE_DISPOSITION_INFO_EX: 他のプロセスが開いていても、名前をすぐに取り除く。</summary>
        private const uint DispositionPosixSemantics = 0x00000002;

        /// <summary>FILE_DISPOSITION_INFO_EX: 読み取り専用の属性があっても、属性を変えずに削除する。</summary>
        private const uint DispositionIgnoreReadOnly = 0x00000010;

        /// <summary>GetFinalPathNameByHandle の指定: ドライブ文字の形（\\?\C:\...）で返す。</summary>
        private const uint VolumeNameDos = 0x0;

        /// <summary>
        /// ファイルの名前を、ファイルの属性を変えずに削除する（Windows 10 1809 以降の NTFS で使える方法）。
        ///
        /// 読み取り専用のファイルを通常の方法で消すには、先に属性を外す必要がある。しかしハードリンクでは属性が
        /// リンクの間で共有されるため、外すとゲームフォルダの外にある同じファイルの属性まで変わってしまう。
        /// この方法なら、名前だけを取り除き、リンクの先の中身と属性はそのまま残る。
        /// シンボリックリンクの場合は、リンクの先ではなくリンクそのものを削除する。
        /// </summary>
        /// <param name="fullPath">削除するファイルのフルパス。</param>
        /// <returns>削除できたら true。この方法を使えない・失敗した場合は false（呼び出し側が通常の方法で削除し、理由付きの例外を得る）。</returns>
        public static bool TryDeleteIgnoringReadOnly(string fullPath)
        {
            using (SafeFileHandle handle = CreateFile(fullPath, AccessDelete | AccessReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, FlagOpenReparsePoint, IntPtr.Zero))
            {
                if (handle.IsInvalid)
                {
                    return false;
                }

                FileDispositionInfoEx disposition = new FileDispositionInfoEx
                {
                    Flags = DispositionDelete | DispositionPosixSemantics | DispositionIgnoreReadOnly,
                };
                return SetFileInformationByHandle(handle, FileDispositionInfoExClass, ref disposition, (uint)Marshal.SizeOf(typeof(FileDispositionInfoEx)));
            }
        }

        /// <summary>
        /// 2 つのパスが同じファイル（またはフォルダ）を指しているかを、ボリュームのシリアル番号とファイル ID で調べる。
        /// ジャンクション・シンボリックリンク・8.3 形式の短い名前・subst したドライブなど、書き方の違うパスでも同じものと分かる。
        /// </summary>
        /// <returns>同じなら true、違えば false。どちらかを開けない場合は null（分からない）。</returns>
        public static bool? IsSameFile(string leftPath, string rightPath)
        {
            FileIdentity? left = TryGetIdentity(leftPath);
            FileIdentity? right = TryGetIdentity(rightPath);
            if (left == null || right == null)
            {
                return null;
            }

            return left.Value.Equals(right.Value);
        }

        /// <summary>
        /// リンク（ジャンクション・シンボリックリンク）や subst をたどった、最終的なパスを返す（\\?\ で始まる形）。
        /// 開けない場合や、パスとして扱えない場合は null。
        /// </summary>
        public static string? TryGetFinalPath(string path)
        {
            using (SafeFileHandle handle = CreateFile(path, AccessReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, FlagBackupSemantics, IntPtr.Zero))
            {
                if (handle.IsInvalid)
                {
                    return null;
                }

                // 長いパスにも対応できるよう、足りなければ返された長さで取り直す。
                StringBuilder buffer = new StringBuilder(512);
                uint length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, VolumeNameDos);
                if (length >= buffer.Capacity)
                {
                    buffer = new StringBuilder((int)length + 1);
                    length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, VolumeNameDos);
                }

                return length == 0 || length >= buffer.Capacity ? null : buffer.ToString(0, (int)length);
            }
        }

        /// <summary>ファイルを開き、ボリュームのシリアル番号とファイル ID を読む。開けなければ null。</summary>
        private static FileIdentity? TryGetIdentity(string path)
        {
            using (SafeFileHandle handle = CreateFile(path, AccessReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, FlagBackupSemantics, IntPtr.Zero))
            {
                if (handle.IsInvalid || !GetFileInformationByHandle(handle, out ByHandleFileInformation information))
                {
                    return null;
                }

                return new FileIdentity(information.VolumeSerialNumber, information.FileIndexHigh, information.FileIndexLow);
            }
        }

        /// <summary>ファイルを同じものと見分けるための値（ボリュームのシリアル番号とファイル ID）。</summary>
        private struct FileIdentity : IEquatable<FileIdentity>
        {
            private readonly uint _volume;
            private readonly uint _indexHigh;
            private readonly uint _indexLow;

            public FileIdentity(uint volume, uint indexHigh, uint indexLow)
            {
                _volume = volume;
                _indexHigh = indexHigh;
                _indexLow = indexLow;
            }

            public bool Equals(FileIdentity other)
            {
                return _volume == other._volume && _indexHigh == other._indexHigh && _indexLow == other._indexLow;
            }

            public override bool Equals(object? obj)
            {
                return obj is FileIdentity other && Equals(other);
            }

            public override int GetHashCode()
            {
                return unchecked((int)(_volume ^ _indexHigh ^ _indexLow));
            }
        }

        /// <summary>Windows API の FILE_DISPOSITION_INFO_EX。</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct FileDispositionInfoEx
        {
            public uint Flags;
        }

        /// <summary>
        /// Windows API の BY_HANDLE_FILE_INFORMATION（使うのはシリアル番号とファイル ID だけ）。
        /// 日時（FILETIME）は 4 バイト境界に並ぶので、Pack = 4 で 64 ビットの値が 8 バイト境界にずれないようにする。
        /// </summary>
        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct ByHandleFileInformation
        {
            public uint FileAttributes;
            public long CreationTime;
            public long LastAccessTime;
            public long LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        /// <summary>ファイルやフォルダを開く Windows API。</summary>
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(
            string fileName,
            uint desiredAccess,
            uint shareMode,
            IntPtr securityAttributes,
            uint creationDisposition,
            uint flagsAndAttributes,
            IntPtr templateFile);

        /// <summary>開いたファイルの情報（ここでは削除の指定）を設定する Windows API。</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int fileInformationClass, ref FileDispositionInfoEx information, uint bufferSize);

        /// <summary>開いたファイルのシリアル番号やファイル ID などを読む Windows API。</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

        /// <summary>開いたファイルの、リンクをたどった最終的なパスを読む Windows API。</summary>
        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder filePath, uint filePathSize, uint flags);
    }
}

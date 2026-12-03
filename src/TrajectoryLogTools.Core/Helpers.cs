// Helpers.cs - formatting, file and binary helpers.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TrajectoryLogTools.Core
{
    // =============================================================================================
    // Helpers
    // =============================================================================================
    public static class Csv
    {
        public static string Field(string s)
        {
            if (s == null) return "";
            if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }

    public static class Fmt
    {
        // Dates as used in New Zealand: day / month / year, 24-hour time, whatever the PC's settings.
        /// <summary>"20/10/2026"</summary>
        public static string Date(DateTime d) { return d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture); }
        /// <summary>"20/10/2026 14:23"</summary>
        public static string DateTimeMinutes(DateTime d) { return d.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture); }
        /// <summary>"20/10/2026 14:23:18"</summary>
        public static string DateTimeSeconds(DateTime d) { return d.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture); }

        // 7 significant digits = full single-precision resolution, without float noise
        // (e.g. 101.9 rather than 101.899994).
        public static string Num(float v) { return v.ToString("G7", CultureInfo.InvariantCulture); }

        // 9 significant digits always round-trip a float exactly.
        public static string Exact(float v) { return v.ToString("G9", CultureInfo.InvariantCulture); }

        public static string Fixed(double v, int decimals)
        {
            return v.ToString("F" + decimals, CultureInfo.InvariantCulture);
        }

        public static string Clock(double secondsSinceMidnight)
        {
            if (double.IsNaN(secondsSinceMidnight) || secondsSinceMidnight < 0 || secondsSinceMidnight >= 172800) return "";
            return TimeSpan.FromSeconds(secondsSinceMidnight).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
        }
    }

    public static class FileUtil
    {
        /// <summary>Time of day from a "yyyyMMddHHmmss" stamp in the file name (last one wins); see <see cref="LogFinder.TryDateFromName"/>.</summary>
        public static bool TryTimeFromName(string path, out TimeSpan time)
        {
            DateTime d;
            bool found = LogFinder.TryDateFromName(path, out d);
            time = found ? d.TimeOfDay : TimeSpan.Zero;
            return found;
        }

        /// <summary>
        /// Writes an output file directly under its own name, with safeguards, so it works in a folder
        /// where users may create and write files but not rename or delete them (Write without Modify,
        /// as a drop folder is often set up):
        ///   * created only if it doesn't exist, unless <paramref name="overwrite"/> (then replaced in place);
        ///   * locked while being written (no other program can open it until it is complete);
        ///   * written through to the disk / server and flushed before it counts as written;
        ///   * read back and compared byte for byte; if it doesn't read back the same, written again in
        ///     place (that needs only write access) and checked again.
        /// Nothing is ever deleted: on some shares a delete reports success and does nothing, and a
        /// drop folder may not allow it. A file that still doesn't read back the same after the second
        /// write is left where it is (the converter lists it as damaged) and a WriteCheckException says
        /// so. Other failures say which file and which step, in an IOException around the original.
        /// Returns null when the file was checked; a note starting with <see cref="RetriedNote"/> when
        /// it was checked only after the second write; or another note when it couldn't be read back
        /// to check (e.g. no read permission) - written, but unverified.
        /// </summary>
        public static string WriteVerified(string path, byte[] data, bool overwrite)
        {
            string written;
            return WriteVerified(path, data, overwrite, false, out written);
        }

        /// <summary>
        /// As WriteVerified, but when the file doesn't read back the same, the second write goes to a
        /// new file, <paramref name="path"/> with "_2" (or the next free number) before the extension,
        /// instead of over the first: a program that has already picked up the first (and won't pick up
        /// a file again once it has changed) sees a new file. <paramref name="written"/> is the file
        /// that holds the data in the end.
        /// </summary>
        public static string WriteVerifiedNewFileOnRetry(string path, byte[] data, bool overwrite, out string written)
        {
            return WriteVerified(path, data, overwrite, true, out written);
        }

        static string WriteVerified(string path, byte[] data, bool overwrite, bool retryAsNewFile, out string written)
        {
            string full = Path.GetFullPath(path);
            written = full;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            AppLog.Debug("Writing " + data.Length.ToString("N0", CultureInfo.InvariantCulture) + " bytes to " + full + (overwrite ? " (replacing it if it is there)" : " (new file)"));
            Write(full, data, overwrite);

            string unread;
            string first = Check(full, data, out unread);
            if (unread != null) return unread;
            if (first == null)
            {
                AppLog.Debug("Written and read back the same: " + full + " (" + clock.ElapsedMilliseconds + " ms)");
                return null;
            }

            // It didn't read back the same: write it again (in place, or as a new file) and check again.
            string again = retryAsNewFile ? NextNumbered(full) : full;
            AppLog.Warn("Wrote " + full + " but it didn't read back the same (" + first + "); writing it again" +
                        (retryAsNewFile ? " as " + again : ""), null, "File", full);
            Write(again, data, !retryAsNewFile);
            written = again;
            string second = Check(again, data, out unread);
            if (unread != null) return unread;
            if (second == null)
            {
                AppLog.Warn("Written again and read back the same: " + again + " (" + clock.ElapsedMilliseconds + " ms)", null, "File", again);
                return RetriedNote + "1st write read back " + Short(first) + ". " +
                       (retryAsNewFile ? "Written again as " + Path.GetFileName(again) + " and checked: OK." : "Rewritten and checked: OK.");
            }
            AppLog.Warn("Wrote " + again + " but it still didn't read back the same (" + second + "); it is left there, damaged", null, "File", again);
            string both = Short(first) == Short(second) ? "both read back " + Short(second) : "1st read back " + Short(first) + ", 2nd " + Short(second);
            throw new WriteCheckException(again,
                retryAsNewFile
                    ? "Written twice (" + Path.GetFileName(full) + ", " + Path.GetFileName(again) + "); " + both + ". Both left damaged in " + Path.GetDirectoryName(full) + ". Likely a network share problem: retry later."
                    : "Written twice; " + both + ". File left damaged at " + full + ". Likely a network share problem: retry later.",
                first, second);
        }

        /// <summary>"dir\name_2.bin" for "dir\name.bin" and 2: a later attempt at the same output.</summary>
        public static string Numbered(string path, int n)
        {
            return Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + "_" + n.ToString(CultureInfo.InvariantCulture) + Path.GetExtension(path));
        }

        /// <summary>The first of name_2, name_3, ... that doesn't exist yet.</summary>
        public static string NextNumbered(string path)
        {
            for (int n = 2; ; n++)
            {
                string p = Numbered(path, n);
                if (!File.Exists(p)) return p;
            }
        }

        /// <summary>The numbered attempts that exist (name_2, name_3, ... up to the first missing one), in order.</summary>
        public static List<string> ExistingNumbered(string path)
        {
            var list = new List<string>();
            for (int n = 2; ; n++)
            {
                string p = Numbered(path, n);
                if (!File.Exists(p)) return list;
                list.Add(p);
            }
        }

        /// <summary>Tests only: what the read-back check reads (e.g. zeros the first time), on this thread.</summary>
        [ThreadStatic] internal static Func<string, byte[]> ReadBackForTests;

        /// <summary>The start of WriteVerified's note when the file was checked only after a second write.</summary>
        public const string RetriedNote = "Retried: ";

        static void Write(string full, byte[] data, bool overwrite)
        {
            string dir = Path.GetDirectoryName(full);
            string step = "create the folder " + dir;
            try
            {
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                step = overwrite ? "create (or replace) " + full : "create " + full + " (it must not exist yet)";
                using (var f = new FileStream(full, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None,
                                              81920, FileOptions.WriteThrough))
                {
                    step = "write " + data.Length.ToString("N0", CultureInfo.InvariantCulture) + " bytes to " + full;
                    f.Write(data, 0, data.Length);
                    step = "flush " + full + " to the disk";
                    f.Flush(true);
                }
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                bool partial = (step.StartsWith("write", StringComparison.Ordinal) || step.StartsWith("flush", StringComparison.Ordinal)) && File.Exists(full);
                throw new IOException("Could not write " + full + " (while trying to " + step + "): " + ex.Message +
                                      (partial ? " A partial file may be left there; convert it again to replace it." : ""), ex);
            }
        }

        /// <summary>
        /// Reads the file back: null when it is the same as <paramref name="data"/>, otherwise what was
        /// read (see <see cref="DescribeDifference"/>). <paramref name="unread"/> is set (and null
        /// returned) when it can't be read back at all.
        /// </summary>
        static string Check(string full, byte[] data, out string unread)
        {
            unread = null;
            byte[] back;
            try { back = ReadBackForTests != null ? ReadBackForTests(full) : File.ReadAllBytes(full); }
            catch (Exception ex) when (IsFileError(ex))
            {
                unread = "Written, but it could not be read back to check it (" + ex.GetType().Name + ": " + ex.Message + "): " + full;
                AppLog.Warn(unread, ex, "File", full);
                return null;
            }
            return DescribeDifference(data, back);
        }

        /// <summary>
        /// Null when <paramref name="read"/> is the same as <paramref name="written"/>; otherwise what
        /// was read, e.g. "all 7,545,722 bytes read back as zeros" or "12 of 7,545,722 bytes differ
        /// (bytes 4,096 to 4,107); written 56 4F 53 54 …, read 00 00 00 00 …".
        /// </summary>
        public static string DescribeDifference(byte[] written, byte[] read)
        {
            if (read.Length == written.Length && BytesEqual(read, written)) return null;
            var inv = CultureInfo.InvariantCulture;
            int n = Math.Min(read.Length, written.Length);
            int first = -1, last = -1, count = 0;
            for (int i = 0; i < n; i++)
                if (read[i] != written[i]) { if (first < 0) first = i; last = i; count++; }
            bool zeros = read.Length > 0 && read.All(b => b == 0);
            string size = read.Length == written.Length ? "" : read.Length.ToString("N0", inv) + " bytes read, " + written.Length.ToString("N0", inv) + " written; ";
            if (zeros) return size + "all " + read.Length.ToString("N0", inv) + " bytes read back as zeros";
            if (first < 0) return size.TrimEnd(' ', ';');   // same as far as both go, different length
            Func<byte[], string> hex = b => string.Join(" ", b.Skip(first).Take(8).Select(x => x.ToString("X2", inv))) + " …";
            return size + count.ToString("N0", inv) + " of " + written.Length.ToString("N0", inv) + " bytes differ (bytes " +
                   first.ToString("N0", inv) + " to " + last.ToString("N0", inv) + "); written " + hex(written) + ", read " + hex(read);
        }

        /// <summary>"as zeros", "short", or "differently": what a difference was, in a word or two.</summary>
        static string Short(string difference)
        {
            if (difference.Contains("as zeros")) return "as zeros";
            if (difference.Contains("bytes read,")) return "a different size";
            return "differently";
        }

        static bool BytesEqual(byte[] a, byte[] b)
        {
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>The whole file, or an IOException that names the file (and what it is) around the original.</summary>
        public static byte[] ReadAll(string path, string what = "the file")
        {
            try { return File.ReadAllBytes(path); }
            catch (Exception ex) when (IsFileError(ex))
            {
                throw new IOException("Could not read " + what + " " + path + ": " + ex.Message, ex);
            }
        }

        /// <summary>Writes text (replacing the file), or an IOException that names the file (and what it is) around the original.</summary>
        public static void WriteText(string path, string text, Encoding encoding, string what = "the file")
        {
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, text, encoding);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                throw new IOException("Could not write " + what + " " + path + ": " + ex.Message, ex);
            }
        }

        /// <summary>A file or folder problem (not found, access denied, in use, ...).</summary>
        public static bool IsFileError(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is NotSupportedException;
        }
    }

    public static class BinUtil
    {
        public static string UpToNull(string s)
        {
            int z = s.IndexOf('\0');
            return z >= 0 ? s.Substring(0, z) : s;
        }

        public static int ReadInt(byte[] b, ref int p)
        {
            int v = b[p] | (b[p + 1] << 8) | (b[p + 2] << 16) | (b[p + 3] << 24);
            p += 4;
            return v;
        }

        public static void WriteInt(byte[] b, ref int p, int v)
        {
            b[p] = (byte)v; b[p + 1] = (byte)(v >> 8); b[p + 2] = (byte)(v >> 16); b[p + 3] = (byte)(v >> 24);
            p += 4;
        }

        public static void WriteFloat(byte[] b, int p, float v)
        {
            byte[] f = BitConverter.GetBytes(v);
            if (!BitConverter.IsLittleEndian) Array.Reverse(f);
            Buffer.BlockCopy(f, 0, b, p, 4);
        }

        public static float ReadFloat(byte[] b, int p)
        {
            if (BitConverter.IsLittleEndian) return BitConverter.ToSingle(b, p);
            var r = new[] { b[p + 3], b[p + 2], b[p + 1], b[p] };
            return BitConverter.ToSingle(r, 0);
        }

        // The spec says "zero terminated Unicode string"; logs in the field use 8-bit text.
        // UTF-16LE is detected (and preserved on write) in case a writer uses it.
        public static string ReadString(byte[] b, int offset, int length, out bool wide)
        {
            wide = length >= 4 && b[offset] != 0 && b[offset + 1] == 0 && b[offset + 2] != 0 && b[offset + 3] == 0;
            string s = wide ? Encoding.Unicode.GetString(b, offset, length)
                            : Encoding.UTF8.GetString(b, offset, length);
            int z = s.IndexOf('\0');
            return (z >= 0 ? s.Substring(0, z) : s).Trim();
        }

        public static void WriteString(byte[] b, int offset, int length, string value, bool wide)
        {
            Array.Clear(b, offset, length);
            byte[] bytes = wide ? Encoding.Unicode.GetBytes(value) : Encoding.UTF8.GetBytes(value);   // UTF-8 = ASCII for plain text
            Buffer.BlockCopy(bytes, 0, b, offset, Math.Min(bytes.Length, length - (wide ? 2 : 1)));
        }
    }

    /// <summary>
    /// A file was written (twice) but didn't read back the same. The file is left where it is
    /// (nothing is deleted); <see cref="Exception.Message"/> says so in a sentence or two.
    /// </summary>
    public sealed class WriteCheckException : IOException
    {
        public string FilePath { get; }
        /// <summary>What the first and the second read-back were (see FileUtil.DescribeDifference).</summary>
        public string FirstDifference { get; }
        public string SecondDifference { get; }
        public WriteCheckException(string path, string message, string first, string second) : base(message)
        {
            FilePath = path; FirstDifference = first; SecondDifference = second;
        }
    }
}

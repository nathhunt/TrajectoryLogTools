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
        /// Writes an output file so that it only ever appears under its own name complete and checked
        /// (an atomic write): a program watching the folder (e.g. Mobius) never sees it half-written.
        ///   * The data goes to a temporary file in the same folder, ".name.writing-xxxxxxxx.tmp" (hidden
        ///     on Linux, not a .bin, so a watcher looking for logs ignores it), locked while being written
        ///     and written through to the disk / server and flushed.
        ///   * The temporary file is read back and compared byte for byte; if it doesn't read back the
        ///     same, it is written again and checked again (the watcher still sees nothing).
        ///   * Only then is it renamed to the real name, which happens in one step. An existing file is
        ///     replaced only if <paramref name="overwrite"/>; otherwise the rename fails if one appeared.
        /// Renaming and removing the temporary file need Modify permission on the folder; without it
        /// the error says so. The temporary file is removed when anything fails, so nothing is left
        /// half-written under either name. A second write that still doesn't read back the same is a
        /// WriteCheckException (nothing saved under the real name); other failures say which file and
        /// which step, in an IOException around the original. Returns null when the file was checked;
        /// a note starting with <see cref="RetriedNote"/> when it was checked only after the second
        /// write; or another note when it couldn't be read back to check (no read permission) - saved,
        /// but unverified.
        /// </summary>
        public static string WriteVerified(string path, byte[] data, bool overwrite)
        {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            try { if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir); }
            catch (Exception ex) when (IsFileError(ex)) { throw new IOException("Could not write " + full + " (while trying to create the folder " + dir + "): " + ex.Message, ex); }
            if (!overwrite && File.Exists(full)) throw new IOException("Output exists (use --overwrite): " + full);

            string temp = TempFor(full);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            AppLog.Debug("Writing " + data.Length.ToString("N0", CultureInfo.InvariantCulture) + " bytes to " + temp + ", then renaming it to " + full +
                         (overwrite ? " (replacing it if it is there)" : " (new file)"));
            try
            {
                Write(temp, data, false);
                string unread, note = null;
                string first = Check(temp, data, out unread);
                if (unread == null && first != null)
                {
                    // It didn't read back the same: write the temporary file again (nobody sees it) and check again.
                    AppLog.Warn("Wrote " + temp + " but it didn't read back the same (" + first + "); writing it again", null, "File", full);
                    Write(temp, data, true);
                    string second = Check(temp, data, out unread);
                    if (unread == null && second != null)
                    {
                        AppLog.Warn("Wrote " + temp + " again but it still didn't read back the same (" + second + "); nothing saved as " + full, null, "File", full);
                        string both = Short(first) == Short(second) ? "both read back " + Short(second) : "1st read back " + Short(first) + ", 2nd " + Short(second);
                        throw new WriteCheckException(full, "Written twice; " + both + ". Nothing saved as " + Path.GetFileName(full) +
                                                            ". Likely a network share problem: retry later.", first, second);
                    }
                    if (unread == null) note = RetriedNote + "1st write read back " + Short(first) + ". Rewritten and checked: OK.";
                }
                if (unread != null) note = unread;

                Rename(temp, full, overwrite);
                if (new FileInfo(full).Length != data.Length)
                    throw new IOException("Renamed " + temp + " to " + full + " but it is " + new FileInfo(full).Length.ToString("N0", CultureInfo.InvariantCulture) +
                                          " bytes, not " + data.Length.ToString("N0", CultureInfo.InvariantCulture) + ".");
                if (note == null) AppLog.Debug("Written, read back the same and renamed: " + full + " (" + clock.ElapsedMilliseconds + " ms)");
                else if (note.StartsWith(RetriedNote, StringComparison.Ordinal))
                    AppLog.Warn("Written again, read back the same and renamed: " + full + " (" + clock.ElapsedMilliseconds + " ms)", null, "File", full);
                return note;
            }
            finally { RemoveTemp(temp); }
        }

        /// <summary>The temporary file for <paramref name="full"/>: ".name.writing-xxxxxxxx.tmp" in the same folder.</summary>
        static string TempFor(string full)
        {
            return Path.Combine(Path.GetDirectoryName(full) ?? "", "." + Path.GetFileNameWithoutExtension(full) + ".writing-" +
                                Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
        }

        /// <summary>True for a converter / exporter temporary file (".name.writing-xxxxxxxx.tmp").</summary>
        public static bool IsTempFile(string path)
        {
            string n = Path.GetFileName(path) ?? "";
            return n.StartsWith(".", StringComparison.Ordinal) && n.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) && n.Contains(".writing-");
        }

        static void Rename(string temp, string full, bool overwrite)
        {
            try
            {
#if NETFRAMEWORK
                if (overwrite && File.Exists(full)) File.Replace(temp, full, null, true);   // swaps in one step
                else File.Move(temp, full);
#else
                File.Move(temp, full, overwrite);
#endif
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                bool denied = ex is UnauthorizedAccessException || (ex.HResult & 0xFFFF) == 5;
                // Windows refuses to rename over a file that another program has open with "access denied",
                // the same as for a missing permission: tell the two apart, so "in use" isn't reported as
                // a permission problem.
                if (denied && overwrite && File.Exists(full) && OpenElsewhere(full))
                    throw new IOException("Could not replace " + full + ": it is open in another program (e.g. being read). " +
                                          "It was left as it was; retry when it is closed. (Windows: " + ex.Message + ")", SharingViolation);
                throw new IOException("Could not rename " + temp + " to " + full + ": " + ex.Message +
                                      (denied ? " Renaming needs Modify permission on the folder." :
                                       !overwrite && File.Exists(full) ? " A file of that name appeared meanwhile." : ""), ex);
            }
        }

        const int SharingViolation = unchecked((int)0x80070020);   // Windows error 32: in use by another process

        /// <summary>
        /// True when another program has the file open: opening it with no sharing at all fails then,
        /// whatever that program shares (only reads; nothing is changed).
        /// </summary>
        static bool OpenElsewhere(string path)
        {
            try { using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) { } return false; }
            catch (IOException ex) { return FailureText.IsInUse(ex); }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>Removes the temporary file if it is still there (after a failure); logs if it can't.</summary>
        static void RemoveTemp(string temp)
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) { AppLog.Warn("Couldn't remove the temporary file " + temp + " (it can be deleted)", ex, "File", temp); return; }
            if (File.Exists(temp)) AppLog.Warn("The temporary file " + temp + " is still there after removing it (it can be deleted)", null, "File", temp);
        }

        /// <summary>"dir\name_2.bin" for "dir\name.bin" and 2: a numbered copy, as version 1.1.4 wrote for a redo.</summary>
        public static string Numbered(string path, int n)
        {
            return Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + "_" + n.ToString(CultureInfo.InvariantCulture) + Path.GetExtension(path));
        }

        /// <summary>
        /// The numbered copies that exist (name_2, name_3, ... up to the first missing one), in order:
        /// version 1.1.4 wrote a redo as one; they still count as converted.
        /// </summary>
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
                throw new IOException("Could not write " + full + " (while trying to " + step + "): " + ex.Message, ex);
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

        /// <summary>
        /// Writes text, replacing the file, the same way as every other output (WriteVerified: a temporary
        /// file, read back and checked, then renamed), or an IOException that names the file (and what it
        /// is) around the original. A byte order mark is written when <paramref name="encoding"/> has one.
        /// </summary>
        public static void WriteText(string path, string text, Encoding encoding, string what = "the file")
        {
            byte[] bom = encoding.GetPreamble();
            byte[] body = encoding.GetBytes(text);
            byte[] data = new byte[bom.Length + body.Length];
            Buffer.BlockCopy(bom, 0, data, 0, bom.Length);
            Buffer.BlockCopy(body, 0, data, bom.Length, body.Length);
            try { WriteVerified(path, data, true); }
            catch (Exception ex) when (IsFileError(ex) && !(ex is WriteCheckException))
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
    /// A file was written (twice) but didn't read back the same, so nothing was saved under its name;
    /// <see cref="Exception.Message"/> says so in a sentence or two.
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

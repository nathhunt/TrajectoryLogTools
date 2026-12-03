// V4Batch.cs - what the v4.0 converter app does: take the logs found in a folder (or one file),
// work out which of them to convert to v4.0 and where each goes, then convert them one by one.
//
// Every log goes to the same output folder, under its own file name. A log is not converted when:
//   * it is not a v5.1 log (already v4.0, or not a trajectory log);
//   * its v4.0 file is already in the output folder (unless overwrite); a file there that is damaged
//     (shorter than its header says, or unreadable: a write that failed part-way) is reported as such;
//   * another log in the list has the same file name (from a subfolder): only the first is converted;
//   * the output folder is the log's own folder (the v4.0 file would replace the original);
//   * it is a kV imaging (CBCT) log, unless asked to include them (LogHeader.IsKvImaging).
// One file chosen on its own is converted even when it is a CBCT log (flagged, not refused).
// Only the v4.0 log is written (no CSV, time-axis file or run log), always the same way:
//   machine specifier TrueBeam (0), serial number removed, couch axes kept, and nothing else in the
//   header changed (patient, plan, field names, metadata are copied as they are).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TrajectoryLogTools.Core
{
    public enum V4BatchState
    {
        /// <summary>Will be (or was) converted.</summary>
        Convert,
        /// <summary>The v4.0 file is already in the output folder.</summary>
        AlreadyConverted,
        /// <summary>Not a v5.1 log (e.g. already v4.0).</summary>
        NotV51,
        /// <summary>The header can't be read.</summary>
        Unreadable,
        /// <summary>Another log in the list has the same file name.</summary>
        DuplicateName,
        /// <summary>The output folder is the log's own folder.</summary>
        SameFolder,
        /// <summary>A kV imaging (CBCT) log, left out.</summary>
        Imaging,
        /// <summary>
        /// Its file in the output folder is open in another program, so it can't be checked: left out
        /// for now (not called damaged: a file that is only in use must not be written again).
        /// </summary>
        OutputInUse,
        /// <summary>
        /// The output folder holds a damaged (incomplete or unreadable) file under this log's name:
        /// it will be converted again as a new numbered file (name_2.bin, ...), leaving the damaged one
        /// where it is (Replace isn't needed).
        /// </summary>
        DamagedOutput,
    }

    public sealed class V4BatchItem
    {
        public string Path { get; set; }
        public string FileName { get { return System.IO.Path.GetFileName(Path); } }
        /// <summary>Folder relative to the folder searched ("" = top level, or a single file).</summary>
        public string RelativeDir { get; set; } = "";
        public DateTime Date { get; set; }
        public string Version { get; set; } = "";
        public string PlanName { get; set; }
        public string PatientId { get; set; }
        public string FieldsText { get; set; } = "";
        public string OutputPath { get; set; }
        public V4BatchState State { get; set; }
        /// <summary>Why it is not converted, in a few words ("" when it is).</summary>
        public string Reason { get; set; } = "";
        public bool WillConvert { get { return State == V4BatchState.Convert || State == V4BatchState.DamagedOutput; } }
        /// <summary>After Convert: why it failed, in a few words ("read-back mismatch", "access denied", ...); "" if it didn't.</summary>
        public string FailReason { get; set; } = "";
        /// <summary>After Convert: the full message of the failure, or of a second write that was needed ("" if neither).</summary>
        public string Detail { get; set; } = "";
        /// <summary>After Convert: written, but checked only after a second write.</summary>
        public bool Retried { get; set; }
        /// <summary>After Convert: the file that holds the v4.0 log (OutputPath, or a numbered one such as name_2.bin).</summary>
        public string WrittenPath { get; set; } = "";
        /// <summary>When listing: the good v4.0 file already there (OutputPath, or a numbered one such as name_2.bin).</summary>
        public string ExistingOutput { get; set; } = "";
        /// <summary>A kV imaging (CBCT) log (whether or not it is left out).</summary>
        public bool IsKvImaging { get; set; }
    }

    public static class V4Batch
    {
        /// <summary>
        /// The plan for the logs found (in their order), all going to <paramref name="outputFolder"/>.
        /// kV imaging (CBCT) logs are left out unless <paramref name="includeImaging"/>.
        /// </summary>
        public static List<V4BatchItem> Plan(IEnumerable<LogFile> logs, string outputFolder, bool overwrite, bool includeImaging = false)
        {
            var result = new List<V4BatchItem>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (LogFile f in logs)
            {
                V4BatchItem item = Describe(f.FullPath, outputFolder, overwrite);
                item.RelativeDir = f.RelativeDir ?? "";
                item.Date = f.Date;
                if (item.IsKvImaging && !includeImaging && item.State != V4BatchState.Unreadable)
                {
                    item.State = V4BatchState.Imaging;
                    item.Reason = "kV imaging (CBCT) log";
                }
                if (item.State == V4BatchState.Convert || item.State == V4BatchState.AlreadyConverted || item.State == V4BatchState.DamagedOutput)
                {
                    if (!names.Add(item.FileName))
                    {
                        item.State = V4BatchState.DuplicateName;
                        item.Reason = "same file name as another log in the list";
                    }
                }
                result.Add(item);
            }
            if (AppLog.DebugEnabled)
                AppLog.Debug("Plan for " + result.Count + " log(s) to " + (string.IsNullOrEmpty(outputFolder) ? "(no output folder)" : outputFolder) +
                             (overwrite ? ", replacing" : "") + (includeImaging ? ", kV imaging logs included" : ""),
                             result.Select(i => "  " + i.State + (i.Reason.Length > 0 ? " (" + i.Reason + ")" : "") + ", v" + i.Version + (i.IsKvImaging ? ", kV imaging" : "") + ": " + i.Path));
            return result;
        }

        /// <summary>
        /// The plan for files chosen one by one (each once, in date order), all going to
        /// <paramref name="outputFolder"/>. They are not filtered (kV imaging logs are converted too: they
        /// were picked), but two with the same file name still can't both go to one folder. When they come
        /// from more than one folder, each shows its folder relative to the folder they share.
        /// </summary>
        public static List<V4BatchItem> PlanFiles(IEnumerable<string> paths, string outputFolder, bool overwrite)
        {
            List<LogFile> files = (paths ?? Enumerable.Empty<string>())
                .Select(p => System.IO.Path.GetFullPath(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(p => LogFinder.Describe(p, null))
                .OrderBy(f => f.Date).ThenBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase)
                .ToList();
            List<string> dirs = files.Select(f => System.IO.Path.GetDirectoryName(f.FullPath)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dirs.Count > 1)
            {
                string root = CommonFolder(dirs);
                foreach (LogFile f in files)
                {
                    string dir = System.IO.Path.GetDirectoryName(f.FullPath);
                    f.RelativeDir = root == null ? dir : LogFinder.RelativePath(root, dir);
                }
            }
            return Plan(files, outputFolder, overwrite, includeImaging: true);
        }

        /// <summary>The deepest folder all of <paramref name="dirs"/> are in (null: none, e.g. different drives).</summary>
        static string CommonFolder(List<string> dirs)
        {
            char[] seps = { System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar };
            List<string[]> parts = dirs.Select(d => d.TrimEnd(seps).Split(seps)).ToList();
            int n = 0;
            while (parts.All(x => x.Length > n) && parts.All(x => string.Equals(x[n], parts[0][n], StringComparison.OrdinalIgnoreCase))) n++;
            if (n == 0) return null;
            string common = string.Join(System.IO.Path.DirectorySeparatorChar.ToString(), parts[0].Take(n));
            if (common.Length == 0 || common.EndsWith(":")) common += System.IO.Path.DirectorySeparatorChar;   // "/" or "C:\"
            return common;
        }

        /// <summary>The plan for one file.</summary>
        public static V4BatchItem PlanOne(string path, string outputFolder, bool overwrite)
        {
            V4BatchItem item = Describe(path, outputFolder, overwrite);
            LogFile f = LogFinder.Describe(path, null);
            item.Date = f.Date;
            return item;
        }

        static V4BatchItem Describe(string path, string outputFolder, bool overwrite)
        {
            var item = new V4BatchItem { Path = System.IO.Path.GetFullPath(path) };
            item.OutputPath = System.IO.Path.Combine(outputFolder ?? "", item.FileName);
            LogHeader h;
            try { h = LogHeader.Read(item.Path); }
            catch (Exception ex)
            {
                item.State = V4BatchState.Unreadable;
                item.Reason = "can't be read: " + ex.Message;
                AppLog.Warn("Left out of the list, its header can't be read: " + item.Path, ex, "Log", item.Path);
                return item;
            }
            item.Version = h.Version;
            item.PlanName = h.PlanName;
            item.PatientId = h.PatientId;
            item.FieldsText = h.FieldsText;
            item.IsKvImaging = h.IsKvImaging;
            if (h.Version != "5.1")
            {
                item.State = V4BatchState.NotV51;
                item.Reason = "already v" + h.Version;
            }
            else if (LogFinder.PathEquals(System.IO.Path.GetDirectoryName(item.Path), System.IO.Path.GetFullPath(outputFolder ?? ".")))
            {
                item.State = V4BatchState.SameFolder;
                item.Reason = "the output folder is this log's own folder";
            }
            else if (!overwrite)
            {
                // the log's file and any later attempts at it (name_2.bin, name_3.bin, ...): converted if any is whole
                var tried = new List<string>();
                if (File.Exists(item.OutputPath)) tried.Add(item.OutputPath);
                tried.AddRange(FileUtil.ExistingNumbered(item.OutputPath));
                string good = null, damage = null, busy = null;
                foreach (string t in Enumerable.Reverse(tried))   // the latest attempt first
                {
                    bool inUse;
                    string d = Damage(t, out inUse);
                    if (inUse) { if (busy == null) busy = t; continue; }
                    if (d == null) { good = t; break; }
                    if (damage == null) damage = d;
                }
                if (good == null && busy != null)
                {
                    item.State = V4BatchState.OutputInUse;
                    item.ExistingOutput = busy;
                    item.Reason = "in use in the output folder (" + System.IO.Path.GetFileName(busy) + " is open in another program): can't check it, try again later";
                }
                else if (good != null)
                {
                    item.State = V4BatchState.AlreadyConverted;
                    item.ExistingOutput = good;
                    item.Reason = "already in the output folder" + (LogFinder.PathEquals(good, item.OutputPath) ? "" : " (as " + System.IO.Path.GetFileName(good) + ")");
                }
                else if (tried.Count > 0)
                {
                    item.State = V4BatchState.DamagedOutput;
                    item.Reason = "damaged in the output folder (" + damage + "): it will be converted again as " + System.IO.Path.GetFileName(FileUtil.NextNumbered(item.OutputPath));
                    AppLog.Warn("A damaged v4.0 file is in the output folder: " + tried[tried.Count - 1] + " (" + damage + ")", null, "Log", item.Path, "Target", item.OutputPath);
                }
                else item.State = V4BatchState.Convert;
            }
            else item.State = V4BatchState.Convert;
            return item;
        }

        /// <summary>
        /// Why the output file already there is not a good conversion, or null: its header can't be read,
        /// or it is shorter or longer than its header says (a write that failed part-way). The header and
        /// length are checked, not every byte, so a long list stays quick.
        /// </summary>
        /// <summary>
        /// Null when the v4.0 file already in the output folder is whole, otherwise what is wrong:
        /// no "VOSTL" signature (not a log), a size other than its header says (cut short, or too
        /// long), or a checksum (CRC) that doesn't match its contents (corrupted anywhere in it).
        /// The checksum needs the whole file, so its result is kept per file for the session and
        /// reused while the file's size and time are unchanged (a refresh doesn't read them all again).
        /// </summary>
        static string Damage(string output) { bool inUse; return Damage(output, out inUse); }

        /// <summary>
        /// As Damage; <paramref name="inUse"/> is set (and null returned) when the file is open in another
        /// program and can't be read just now: that says nothing about the file, so it isn't damage.
        /// </summary>
        static string Damage(string output, out bool inUse)
        {
            inUse = false;
            try
            {
                LogHeader h = LogHeader.Read(output);
                if (!h.IsComplete)
                    return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:N0} of the {1:N0} bytes its header says", h.FileLength, h.ExpectedLength);
                return ChecksumProblem(output);
            }
            catch (Exception ex) when (FailureText.IsInUse(ex)) { inUse = true; return null; }
            catch (Exception ex) { return "can't be read: " + ex.Message; }
        }


        sealed class Checked { public long Length; public DateTime Written; public string Problem; }
        static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Checked> CheckedFiles =
            new System.Collections.Concurrent.ConcurrentDictionary<string, Checked>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Null when the file's checksum (CRC, its last 2 bytes) matches its contents; otherwise what is wrong.</summary>
        static string ChecksumProblem(string path)
        {
            var fi = new FileInfo(path);
            Checked c;
            if (CheckedFiles.TryGetValue(fi.FullName, out c) && c.Length == fi.Length && c.Written == fi.LastWriteTimeUtc) return c.Problem;
            byte[] b = File.ReadAllBytes(fi.FullName);
            string problem = null;
            if (b.Length < TrajectoryLog.CrcBytes) problem = "too short for a checksum";
            else
            {
                ushort stored = (ushort)(b[b.Length - 2] | (b[b.Length - 1] << 8));
                if (Crc16.Detect(b, b.Length - TrajectoryLog.CrcBytes, stored) == null) problem = "its checksum doesn't match its contents";
            }
            AppLog.Debug("Checksum of " + fi.FullName + ": " + (problem ?? "OK"));
            CheckedFiles[fi.FullName] = new Checked { Length = fi.Length, Written = fi.LastWriteTimeUtc, Problem = problem };
            return problem;
        }

        /// <summary>Tests only: forget the checksums kept for this session.</summary>
        internal static void ForgetChecksums() { CheckedFiles.Clear(); }

        /// <summary>The converter's fixed v4.0 options: TrueBeam, serial number removed, couch axes kept, nothing else.</summary>
        public static ExportOptions Options(bool overwrite)
        {
            return new ExportOptions
            {
                ToV4 = true, ToCsv = false, FullCsv = false, Dump = false, TimeCsv = false,
                Machine = 0, KeepSerial = false, NewSerial = null, KeepCouch = true,
                Overwrite = overwrite,
                RetryAsNewFile = true,
            };
        }

        /// <summary>
        /// Converts one log of the plan to v4.0 in its output folder (see <see cref="Options"/>); nothing
        /// else is written. When the file already there is damaged (DamagedOutput) it is left, and the log
        /// is written as a new file (name_2.bin, then name_3.bin, ...), which a program that picked up
        /// the damaged one sees as new; a write that doesn't read back the same is written again as a
        /// new file too. Sets the item's FailReason, Detail, Retried and WrittenPath; once converted,
        /// the item is AlreadyConverted (ticking it again won't write another copy).
        /// </summary>
        /// <summary>
        /// Converts a log that failed again, deciding as a new listing would: the output folder is
        /// checked first, so a good file there now (e.g. another copy of the app finished it meanwhile)
        /// is skipped rather than replaced (unless <paramref name="overwrite"/>), a damaged one is redone
        /// as a new numbered file, and one in use is reported as in use. Otherwise as Convert.
        /// </summary>
        public static ExportOutcome Retry(V4BatchItem item, bool overwrite, List<string> lines)
        {
            if (string.IsNullOrEmpty(item.OutputPath)) return Convert(item, overwrite, lines);   // fails: no output folder
            V4BatchItem now = Describe(item.Path, System.IO.Path.GetDirectoryName(item.OutputPath), overwrite);
            item.State = now.State;
            item.Reason = now.Reason;
            item.ExistingOutput = now.ExistingOutput;
            if (item.WillConvert) return Convert(item, overwrite, lines);
            item.Retried = false; item.WrittenPath = "";
            if (item.State == V4BatchState.AlreadyConverted)
            {
                item.FailReason = ""; item.Detail = "";
                lines?.Add("SKIP " + item.FileName + ": " + item.Reason);
                return ExportOutcome.Skipped;
            }
            item.FailReason = item.State == V4BatchState.OutputInUse ? "file in use"
                            : item.State == V4BatchState.Unreadable ? "log can't be read" : "can't be converted";
            item.Detail = "Not converted again: " + item.Reason;
            lines?.Add("FAIL " + item.FileName + ": " + item.Reason);
            return ExportOutcome.Failed;
        }

        public static ExportOutcome Convert(V4BatchItem item, bool overwrite, List<string> lines)
        {
            item.FailReason = ""; item.Detail = ""; item.Retried = false; item.WrittenPath = "";
            if (string.IsNullOrEmpty(item.OutputPath))
            {
                lines?.Add("FAIL " + item.FileName + ": no output folder chosen");
                item.FailReason = "no output folder"; item.Detail = "No output folder was chosen.";
                return ExportOutcome.Failed;
            }
            // A damaged file already there (one this program may have picked up) stays; the log is
            // written as a new file (name_2.bin, ...), which a program watching the folder will see.
            string target = item.State == V4BatchState.DamagedOutput ? FileUtil.NextNumbered(item.OutputPath) : item.OutputPath;
            ExportOptions o = Options(overwrite);
            o.OutputFileName = System.IO.Path.GetFileName(target);
            var errors = new List<Exception>();
            var mine = new List<string>();
            ExportOutcome outcome;
            using (AppLog.Scope("Convert to v4.0", "Log", item.Path, "Target", target, "Replace an existing file", overwrite))
                outcome = Exporter.Run(item.Path, System.IO.Path.GetDirectoryName(item.OutputPath), o, mine, errors);
            lines?.AddRange(mine);
            string ok = mine.FirstOrDefault(l => l.StartsWith("OK", StringComparison.Ordinal));
            int arrow = ok == null ? -1 : ok.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow > 0) item.WrittenPath = ok.Substring(arrow + 4).Trim();
            string retried = mine.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("NOTE: " + FileUtil.RetriedNote, StringComparison.Ordinal));
            if (retried != null)
            {
                item.Retried = true;
                item.Detail = retried.Substring(("NOTE: " + FileUtil.RetriedNote).Length);
            }
            if (outcome == ExportOutcome.Done)
            {
                item.State = V4BatchState.AlreadyConverted;
                item.ExistingOutput = item.WrittenPath.Length > 0 ? item.WrittenPath : target;
                item.Reason = "already in the output folder" + (LogFinder.PathEquals(item.ExistingOutput, item.OutputPath) ? "" : " (as " + System.IO.Path.GetFileName(item.ExistingOutput) + ")");
            }
            if (outcome == ExportOutcome.Failed)
            {
                Exception ex = errors.FirstOrDefault();
                item.FailReason = ex != null ? FailureText.Short(ex) : "see the app log";
                item.Detail = ex != null ? ex.Message : mine.FirstOrDefault(l => l.StartsWith("FAIL", StringComparison.Ordinal)) ?? "";
                // It left a damaged file behind: converting it again (in this session too) writes a new one.
                bool busy;
                if (item.State == V4BatchState.Convert && File.Exists(item.OutputPath) && Damage(item.OutputPath, out busy) != null && !busy)
                {
                    item.State = V4BatchState.DamagedOutput;
                    item.Reason = "damaged in the output folder (the last conversion failed): it will be converted again as " +
                                  System.IO.Path.GetFileName(FileUtil.NextNumbered(item.OutputPath));
                }
            }
            return outcome;
        }
    }
}

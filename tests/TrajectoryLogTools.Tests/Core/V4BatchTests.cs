using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TrajectoryLogTools.Core;
using Xunit;

namespace TrajectoryLogTools.Tests
{
    /// <summary>The v4.0 converter app's plan and conversion.</summary>
    public class V4BatchTests
    {
        [Fact]
        public void Plan_ConvertsV51_SkipsTheRestWithAReason()
        {
            using (var dir = new TempDir())
            {
                string inDir = dir.Sub("in"), outDir = dir.Sub("out");
                dir.Write("in/A_20261020081500.bin", LogBuilder.V51().Build());
                dir.Write("in/B_20261020091500.bin", LogBuilder.V40().Build());                      // already v4.0
                dir.Write("in/C_20261020101500.bin", LogBuilder.V51().Build());
                dir.Write("out/C_20261020101500.bin", LogBuilder.V40().Build());                     // already converted
                dir.Write("in/sub/A_20261020081500.bin", LogBuilder.V51().Build());                  // same name in a subfolder
                File.WriteAllBytes(Path.Combine(inDir, "D_20261020111500.bin"), new byte[10]);       // not a log
                var found = LogFinder.Find(new FindSettings { FolderMode = true, Input = inDir, IncludeSubfolders = true });
                var plan = V4Batch.Plan(found, outDir, overwrite: false).ToDictionary(i => i.RelativeDir + "/" + i.FileName);

                Assert.Equal(V4BatchState.Convert, plan["/A_20261020081500.bin"].State);
                Assert.Equal(Path.Combine(outDir, "A_20261020081500.bin"), plan["/A_20261020081500.bin"].OutputPath);
                Assert.Equal("PAT001", plan["/A_20261020081500.bin"].PatientId);
                Assert.Equal(V4BatchState.NotV51, plan["/B_20261020091500.bin"].State);
                Assert.Equal(V4BatchState.AlreadyConverted, plan["/C_20261020101500.bin"].State);
                Assert.Equal(V4BatchState.DuplicateName, plan["sub/A_20261020081500.bin"].State);
                Assert.Equal(V4BatchState.Unreadable, plan["/D_20261020111500.bin"].State);
                Assert.All(plan.Values.Where(i => !i.WillConvert), i => Assert.NotEqual("", i.Reason));

                // with overwrite, the converted one is converted again
                var again = V4Batch.Plan(found, outDir, overwrite: true);
                Assert.Equal(V4BatchState.Convert, again.Single(i => i.RelativeDir == "" && i.FileName.StartsWith("C_")).State);
            }
        }

        /// <summary>A kV CBCT log as Halcyon writes it: no MU, "Energy: 0k", beam KVCBCT_Setup.</summary>
        static LogBuilder Cbct(string energy = "0k", string beam = "KVCBCT_Setup", float mu = 0f, string originalMu = "0", string plan = "RA_kV_CBCT")
        {
            var b = LogBuilder.V51();
            b.Subbeams.Clear();
            b.Subbeams.Add(new Subbeam { ControlPoint = 0, MU = mu, RadTime = 0f, Seq = 0, Name = beam });
            b.Metadata = "Patient ID:\tPAT001\r\nPlan Name:\t" + plan + "\r\nOriginal MU:\t" + originalMu + "\r\nRemaining MU:\t0\r\nEnergy:\t" + energy + "\r\nBeamName:\t" + beam + "\r\n";
            return b;
        }

        static int _n;
        static bool IsCbct(TempDir dir, LogBuilder b) { return LogHeader.Read(dir.Write("log" + (++_n) + ".bin", b.Build())).IsKvImaging; }

        [Fact]
        public void KvImaging_NoMuAndKvEnergyOrCbctName()
        {
            using (var dir = new TempDir())
            {
                Assert.True(IsCbct(dir, Cbct()));
                Assert.True(IsCbct(dir, Cbct(energy: "6X")));                       // a CBCT name, no MU
                Assert.True(IsCbct(dir, Cbct(energy: "100 kV", beam: "Setup", plan: "Pelvis")));    // a kV energy, no MU
                // never a treatment log: it has planned MU
                Assert.False(IsCbct(dir, Cbct(mu: 150f, originalMu: "150")));
                Assert.False(IsCbct(dir, Cbct(originalMu: "150")));
                Assert.False(IsCbct(dir, LogBuilder.V51()));
                // no MU but nothing says kV imaging: not assumed
                Assert.False(IsCbct(dir, Cbct(energy: "6xFFF", beam: "Field 1", plan: "Pelvis")));
            }
        }

        [Fact]
        public void Plan_LeavesOutCbctLogs_UnlessAsked_OneFileIsConverted()
        {
            using (var dir = new TempDir())
            {
                string inDir = dir.Sub("in"), outDir = dir.Sub("out");
                dir.Write("in/A_20261020081500.bin", LogBuilder.V51().Build());
                string cbct = dir.Write("in/CBCT_20261020081000.bin", Cbct().Build());
                var found = LogFinder.Find(new FindSettings { FolderMode = true, Input = inDir });

                var plan = V4Batch.Plan(found, outDir, overwrite: false);
                V4BatchItem c = plan.Single(i => i.FileName.StartsWith("CBCT"));
                Assert.Equal(V4BatchState.Imaging, c.State);
                Assert.Equal("kV imaging (CBCT) log", c.Reason);
                Assert.True(c.IsKvImaging);
                Assert.Equal(V4BatchState.Convert, plan.Single(i => i.FileName.StartsWith("A_")).State);
                Assert.False(plan.Single(i => i.FileName.StartsWith("A_")).IsKvImaging);

                Assert.Equal(V4BatchState.Convert, V4Batch.Plan(found, outDir, false, includeImaging: true).Single(i => i.FileName.StartsWith("CBCT")).State);
                V4BatchItem one = V4Batch.PlanOne(cbct, outDir, false);
                Assert.True(one.WillConvert);
                Assert.True(one.IsKvImaging);
            }
        }

        [Fact]
        public void Plan_DamagedFileInTheOutputFolder_IsReported_ReplaceConvertsAgain()
        {
            using (var dir = new TempDir())
            {
                string log = dir.Write("in/A_20261020081500.bin", LogBuilder.V51().Build());
                string outDir = dir.Sub("out");
                // a good v4.0 file: already converted
                V4BatchItem first = V4Batch.PlanOne(log, outDir, false);
                Assert.Equal(ExportOutcome.Done, V4Batch.Convert(first, false, new List<string>()));
                Assert.Equal(V4BatchState.AlreadyConverted, V4Batch.PlanOne(log, outDir, false).State);

                // cut short, as a write that failed part-way would leave it
                byte[] good = File.ReadAllBytes(first.OutputPath);
                File.WriteAllBytes(first.OutputPath, good.Take(good.Length / 2).ToArray());
                V4BatchItem damaged = V4Batch.PlanOne(log, outDir, false);
                Assert.Equal(V4BatchState.DamagedOutput, damaged.State);
                Assert.Contains("damaged", damaged.Reason);
                Assert.True(damaged.WillConvert);                       // converted again, without Replace

                // not a log at all
                File.WriteAllBytes(first.OutputPath, new byte[] { 1, 2, 3 });
                Assert.Equal(V4BatchState.DamagedOutput, V4Batch.PlanOne(log, outDir, false).State);

                // converted again without Replace: the damaged file is replaced (renamed over), no numbered copy
                V4BatchItem redo = V4Batch.PlanOne(log, outDir, false);
                Assert.Equal(V4BatchState.DamagedOutput, redo.State);
                Assert.EndsWith("it will be converted again, replacing it", redo.Reason);
                Assert.Equal(ExportOutcome.Done, V4Batch.Convert(redo, false, new List<string>()));
                Assert.Equal(first.OutputPath, redo.WrittenPath);
                Assert.Equal(good, File.ReadAllBytes(first.OutputPath));
                Assert.Equal(new[] { first.OutputPath }, Directory.GetFiles(outDir));                // no _2, no temporary file
                Assert.Equal(V4BatchState.AlreadyConverted, redo.State);                          // ticking it again won't write it again
                Assert.Equal(V4BatchState.AlreadyConverted, V4Batch.PlanOne(log, outDir, false).State);

                // a numbered copy written by 1.1.4 still counts as converted, even if the original is damaged
                File.WriteAllBytes(first.OutputPath, new byte[] { 1, 2, 3 });
                string second = Path.Combine(outDir, "A_20261020081500_2.bin");
                File.WriteAllBytes(second, good);
                V4BatchItem listed = V4Batch.PlanOne(log, outDir, false);
                Assert.Equal(V4BatchState.AlreadyConverted, listed.State);
                Assert.Equal(second, listed.ExistingOutput);
                Assert.Equal("already in the output folder (as A_20261020081500_2.bin)", listed.Reason);
                File.Delete(second);

                // Replace: converted again (renamed over the file there), and complete
                V4BatchItem again = V4Batch.PlanOne(log, outDir, true);
                Assert.Equal(V4BatchState.Convert, again.State);
                Assert.Equal(ExportOutcome.Done, V4Batch.Convert(again, true, new List<string>()));
                Assert.Equal(good, File.ReadAllBytes(first.OutputPath));
                Assert.True(LogHeader.Read(first.OutputPath).IsComplete);
            }
        }

        [Fact]
        public void PlanFiles_ChosenFiles_FromSeveralFolders_EachOnce_InDateOrder()
        {
            using (var dir = new TempDir())
            {
                string outDir = dir.Sub("out");
                // full paths, as PlanFiles gives them ("ward/day2" would keep its "/" on Windows and not compare equal)
                string b = Path.GetFullPath(dir.Write("ward/day2/B_20261021091500.bin", LogBuilder.V51().Build()));
                string a = Path.GetFullPath(dir.Write("ward/day1/A_20261020081500.bin", LogBuilder.V51().Build()));
                string same = Path.GetFullPath(dir.Write("ward/day2/A_20261020081500.bin", LogBuilder.V51().Build()));   // same name as a
                string cbct = Path.GetFullPath(dir.Write("ward/day1/CBCT_20261020081000.bin", Cbct().Build()));
                string v4 = Path.GetFullPath(dir.Write("ward/day1/C_20261020101500.bin", LogBuilder.V40().Build()));

                var plan = V4Batch.PlanFiles(new[] { b, a, same, cbct, v4, b }, outDir, overwrite: false);

                Assert.Equal(5, plan.Count);                                                 // b given twice: listed once
                Assert.Equal(plan.OrderBy(i => i.Date).Select(i => i.Path), plan.Select(i => i.Path));
                Assert.Equal(V4BatchState.Convert, plan.Single(i => i.Path == b).State);
                Assert.Equal(V4BatchState.Convert, plan.Single(i => i.Path == a).State);
                Assert.Equal(V4BatchState.DuplicateName, plan.Single(i => i.Path == same).State);   // can't both go to out/
                Assert.Equal(V4BatchState.Convert, plan.Single(i => i.Path == cbct).State);         // chosen, so not left out
                Assert.Equal(V4BatchState.NotV51, plan.Single(i => i.Path == v4).State);
                // each shows its folder relative to the folder they share
                Assert.Equal("day1", plan.Single(i => i.Path == a).RelativeDir);
                Assert.Equal("day2", plan.Single(i => i.Path == b).RelativeDir);
                Assert.True(plan.All(i => i.OutputPath == Path.Combine(outDir, i.FileName)));

                // all from one folder: no folder shown
                Assert.True(V4Batch.PlanFiles(new[] { a, cbct }, outDir, false).All(i => i.RelativeDir == ""));
                Assert.Empty(V4Batch.PlanFiles(new string[0], outDir, false));
            }
        }

        [Fact]
        public void Convert_ReadBackWrong_RetriedOnce_OrFailsWithShortReason()
        {
            using (var dir = new TempDir())
            {
                string log = dir.Write("in/A.bin", LogBuilder.V51().Build());
                string outDir = dir.Sub("out");
                int reads = 0;
                FileUtil.ReadBackForTests = p => ++reads == 1 ? new byte[new FileInfo(p).Length] : File.ReadAllBytes(p);
                try
                {
                    V4BatchItem once = V4Batch.PlanOne(log, outDir, false);
                    Assert.Equal(ExportOutcome.Done, V4Batch.Convert(once, false, new List<string>()));
                    Assert.True(once.Retried);
                    Assert.Equal("1st write read back as zeros. Rewritten and checked: OK.", once.Detail);
                    Assert.Equal("", once.FailReason);
                    Assert.Equal(once.OutputPath, once.WrittenPath);                       // under its own name: the retry was of the temporary file
                    Assert.Equal(new[] { once.OutputPath }, Directory.GetFiles(outDir));

                    FileUtil.ReadBackForTests = p => new byte[new FileInfo(p).Length];
                    V4BatchItem twice = V4Batch.PlanOne(log, outDir, true);
                    Assert.Equal(ExportOutcome.Failed, V4Batch.Convert(twice, true, new List<string>()));
                    Assert.Equal("read-back mismatch", twice.FailReason);
                    Assert.Equal("Written twice; both read back as zeros. Nothing saved as A.bin. Likely a network share problem: retry later.", twice.Detail);
                    Assert.Equal(new[] { once.OutputPath }, Directory.GetFiles(outDir));   // the good file from before is untouched, no temporary file
                }
                finally { FileUtil.ReadBackForTests = null; }
            }
        }

        [Fact]
        public void Plan_CorruptedInside_RightSizeAndHeader_FoundByTheChecksum()
        {
            using (var dir = new TempDir())
            {
                string log = dir.Write("in/A_20261020081500.bin", LogBuilder.V51().Build());
                string outDir = dir.Sub("out");
                V4BatchItem first = V4Batch.PlanOne(log, outDir, false);
                Assert.Equal(ExportOutcome.Done, V4Batch.Convert(first, false, new List<string>()));
                Assert.Equal(V4BatchState.AlreadyConverted, V4Batch.PlanOne(log, outDir, false).State);

                // one byte changed in the data: same size, same header
                byte[] b = File.ReadAllBytes(first.OutputPath);
                b[b.Length - 10] ^= 0xFF;
                File.WriteAllBytes(first.OutputPath, b);
                File.SetLastWriteTimeUtc(first.OutputPath, DateTime.UtcNow.AddMinutes(1));   // a new time: checked again
                Assert.True(LogHeader.Read(first.OutputPath).IsComplete);
                V4BatchItem damaged = V4Batch.PlanOne(log, outDir, false);
                Assert.Equal(V4BatchState.DamagedOutput, damaged.State);
                Assert.Contains("checksum doesn't match", damaged.Reason);

                // converted again: whole, and the checksum matches
                Assert.Equal(ExportOutcome.Done, V4Batch.Convert(damaged, false, new List<string>()));
                Assert.Equal(V4BatchState.AlreadyConverted, V4Batch.PlanOne(log, outDir, false).State);
            }
        }

        [Fact]
        public void OutputInUse_IsNotDamage_RetryAfterwardsWritesTheSameFile_NoNumberedCopy()
        {
            using (var dir = new TempDir())
            {
                string log = dir.Write("in/A_20261020081500.bin", LogBuilder.V51().Build());
                string outDir = dir.Sub("out");
                V4BatchItem first = V4Batch.PlanOne(log, outDir, false);
                Assert.Equal(ExportOutcome.Done, V4Batch.Convert(first, false, new List<string>()));
                V4Batch.ForgetChecksums();

                using (new FileStream(first.OutputPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))   // another program has it open
                {
                    // listed: in use, not damaged, and not ticked
                    V4BatchItem listed = V4Batch.PlanOne(log, outDir, false);
                    Assert.Equal(V4BatchState.OutputInUse, listed.State);
                    Assert.False(listed.WillConvert);

                    // with Replace: on Windows, renaming over a file another program has open fails (file in use),
                    // and it is NOT marked damaged. (Linux allows the rename, so there it simply succeeds.)
                    V4BatchItem replace = V4Batch.PlanOne(log, outDir, true);
                    ExportOutcome result = V4Batch.Convert(replace, true, new List<string>());
                    if (OperatingSystem.IsWindows())
                    {
                        Assert.Equal(ExportOutcome.Failed, result);
                        Assert.Equal("file in use", replace.FailReason);
                        Assert.Equal(V4BatchState.Convert, replace.State);
                    }
                    else Assert.Equal(ExportOutcome.Done, result);
                    Assert.DoesNotContain(Directory.GetFiles(outDir), FileUtil.IsTempFile);   // no temporary file left either way

                    // released below; then the retry writes the same file again, no _2
                    first = replace;
                }
                Assert.Equal(ExportOutcome.Done, V4Batch.Convert(first, true, new List<string>()));
                Assert.Equal(first.OutputPath, first.WrittenPath);
                Assert.False(File.Exists(Path.Combine(outDir, "A_20261020081500_2.bin")));
                Assert.Equal(V4BatchState.AlreadyConverted, V4Batch.PlanOne(log, outDir, false).State);
            }
        }

        // ---- from PR #19 (aba9a94, 4710232), adapted to atomic writes ----

        [Fact]
        public void Retry_ChecksTheOutputFolderAgain_AGoodFileThereIsNotReplaced()
        {
            using (var dir = new TempDir())
            {
                string log = dir.Write("in/A_20261020081500.bin", LogBuilder.V51().Build());
                string outDir = dir.Sub("out");
                V4BatchItem failed = V4Batch.PlanOne(log, outDir, false);   // listed to convert; say it then failed (file in use)
                Assert.Equal(V4BatchState.Convert, failed.State);

                // meanwhile another copy of the app wrote it, and a program may have picked it up
                Assert.Equal(ExportOutcome.Done, V4Batch.Convert(V4Batch.PlanOne(log, outDir, false), false, new List<string>()));
                DateTime written = DateTime.UtcNow.AddHours(-1);
                File.SetLastWriteTimeUtc(failed.OutputPath, written);

                var lines = new List<string>();
                Assert.Equal(ExportOutcome.Skipped, V4Batch.Retry(failed, false, lines));
                Assert.Equal(written, File.GetLastWriteTimeUtc(failed.OutputPath));   // not rewritten
                Assert.Equal("SKIP A_20261020081500.bin: already in the output folder", lines.Single());
                Assert.Equal(V4BatchState.AlreadyConverted, failed.State);

                // only with Replace (the user's choice) is it written again
                Assert.Equal(ExportOutcome.Done, V4Batch.Retry(failed, true, new List<string>()));
                Assert.NotEqual(written, File.GetLastWriteTimeUtc(failed.OutputPath));
            }
        }

        [Fact]
        public void Retry_ADamagedFileLeftBehind_IsReplaced_InUseIsReported()
        {
            using (var dir = new TempDir())
            {
                string log = dir.Write("in/A_20261020081500.bin", LogBuilder.V51().Build());
                string outDir = dir.Sub("out");
                V4BatchItem failed = V4Batch.PlanOne(log, outDir, false);
                byte[] cut = LogBuilder.V40().Build().Take(300).ToArray();   // damaged
                File.WriteAllBytes(failed.OutputPath, cut);

                Assert.Equal(ExportOutcome.Done, V4Batch.Retry(failed, false, new List<string>()));
                Assert.Equal(failed.OutputPath, failed.WrittenPath);                     // replaced under its own name
                Assert.True(LogHeader.Read(failed.OutputPath).IsComplete);
                Assert.Equal(new[] { failed.OutputPath }, Directory.GetFiles(outDir));   // no numbered copy, no temporary file

                // the file is in use when retried: reported, nothing written
                V4Batch.ForgetChecksums();
                V4BatchItem again = V4Batch.PlanOne(log, outDir, false);
                again.State = V4BatchState.Convert;
                DateTime before = File.GetLastWriteTimeUtc(failed.OutputPath);
                using (new FileStream(failed.OutputPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    var lines = new List<string>();
                    Assert.Equal(ExportOutcome.Failed, V4Batch.Retry(again, false, lines));
                    Assert.Equal("file in use", again.FailReason);
                    Assert.StartsWith("Not converted again: in use in the output folder", again.Detail);
                }
                Assert.Equal(before, File.GetLastWriteTimeUtc(failed.OutputPath));
            }
        }

        [Fact]
        public void ExporterRun_ToldTheV4FileWritten_OnlyWhenItWasWritten()
        {
            using (var dir = new TempDir())
            {
                string log = dir.Write("in/A.bin", LogBuilder.V51().Build());
                string outDir = dir.Sub("out");
                var options = new ExportOptions { ToV4 = true };
                var written = new WrittenFile();
                Assert.Equal(ExportOutcome.Done, Exporter.Run(log, outDir, options, new List<string>(), null, written));
                Assert.Equal(Path.Combine(outDir, "A.bin"), written.Path);
                Assert.Null(written.RetriedNote);

                var notAgain = new WrittenFile();   // it is there now and Replace is off: nothing written
                Assert.Equal(ExportOutcome.Failed, Exporter.Run(log, outDir, options, new List<string>(), null, notAgain));
                Assert.Equal("", notAgain.Path);
            }
        }

        [Fact]
        public void Plan_RefusesTheLogsOwnFolder()
        {
            using (var dir = new TempDir())
            {
                string log = dir.Write("A.bin", LogBuilder.V51().Build());
                Assert.Equal(V4BatchState.SameFolder, V4Batch.PlanOne(log, dir.Path, false).State);
            }
        }

        [Fact]
        public void Convert_WritesOnlyTheV4Log_TrueBeam_SerialRemoved_CouchKept_HeaderUnchanged()
        {
            using (var dir = new TempDir())
            {
                string log = dir.Write("in/A.bin", LogBuilder.V51().Build());
                string outDir = dir.Sub("out");
                V4BatchItem item = V4Batch.PlanOne(log, outDir, false);
                Assert.True(item.WillConvert);
                var lines = new List<string>();
                Assert.Equal(ExportOutcome.Done, V4Batch.Convert(item, false, lines));
                Assert.Equal(new[] { "A.bin" }, Directory.GetFiles(outDir).Select(Path.GetFileName));   // no time-axis file, no run log
                var src = LogBuilder.Parse(File.ReadAllBytes(log));
                var v4 = LogBuilder.Parse(File.ReadAllBytes(item.OutputPath));
                Assert.Equal("4.0", v4.Version);
                Assert.Equal(0, v4.MachineSpecifier);                       // TrueBeam
                Assert.Equal("", v4.MachineSerial);                         // removed
                Assert.Contains(9, v4.AxisIds);                             // couch rotation kept
                Assert.Contains(10, v4.AxisIds);
                Assert.Contains(11, v4.AxisIds);
                Assert.Equal(src.MetaDataText, v4.MetaDataText);            // header details unchanged
                Assert.Equal(src.Subbeams.Select(s => s.Name), v4.Subbeams.Select(s => s.Name));
                // already there: refused without overwrite, replaced with it
                Assert.Equal(V4BatchState.AlreadyConverted, V4Batch.PlanOne(log, outDir, false).State);
                Assert.Equal(ExportOutcome.Done, V4Batch.Convert(V4Batch.PlanOne(log, outDir, true), true, lines));
            }
        }
    }
}

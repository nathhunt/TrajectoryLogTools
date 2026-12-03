using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using TrajectoryLogTools.Core;
using Xunit;

namespace TrajectoryLogTools.Tests
{
    /// <summary>
    /// SAFETY: the converter's v4.0 output must stay byte for byte what the released version wrote.
    /// Each case is a v5.1 log converted the way the converter app does it (list, then convert, then the
    /// file on disk); the SHA-256 of the file written must equal Golden/v4_sha256.txt. Those hashes were
    /// made by the released version 1.1.3 (main at bbfeb3c) running this same test with
    /// TLT_WRITE_V4_GOLDEN set to the file to write (see that file's first line).
    ///
    /// The other tests check that the paths that write a new numbered file (a write that read back
    /// wrong, a damaged file redone) write exactly the same bytes.
    ///
    /// If this fails, the converter's output has changed. Only update Golden/v4_sha256.txt when the
    /// change is intended, has been checked (e.g. the logs analysed by the receiving software), and the
    /// reason is recorded in the commit.
    /// </summary>
    public class V4OutputGoldenTests
    {
        /// <summary>The cases: name and the v5.1 log (deterministic: the same bytes every run).</summary>
        public static IEnumerable<KeyValuePair<string, byte[]>> Cases()
        {
            // simulated deliveries, as the analysis golden tests use (MLC motion, beam holds, interruptions)
            yield return new KeyValuePair<string, byte[]>("vmat_A", GoldenCases.Bin("vmat_A"));
            yield return new KeyValuePair<string, byte[]>("vmat_B", GoldenCases.Bin("vmat_B"));
            yield return new KeyValuePair<string, byte[]>("imrt_51", DeliverySimulator.Build(GoldenCases.Plan("imrt"),
                new SimDelivery { Seed = 3, SnapshotsPerCp = 5, Version = "5.1" }));
            yield return new KeyValuePair<string, byte[]>("imrt_51_holds", DeliverySimulator.Build(GoldenCases.Plan("imrt"),
                new SimDelivery { Seed = 4, SnapshotsPerCp = 4, Version = "5.1", LeafLagCp = 0.07, Interruptions = { Tuple.Create(2, 7.5, 10) } }));
            // a whole v5.1 log as written by the machine: couch axes, serial number, metadata, field names
            yield return new KeyValuePair<string, byte[]>("builder_v51", LogBuilder.V51(40).Build());
        }

        static string Sha256(byte[] b)
        {
            using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(b).Select(x => x.ToString("x2")));
        }

        /// <summary>Converts a case as the converter app does; returns the bytes of the file written.</summary>
        static byte[] Convert(TempDir dir, string name, byte[] log)
        {
            string input = dir.Write("in/" + name + "_20261202083502.bin", log);
            string outDir = dir.Sub("out");
            V4BatchItem item = V4Batch.PlanOne(input, outDir, false);
            Assert.True(item.WillConvert, name + ": " + item.Reason);
            var lines = new List<string>();
            Assert.Equal(ExportOutcome.Done, V4Batch.Convert(item, false, lines));
            return File.ReadAllBytes(item.OutputPath);
        }

        static Dictionary<string, string> Golden()
        {
            return File.ReadAllLines(Path.Combine(GoldenCases.GoldenDir, "v4_sha256.txt"))
                       .Where(l => l.Length > 0 && !l.StartsWith("#")).Select(l => l.Split(' ')).ToDictionary(p => p[0], p => p[1]);
        }

        /// <summary>A write that reads back wrong is written again as name_2.bin: that file must hold exactly the same bytes.</summary>
        [Fact]
        public void RetriedWrite_NumberedFile_IsTheSameBytes()
        {
            var golden = Golden();
            foreach (var c in Cases())
                using (var dir = new TempDir())
                {
                    string input = dir.Write("in/" + c.Key + "_20261202083502.bin", c.Value);
                    string outDir = dir.Sub("out");
                    int reads = 0;
                    FileUtil.ReadBackForTests = p => ++reads == 1 ? new byte[new FileInfo(p).Length] : File.ReadAllBytes(p);   // 1st read-back: zeros
                    try
                    {
                        V4BatchItem item = V4Batch.PlanOne(input, outDir, false);
                        Assert.Equal(ExportOutcome.Done, V4Batch.Convert(item, false, new List<string>()));
                        Assert.True(item.Retried);
                        Assert.EndsWith("_2.bin", item.WrittenPath);
                        Assert.Equal(golden[c.Key], Sha256(File.ReadAllBytes(item.WrittenPath)));
                    }
                    finally { FileUtil.ReadBackForTests = null; }
                }
        }

        /// <summary>A damaged file in the output folder is redone as name_2.bin: that file must hold exactly the same bytes.</summary>
        [Fact]
        public void DamagedOutputRedone_NumberedFile_IsTheSameBytes()
        {
            var golden = Golden();
            foreach (var c in Cases())
                using (var dir = new TempDir())
                {
                    string input = dir.Write("in/" + c.Key + "_20261202083502.bin", c.Value);
                    string outDir = dir.Sub("out");
                    File.WriteAllBytes(Path.Combine(outDir, c.Key + "_20261202083502.bin"), new byte[] { 1, 2, 3 });   // damaged
                    V4BatchItem item = V4Batch.PlanOne(input, outDir, false);
                    Assert.Equal(V4BatchState.DamagedOutput, item.State);
                    Assert.Equal(ExportOutcome.Done, V4Batch.Convert(item, false, new List<string>()));
                    Assert.EndsWith("_2.bin", item.WrittenPath);
                    Assert.Equal(golden[c.Key], Sha256(File.ReadAllBytes(item.WrittenPath)));
                }
        }

        [Fact]
        public void ConverterOutput_IsByteForByte_WhatTheReleasedVersionWrote()
        {
            string write = Environment.GetEnvironmentVariable("TLT_WRITE_V4_GOLDEN");
            var hashes = new List<string>();
            using (var dir = new TempDir())
                foreach (var c in Cases())
                    hashes.Add(c.Key + " " + Sha256(Convert(dir, c.Key, c.Value)));
            if (!string.IsNullOrEmpty(write))
            {
                File.WriteAllLines(write, hashes);
                return;
            }
            var golden = Golden();
            Assert.Equal(golden.Count, hashes.Count);
            foreach (string h in hashes)
            {
                string[] p = h.Split(' ');
                Assert.True(golden.ContainsKey(p[0]), "no golden hash for " + p[0]);
                Assert.True(golden[p[0]] == p[1],
                    "SAFETY: the converter's v4.0 output for '" + p[0] + "' is not byte for byte what the released version wrote " +
                    "(expected " + golden[p[0]] + ", got " + p[1] + "). See V4OutputGoldenTests before changing Golden/v4_sha256.txt.");
            }
        }
    }
}

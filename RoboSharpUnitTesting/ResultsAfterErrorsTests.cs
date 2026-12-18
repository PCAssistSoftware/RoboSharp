using Microsoft.VisualStudio.TestTools.UnitTesting;
using RoboSharp.Results;
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace RoboSharp.UnitTests
{
    /// <summary>
    /// Checks what is reported when files can't be copied, or RoboCopy can't be started
    /// </summary>
    [TestClass]
    public class ResultsAfterErrorsTests
    {
        private const int LockedFileSize = 528;
        private const int GoodFileSize = 1000;

        private string Root { get; set; }
        private string Source => Path.Combine(Root, "Source");

        [TestInitialize]
        public void Initialize()
        {
            Root = Test_Setup.GetNewTempPath();
            Directory.CreateDirectory(Source);
        }

        [TestCleanup]
        public void Cleanup() => Test_Setup.ClearOutTestDestination(Root);

        private RoboCommand CreateJob(string name) => new RoboCommand(Source, Path.Combine(Root, name)) { Name = name };

        /// <summary>
        /// RoboCopy writes 'ERROR: RETRY LIMIT EXCEEDED.' just before the job summary, which must not be read as part of the summary.
        /// </summary>
        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        [DataRow(0, false, false)]
        [DataRow(1, false, false)]
        [DataRow(1, false, true)]
        [DataRow(1, true, false)]
        [DataRow(1, true, true)]
        public async Task LockedFile_StatisticsAreCorrect(int retryCount, bool includeGoodFile, bool noJobHeader)
        {
            string lockedFile = Path.Combine(Source, "Locked.bin");
            File.WriteAllBytes(lockedFile, new byte[LockedFileSize]);
            if (includeGoodFile) File.WriteAllBytes(Path.Combine(Source, "Good.bin"), new byte[GoodFileSize]);

            var cmd = CreateJob("Destination");
            cmd.RetryOptions.RetryCount = retryCount;
            cmd.RetryOptions.RetryWaitTime = 1;
            cmd.LoggingOptions.NoJobHeader = noJobHeader;

            RoboCopyResults results;
            using (File.Open(lockedFile, FileMode.Open, FileAccess.Read, FileShare.None))
                results = await cmd.StartAsync();

            int goodFiles = includeGoodFile ? 1 : 0;
            int goodBytes = includeGoodFile ? GoodFileSize : 0;
            string log = string.Join(Environment.NewLine, results.LogLines);

            Assert.AreEqual(1, results.DirectoriesStatistic.Total, log);
            Assert.AreEqual(0, results.DirectoriesStatistic.Failed, log);

            Assert.AreEqual(1 + goodFiles, results.FilesStatistic.Total, log);
            Assert.AreEqual(goodFiles, results.FilesStatistic.Copied, log);
            Assert.AreEqual(0, results.FilesStatistic.Skipped, log);
            Assert.AreEqual(1, results.FilesStatistic.Failed, log);

            Assert.AreEqual(LockedFileSize + goodBytes, results.BytesStatistic.Total, log);
            Assert.AreEqual(goodBytes, results.BytesStatistic.Copied, log);
            Assert.AreEqual(LockedFileSize, results.BytesStatistic.Failed, log);

            if (!includeGoodFile) Assert.AreEqual(0, results.SpeedStatistic.MegaBytesPerMin, log);
            Assert.IsNotEmpty(results.RoboCopyErrors, log); // Some versions of RoboCopy don't retry a locked file, so the number of errors varies
        }

        /// <summary>
        /// Uses saved RoboCopy output, because not every version of RoboCopy retries a locked file
        /// </summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public void RetryLimitExceeded_IsNotReadAsStatistics(bool enableFileLogging)
        {
            const string separator = "------------------------------------------------------------------------------";
            string[] output =
            {
                "\t    New File  \t\t     528\tLocked.bin",
                "2026/12/18 11:44:05 ERROR 32 (0x00000020) Copying File C:\\Source\\Locked.bin",
                "The process cannot access the file because it is being used by another process.",
                "",
                "ERROR: RETRY LIMIT EXCEEDED.",
                "",
                "",
                separator,
                "",
                "               Total    Copied   Skipped  Mismatch    FAILED    Extras",
                "    Dirs :         1         0         1         0         0         0",
                "   Files :         1         0         0         0         1         0",
                "   Bytes :       528         0         0         0       528         0",
                "   Times :   0:00:02   0:00:00                       0:00:02   0:00:00",
                "   Ended : 18 December 2026 11:44:07",
                "",
            };

            var cmd = CreateJob("Destination");
            cmd.LoggingOptions.NoJobHeader = true;
            cmd.Configuration.EnableFileLogging = enableFileLogging;
            var builder = new ResultsBuilder(cmd, new ProgressEstimator(cmd));
            foreach (string line in output) builder.AddOutput(line);
            var results = builder.BuildResults(8);

            Assert.AreEqual(1, results.DirectoriesStatistic.Total);
            Assert.AreEqual(1, results.DirectoriesStatistic.Skipped);
            Assert.AreEqual(1, results.FilesStatistic.Total);
            Assert.AreEqual(0, results.FilesStatistic.Skipped);
            Assert.AreEqual(1, results.FilesStatistic.Failed);
            Assert.AreEqual(528, results.BytesStatistic.Total);
            Assert.AreEqual(528, results.BytesStatistic.Failed);
            Assert.AreEqual(0, results.SpeedStatistic.MegaBytesPerMin);
            CollectionAssert.Contains(results.LogLines, "ERROR: RETRY LIMIT EXCEEDED."); // still in the log
        }

        /// <summary>
        /// The error is already reported by <see cref="RoboQueue.TaskFaulted"/> and <see cref="RoboQueueResults.JobsWithoutResults"/>,
        /// so it must not also reach <see cref="TaskScheduler.UnobservedTaskException"/>, where error reporting tools treat it as a crash.
        /// </summary>
        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        [DataRow(false, 1)]
        [DataRow(false, 0)]
        [DataRow(true, 1)]
        [DataRow(true, 0)]
        public void QueuedJobThatCannotStart_DoesNotLeaveUnobservedException(bool listOnly, int maxConcurrentJobs)
        {
            CollectTasks(); // so that tasks left by other tests are not counted

            int unobserved = 0;
            void handler(object sender, UnobservedTaskExceptionEventArgs e)
            {
                if (e.Exception.Flatten().InnerExceptions.Any(ex => ex is Win32Exception)) Interlocked.Increment(ref unobserved);
            }

            TaskScheduler.UnobservedTaskException += handler;
            try
            {
                RunQueueWithMissingExe(listOnly, maxConcurrentJobs);
                CollectTasks();
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= handler;
            }
            Assert.AreEqual(0, unobserved);
        }

        // In its own method so that nothing keeps the tasks alive when they are collected
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RunQueueWithMissingExe(bool listOnly, int maxConcurrentJobs)
        {
            var commands = new[] { CreateJob("Bad1"), CreateJob("Good"), CreateJob("Bad2") };
            foreach (var cmd in commands.Where(c => c.Name != "Good"))
                cmd.Configuration.RoboCopyExe = Path.Combine(Root, "DoesNotExist", "robocopy.exe");

            using (var queue = new RoboQueue(commands, maxConcurrentJobs: maxConcurrentJobs))
            {
                int faults = 0;
                queue.TaskFaulted += (o, e) => Interlocked.Increment(ref faults);
                Task.Run(() => listOnly ? queue.StartAll_ListOnly() : queue.StartAll()).GetAwaiter().GetResult();

                var results = listOnly ? queue.GetListResults() : queue.GetRunResults();
                Assert.AreEqual(2, faults);
                Assert.HasCount(1, results.Collection);
                Assert.HasCount(2, results.JobsWithoutResults);
            }
        }

        private static void CollectTasks()
        {
            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(50);
            }
        }
    }
}

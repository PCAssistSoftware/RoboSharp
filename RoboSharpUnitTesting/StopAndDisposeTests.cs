using Microsoft.VisualStudio.TestTools.UnitTesting;
using RoboSharp.Interfaces;
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace RoboSharp.UnitTests
{
    /// <summary>
    /// Checks that the task returned by the Start methods always finishes when a command is stopped, disposed, or unable to start
    /// </summary>
    [TestClass]
    public class StopAndDisposeTests
    {
        private const int FileCount = 4;
        private static string Source;
        private string Destination { get; set; }

        [ClassInitialize]
        public static void CreateSource(TestContext _)
        {
            Source = Test_Setup.GetNewTempPath();
            Directory.CreateDirectory(Source);
            for (int i = 0; i < FileCount; i++)
                File.WriteAllBytes(Path.Combine(Source, $"{i}.bin"), new byte[1024 * 1024]);
        }

        [ClassCleanup]
        public static void DeleteSource() => Directory.Delete(Source, true);

        [TestInitialize]
        public void Initialize() => Destination = Test_Setup.GetNewTempPath();

        [TestCleanup]
        public void Cleanup() => Test_Setup.ClearOutTestDestination(Destination);

        /// <param name="interPacketGap">Slows robocopy down : it waits this many milliseconds after every 64 KB</param>
        private RoboCommand CreateCommand(string name = "Job", int interPacketGap = 1000)
        {
            var cmd = new RoboCommand(Source, Path.Combine(Destination, name)) { Name = name };
            cmd.RetryOptions.RetryCount = 0;
            cmd.CopyOptions.InterPacketGap = interPacketGap;
            return cmd;
        }

        private RoboCommand CreateCommandThatCantStart()
        {
            var cmd = CreateCommand(interPacketGap: 0);
            cmd.Configuration.RoboCopyExe = Path.Combine(Destination, "NotRobocopy.exe");
            return cmd;
        }

        /// <summary> Start the command, and wait until robocopy is copying the first file </summary>
        private static async Task<Task> StartAndWaitForFirstFile(RoboCommand cmd)
        {
            var copying = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            cmd.OnFileProcessed += (o, e) => { if (e.ProcessedFile.FileClassType == FileClassType.File) copying.TrySetResult(null); };
            Task run = cmd.Start();
            await WaitFor(copying.Task);
            return run;
        }

        private static async Task WaitFor(Task task)
        {
            if (await Task.WhenAny(task, Task.Delay(Test_Setup.TestTimeout / 2)) != task) Assert.Fail("The task did not finish");
            await task;
        }

        private static async Task WaitForCopiedFiles(string destination)
        {
            // Robocopy sets the date once the file is complete
            bool IsComplete() => Directory.GetFiles(Source).All(f => File.GetLastWriteTimeUtc(f) == File.GetLastWriteTimeUtc(Path.Combine(destination, Path.GetFileName(f))));
            for (int i = 0; i < 250 && !IsComplete(); i++) await Task.Delay(100);
            Assert.IsTrue(IsComplete(), "Robocopy did not finish copying");
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        [DataRow(true)]
        [DataRow(false)]
        public async Task Dispose_FinishesTheRun(bool waitUntilCopying)
        {
            var cmd = CreateCommand();
            int completed = 0;
            cmd.OnCommandCompleted += (o, e) => completed++;
            Task run = waitUntilCopying ? await StartAndWaitForFirstFile(cmd) : cmd.Start();

            cmd.Dispose();
            await WaitFor(run);

            Assert.IsFalse(cmd.IsRunning);
            Assert.IsTrue(cmd.IsCancelled);
            Assert.IsTrue(cmd.GetResults().Status.WasCancelled);
            Assert.AreEqual(0, completed, "OnCommandCompleted must not be raised after disposing");
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        [DataRow(true)]
        [DataRow(false)]
        public async Task Stop_FinishesTheRun(bool waitUntilCopying)
        {
            var cmd = CreateCommand();
            int completed = 0;
            cmd.OnCommandCompleted += (o, e) => completed++;
            Task run = waitUntilCopying ? await StartAndWaitForFirstFile(cmd) : cmd.Start();

            cmd.Stop();
            cmd.Dispose(); // Must not interfere with the run that is being stopped
            await WaitFor(run);

            Assert.IsFalse(cmd.IsRunning);
            Assert.IsTrue(cmd.IsCancelled);
            Assert.IsTrue(cmd.GetResults().Status.WasCancelled);
            Assert.AreEqual(1, completed);
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        [DataRow(true)]
        [DataRow(false)]
        public async Task Dispose_CanLeaveRobocopyRunning(bool waitUntilCopying)
        {
            var cmd = CreateCommand(interPacketGap: 30);
            cmd.StopIfDisposing = false;
            int completed = 0;
            cmd.OnCommandCompleted += (o, e) => completed++;
            Task run = waitUntilCopying ? await StartAndWaitForFirstFile(cmd) : cmd.Start();

            cmd.Dispose();
            await WaitFor(run);

            Assert.IsFalse(cmd.IsRunning);
            Assert.IsFalse(cmd.IsCancelled);
            Assert.IsNull(cmd.GetResults());
            Assert.AreEqual(0, completed);
            await WaitForCopiedFiles(cmd.CopyOptions.Destination);
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        public async Task StoppedCommand_CanRunAgain()
        {
            var cmd = CreateCommand();
            Task run = cmd.Start();
            cmd.Stop();
            await WaitFor(run);

            cmd.CopyOptions.InterPacketGap = 0;
            await WaitFor(cmd.Start());
            Assert.IsFalse(cmd.IsCancelled);
            Assert.IsTrue(cmd.GetResults().Status.Successful);
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        [DataRow(true)]
        [DataRow(false)]
        public async Task RobocopyMissing_ReportsTheErrorAndCanRunAgain(bool listOnly)
        {
            var cmd = CreateCommandThatCantStart();
            Exception reported = null;
            cmd.TaskFaulted += (o, e) => reported = (Exception)e.ExceptionObject;

            Task run = listOnly ? cmd.Start_ListOnly() : cmd.Start();
            var thrown = await Assert.ThrowsAsync<Exception>(() => WaitFor(run));

            Assert.IsInstanceOfType<System.ComponentModel.Win32Exception>(thrown.GetBaseException());
            Assert.IsInstanceOfType<System.ComponentModel.Win32Exception>(reported?.GetBaseException());
            Assert.IsFalse(cmd.IsRunning);
            Assert.IsFalse(cmd.LoggingOptions.ListOnly);

            cmd.Configuration.RoboCopyExe = new RoboSharpConfiguration().RoboCopyExe;
            await WaitFor(cmd.Start());
            Assert.IsTrue(cmd.GetResults().Status.Successful);
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        public void RobocopyMissing_FinalizerDoesNotThrow()
        {
            RunAndForget();
            // An exception in a finalizer would end the test process
            GC.Collect();
            GC.WaitForPendingFinalizers();

            [MethodImpl(MethodImplOptions.NoInlining)]
            void RunAndForget() => Assert.ThrowsExactly<AggregateException>(() => CreateCommandThatCantStart().Start().Wait());
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        public async Task Queue_ContinuesIfRobocopyIsMissing()
        {
            var queue = new RoboQueue(CreateCommandThatCantStart(), CreateCommand("Good", 0)) { MaxConcurrentJobs = 1 };
            await WaitFor(queue.StartAll());
            Assert.HasCount(1, queue.RunResults.Collection);
            Assert.AreEqual("Good", queue.RunResults[0].JobName);
            Assert.HasCount(1, queue.GetRunResults().JobsWithoutResults);
            Assert.IsInstanceOfType<System.ComponentModel.Win32Exception>(queue.GetRunResults().JobsWithoutResults[0].Exception);
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        [DataRow(true)]
        [DataRow(false)]
        public async Task Queue_DisposeFinishesTheRun(bool stopIfDisposing)
        {
            var first = CreateCommand("First", 30);
            first.StopIfDisposing = stopIfDisposing;
            var second = CreateCommand("Second", 30);
            var copying = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            first.OnFileProcessed += (o, e) => { if (e.ProcessedFile.FileClassType == FileClassType.File) copying.TrySetResult(null); };
            var queue = new RoboQueue(first, second) { MaxConcurrentJobs = 1 };
            Task run = queue.StartAll();
            await WaitFor(copying.Task);

            queue.Dispose();
            await WaitFor(run);

            Assert.IsFalse(queue.IsRunning);
            Assert.IsTrue(queue.WasCancelled);
            Assert.AreEqual(1, queue.JobsStarted);
            Assert.AreEqual(stopIfDisposing, first.IsCancelled);
            Assert.IsFalse(Directory.Exists(second.CopyOptions.Destination), "The second job must not start");
            if (!stopIfDisposing) await WaitForCopiedFiles(first.CopyOptions.Destination);
        }
    }
}

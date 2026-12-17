using Microsoft.VisualStudio.TestTools.UnitTesting;
using RoboSharp.Interfaces;
using RoboSharp.Results;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RoboSharp.UnitTests
{
    /// <summary>
    /// Checks that a <see cref="RoboQueue"/> reports the jobs that did not produce any results
    /// </summary>
    [TestClass]
    public class RoboQueueJobsWithoutResultsTests
    {
        public TestContext TestContext { get; set; }
        private string Destination { get; set; }

        [TestInitialize]
        public void Initialize() => Destination = Test_Setup.GetNewTempPath();

        [TestCleanup]
        public void Cleanup() => Test_Setup.ClearOutTestDestination(Destination);

        private RoboCommand GoodJob(string name) => CreateJob(name, Test_Setup.Source_Standard);
        private RoboCommand MissingSourceJob(string name) => CreateJob(name, Path.Combine(Destination, "DoesNotExist", name));
        private RoboCommand CreateJob(string name, string source)
        {
            var cmd = new RoboCommand(source, Path.Combine(Destination, name)) { Name = name };
            cmd.RetryOptions.RetryCount = 0;
            return cmd;
        }

        private static async Task<RoboQueueResults> Run(RoboQueue queue, bool listOnly)
        {
            _ = listOnly ? await queue.StartAll_ListOnly() : await queue.StartAll();
            return listOnly ? queue.GetListResults() : queue.GetRunResults();
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        [DataRow(false, 1, false)]
        [DataRow(false, 0, false)]
        [DataRow(true, 1, false)]
        [DataRow(true, 0, false)]
        [DataRow(false, 1, true)]
        [DataRow(true, 0, true)]
        public async Task MissingSource_IsReported(bool listOnly, int maxConcurrentJobs, bool subscribeToOnCommandError)
        {
            var queue = new RoboQueue(new IRoboCommand[] { MissingSourceJob("Bad1"), GoodJob("Good"), MissingSourceJob("Bad2") }, maxConcurrentJobs: maxConcurrentJobs);
            int errorEvents = 0;
            if (subscribeToOnCommandError) queue.OnCommandError += (o, e) => errorEvents++;
            RoboQueueResults completedResults = null;
            queue.RunCompleted += (o, e) => completedResults = e.RunResults;

            var results = await Run(queue, listOnly);

            Assert.AreSame(results, completedResults);
            CollectionAssert.AreEquivalent(new[] { "Bad1", "Bad2" }, results.JobsWithoutResults.Select(j => j.Command.Name).ToArray());
            foreach (var job in results.JobsWithoutResults)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(job.Error));
                StringAssert.StartsWith(job.ToString(), job.Command.Name + ": ");
            }

            // Existing behaviour must not change
            Assert.HasCount(1, results.Collection);
            Assert.AreEqual("Good", results[0].JobName);
            Assert.IsTrue(results.Status.AllSuccessful);
            Assert.AreEqual(3, queue.JobsStarted);
            Assert.AreEqual(1, queue.JobsComplete);
            Assert.AreEqual(1, queue.JobsCompletedSuccessfully);
            Assert.AreEqual(subscribeToOnCommandError ? 2 : 0, errorEvents);
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        public async Task SuccessfulJobs_AreNotReported()
        {
            var results = await Run(new RoboQueue(GoodJob("A"), GoodJob("B")), false);
            Assert.HasCount(2, results.Collection);
            Assert.IsEmpty(results.JobsWithoutResults);
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        public async Task EachRunHasItsOwnList()
        {
            var job = MissingSourceJob("Job");
            var queue = new RoboQueue(job);
            var first = await Run(queue, false);
            job.CopyOptions.Source = Test_Setup.Source_Standard;
            var second = await Run(queue, false);

            Assert.HasCount(1, first.JobsWithoutResults);
            Assert.IsEmpty(second.JobsWithoutResults);
            Assert.HasCount(1, second.Collection);
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        public async Task FaultedJob_IsReported()
        {
            var faulted = new FaultingCommand() { Name = "Faulted" };
            var results = await Run(new RoboQueue(faulted, GoodJob("Good")), false);

            Assert.HasCount(1, results.Collection);
            Assert.HasCount(1, results.JobsWithoutResults);
            Assert.AreSame(faulted, results.JobsWithoutResults[0].Command);
            Assert.IsInstanceOfType<IOException>(results.JobsWithoutResults[0].Exception);
            Assert.AreEqual("Faulted: Test fault", results.JobsWithoutResults[0].ToString());
        }

        private class FaultingCommand : RoboCommand
        {
            public override Task Start(string domain = "", string username = "", string password = "") => Task.FromException(new IOException("Test fault"));
        }

        [TestMethod, Timeout(Test_Setup.TestTimeout, CooperativeCancellation = true)]
        [DataRow(false)]
        [DataRow(true)]
        public async Task ErrorOutput_OnlyDiscardsResultsWhenSubscribed(bool subscribeToOnCommandError)
        {
            // Stands in for robocopy : writes to the error stream, then exits
            Directory.CreateDirectory(Destination);
            string exe = Path.Combine(Destination, "WritesError.cmd");
            File.WriteAllText(exe, "@echo Something went wrong 1>&2\r\n@exit /b 0\r\n");
            var job = GoodJob("Job");
            job.Configuration.RoboCopyExe = exe;
            var queue = new RoboQueue(job);
            if (subscribeToOnCommandError) queue.OnCommandError += (o, e) => { };

            var results = await Run(queue, false);

            // RoboCommand itself behaves this way, with or without a queue
            Assert.HasCount(subscribeToOnCommandError ? 0 : 1, results.Collection);
            Assert.HasCount(subscribeToOnCommandError ? 1 : 0, results.JobsWithoutResults);
            if (subscribeToOnCommandError) StringAssert.Contains(results.JobsWithoutResults[0].Error, "Something went wrong");
        }
    }
}

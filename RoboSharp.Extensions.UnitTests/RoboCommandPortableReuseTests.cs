using Microsoft.VisualStudio.TestTools.UnitTesting;
using RoboSharp.Extensions.Helpers;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

#if NET6_0_OR_GREATER

namespace RoboSharp.Extensions.Tests
{
    /// <summary>
    /// Checks that a <see cref="RoboCommandPortable"/> can be started more than once, and that a run always finishes.
    /// </summary>
    [TestClass]
    public class RoboCommandPortableReuseTests
    {
        private static readonly TimeSpan HangTimeout = TimeSpan.FromSeconds(20);
        private string root;
        private string Source => Path.Combine(root, "source");
        private string Destination => Path.Combine(root, "destination");

        [TestInitialize]
        public void CreateSource()
        {
            root = Path.Combine(Path.GetTempPath(), "RoboSharp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(Source, "sub"));
            for (int i = 0; i < 3; i++)
            {
                File.WriteAllText(Path.Combine(Source, $"file{i}.txt"), "test");
                File.WriteAllText(Path.Combine(Source, "sub", $"file{i}.txt"), "test");
            }
        }

        [TestCleanup]
        public void DeleteFiles()
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }

        private RoboCommandPortable GetCommand(IFileCopierFactory factory = null)
        {
            var cmd = new RoboCommandPortable(factory ?? StreamedCopierFactory.DefaultFactory);
            cmd.CopyOptions.Source = Source;
            cmd.CopyOptions.Destination = Destination;
            cmd.CopyOptions.CopySubdirectories = true;
            return cmd;
        }

        private int CopiedFileCount() => Directory.Exists(Destination) ? Directory.GetFiles(Destination, "*", SearchOption.AllDirectories).Length : 0;

        [TestMethod]
        public async Task SecondRun_CopiesFiles()
        {
            var cmd = GetCommand();
            await cmd.StartAsync().WaitAsync(HangTimeout);
            Assert.AreEqual(6, CopiedFileCount());
            Assert.IsFalse(cmd.IsRunning);

            Directory.Delete(Destination, true);
            var results = await cmd.StartAsync().WaitAsync(HangTimeout);
            Assert.AreEqual(6, CopiedFileCount());
            Assert.AreEqual(6, results.FilesStatistic.Copied);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task ListOnly_RestoresOriginalValue(bool original)
        {
            var cmd = GetCommand();
            cmd.LoggingOptions.ListOnly = original;
            await cmd.StartAsync_ListOnly().WaitAsync(HangTimeout);
            Assert.AreEqual(0, CopiedFileCount());
            Assert.AreEqual(original, cmd.LoggingOptions.ListOnly);

            await cmd.StartAsync().WaitAsync(HangTimeout);
            Assert.AreEqual(original ? 0 : 6, CopiedFileCount());
        }

        [TestMethod]
        public async Task RoboQueue_ListOnlyThenCopy()
        {
            using var queue = new RoboQueue();
            queue.AddCommand(GetCommand());
            await queue.StartAll_ListOnly().WaitAsync(HangTimeout);
            Assert.AreEqual(0, CopiedFileCount());
            await queue.StartAll().WaitAsync(HangTimeout);
            Assert.AreEqual(6, CopiedFileCount());
        }

        [TestMethod]
        public async Task RunAfterFailedAuthentication()
        {
            var cmd = GetCommand();
            await cmd.StartAsync().WaitAsync(HangTimeout);
            Directory.Delete(Destination, true);

            int errors = 0;
            cmd.OnCommandError += (o, e) => errors++;
            cmd.CopyOptions.Source = Path.Combine(root, "missing");
            Assert.IsNull(await cmd.StartAsync().WaitAsync(HangTimeout), "Results of the previous run were returned.");
            Assert.AreEqual(1, errors);
            Assert.IsFalse(cmd.IsRunning);

            cmd.CopyOptions.Source = Source;
            await cmd.StartAsync().WaitAsync(HangTimeout);
            Assert.AreEqual(6, CopiedFileCount());
        }

        [TestMethod]
        public async Task FiltersAreReadForEachRun()
        {
            var cmd = GetCommand();
            cmd.CopyOptions.FileFilter = new[] { "file0.txt" };
            cmd.SelectionOptions.ExcludedDirectories.Add("sub");
            await cmd.StartAsync().WaitAsync(HangTimeout);
            Assert.AreEqual(1, CopiedFileCount());

            cmd.CopyOptions.FileFilter = new[] { "*.*" };
            cmd.SelectionOptions.ExcludedDirectories.Clear();
            cmd.SelectionOptions.ExcludedFiles.Add("file2.txt");
            await cmd.StartAsync().WaitAsync(HangTimeout);
            Assert.AreEqual(4, CopiedFileCount());
        }

        [TestMethod]
        public async Task StartWhileRunning_Throws()
        {
            var cmd = GetCommand();
            Task second = null;
            cmd.OnFileProcessed += (o, e) => second ??= cmd.Start();
            await cmd.StartAsync().WaitAsync(HangTimeout);
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => second.WaitAsync(HangTimeout));
            Assert.AreEqual(6, CopiedFileCount());
        }

        [TestMethod]
        public async Task StopThenRunAgain()
        {
            var cmd = GetCommand();
            void Stop(object o, EventArgs e) => cmd.Stop();
            cmd.OnFileProcessed += Stop;
            await Assert.ThrowsAsync<OperationCanceledException>(() => cmd.StartAsync().WaitAsync(HangTimeout));
            Assert.IsTrue(cmd.IsCancelled);
            Assert.IsFalse(cmd.IsRunning);

            cmd.OnFileProcessed -= Stop;
            await cmd.StartAsync().WaitAsync(HangTimeout);
            Assert.IsFalse(cmd.IsCancelled);
            Assert.AreEqual(6, CopiedFileCount());

            cmd.Stop();
            Assert.IsFalse(cmd.IsCancelled, "Stop() must have no effect when the command is not running.");
        }

        [TestMethod]
        public async Task NoCopy_Finishes()
        {
            var cmd = GetCommand();
            cmd.CopyOptions.RemoveFileInformation = true;
            await cmd.StartAsync().WaitAsync(HangTimeout);
            Assert.AreEqual(0, CopiedFileCount());
        }

        /// <summary>Blocks a thread that must be free for captured continuations to run, as calling .Wait() or .Result in a WPF or WinForms application does.</summary>
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void BlockingWait_DoesNotDeadlock(bool move)
        {
            bool finished = false;
            Exception error = null;
            var thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new BlockedContext());
                try
                {
                    var cmd = GetCommand();
                    cmd.CopyOptions.MoveFiles = move;
                    finished = cmd.StartAsync().Wait(HangTimeout);
                }
                catch (Exception e) { error = e; }
            });
            thread.Start();
            thread.Join();
            Assert.IsNull(error, error?.ToString());
            Assert.IsTrue(finished, "The command did not finish.");
            Assert.AreEqual(6, CopiedFileCount());
        }

        /// <summary>Stands in for a user interface thread that is blocked : nothing posted to it is ever run.</summary>
        private sealed class BlockedContext : SynchronizationContext
        {
            public override void Post(SendOrPostCallback d, object state) { }
        }

        [TestMethod]
        public async Task Retries_AreAwaited_AndKeepThreadLimit()
        {
            var factory = new FailingFactory();
            var cmd = GetCommand(factory);
            cmd.CopyOptions.MultiThreadedCopiesCount = 1;
            cmd.RetryOptions.RetryCount = 3;
            cmd.RetryOptions.RetryWaitTime = 0;
            var results = await cmd.StartAsync().WaitAsync(HangTimeout);
            Assert.AreEqual(6, results.FilesStatistic.Failed, "The run ended before all retries had finished.");
            Assert.AreEqual(18, factory.Attempts);
            Assert.AreEqual(1, factory.MaxConcurrent, "More files were copied at once than requested.");
        }

        private sealed class FailingFactory : AbstractFileCopierFactory<FailingCopier>
        {
            public int Attempts, MaxConcurrent;
            private int current;

            public override FailingCopier Create(FileInfo source, FileInfo destination, IDirectoryPair parent) => new FailingCopier(source, destination, parent, this);

            public async Task<bool> Fail()
            {
                Interlocked.Increment(ref Attempts);
                int now = Interlocked.Increment(ref current);
                lock (this) MaxConcurrent = Math.Max(MaxConcurrent, now);
                await Task.Delay(30).ConfigureAwait(false);
                Interlocked.Decrement(ref current);
                throw new IOException("test failure");
            }
        }

        private sealed class FailingCopier : AbstractFileCopier
        {
            private readonly FailingFactory factory;
            public FailingCopier(FileInfo source, FileInfo destination, IDirectoryPair parent, FailingFactory factory) : base(source, destination, parent) => this.factory = factory;
            public override Task<bool> CopyAsync(bool overwrite, CancellationToken token) => factory.Fail();
            public override Task<bool> MoveAsync(bool overwrite, CancellationToken token) => factory.Fail();
            public override void Cancel() { }
            public override void Pause() { }
            public override void Resume() { }
        }
    }
}
#endif

using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;

namespace RoboSharp.Extensions.Tests
{
    /// <summary>
    /// Checks the parts of <see cref="RoboMover"/> that are only used when the source and destination are on the same drive.
    /// </summary>
    [TestClass]
#if NET6_0_OR_GREATER
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
#endif
    public class RoboMoverSameDriveTests
    {
        private static readonly SecurityIdentifier Guests = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null);
        private string root;
        private string Source => Path.Combine(root, "source");
        private string Destination => Path.Combine(root, "destination");

        [TestInitialize]
        public void CreateSource()
        {
            root = Path.Combine(Path.GetTempPath(), "RoboSharp_" + Guid.NewGuid().ToString("N"));
            // "outer" has no files of its own, so it is only created because of the folder inside it
            Directory.CreateDirectory(Path.Combine(Source, "outer", "inner"));
            Directory.CreateDirectory(Path.Combine(Source, "sub"));
            File.WriteAllText(Path.Combine(Source, "root.txt"), "test");
            File.WriteAllText(Path.Combine(Source, "sub", "sub.txt"), "test");
            File.WriteAllText(Path.Combine(Source, "outer", "inner", "inner.txt"), "test");
        }

        [TestCleanup]
        public void DeleteFiles()
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }

        private RoboMover GetMover()
        {
            var mover = new RoboMover();
            mover.CopyOptions.Source = Source;
            mover.CopyOptions.Destination = Destination;
            mover.CopyOptions.CopySubdirectoriesIncludingEmpty = true;
            mover.CopyOptions.MoveFilesAndDirectories = true;
            mover.OnCommandError += (o, e) => Assert.Fail(e.Error + " " + e.Exception);
            return mover;
        }

        private string[] Snapshot() => Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories).OrderBy(s => s, StringComparer.Ordinal).ToArray();

        [TestMethod]
        [DataRow(false, false)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public async Task ListOnly_ChangesNothing(bool quickMove, bool purge)
        {
            // The destination must exist, otherwise the folders could not be moved even if RoboMover tried to
            Directory.CreateDirectory(Path.Combine(Destination, "extra", "empty"));
            File.WriteAllText(Path.Combine(Destination, "extra.txt"), "test");

            var mover = GetMover();
            mover.RoboMoverOptions.QuickMove = quickMove;
            mover.CopyOptions.Purge = purge;

            var before = Snapshot();
            var listed = await mover.StartAsync_ListOnly();
            CollectionAssert.AreEqual(before, Snapshot());

            // The real run must do what the list only run reported
            var moved = await mover.StartAsync();
            Assert.AreEqual(3, Directory.GetFiles(Destination, "*", SearchOption.AllDirectories).Count(f => !f.EndsWith("extra.txt")));
            Assert.AreEqual(moved.DirectoriesStatistic.Total, listed.DirectoriesStatistic.Total);
            Assert.AreEqual(moved.DirectoriesStatistic.Copied, listed.DirectoriesStatistic.Copied);
            Assert.AreEqual(moved.FilesStatistic.Copied, listed.FilesStatistic.Copied);
        }

        /// <summary>Empty folders must be moved instead of deleted, and a folder that QuickMove has moved must not be processed again at its new location.</summary>
        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task Move_KeepsFilesAndEmptyFolders(bool quickMove)
        {
            Directory.CreateDirectory(Path.Combine(Source, "empty"));
            var mover = GetMover();
            mover.RoboMoverOptions.QuickMove = quickMove;
            mover.SelectionOptions.IncludeSame = true;
            await mover.StartAsync();

            Assert.IsTrue(File.Exists(Path.Combine(Destination, "sub", "sub.txt")), "sub.txt");
            Assert.IsTrue(File.Exists(Path.Combine(Destination, "outer", "inner", "inner.txt")), "inner.txt");
            Assert.IsTrue(Directory.Exists(Path.Combine(Destination, "empty")), "empty");
            Assert.IsFalse(Directory.Exists(Path.Combine(Source, "sub")));
        }

        [TestMethod]
        public async Task MoveWithoutEmptyFolders_DoesNotCreateThem()
        {
            Directory.CreateDirectory(Path.Combine(Source, "empty"));
            var mover = GetMover();
            mover.CopyOptions.CopySubdirectoriesIncludingEmpty = false;
            mover.CopyOptions.CopySubdirectories = true;
            await mover.StartAsync();

            Assert.IsTrue(File.Exists(Path.Combine(Destination, "outer", "inner", "inner.txt")), "inner.txt");
            Assert.IsFalse(Directory.Exists(Path.Combine(Destination, "empty")), "empty");
        }

        private static void Grant(string directory, bool protect = false)
        {
            var info = new DirectoryInfo(directory);
            var security = info.GetAccessControl();
            if (protect) security.SetAccessRuleProtection(true, true);
            security.AddAccessRule(new FileSystemAccessRule(Guests, FileSystemRights.Read, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            info.SetAccessControl(security);
        }

        private static bool HasGrant(string directory, bool inherited)
            => new DirectoryInfo(directory).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>().Any(r => r.IdentityReference.Equals(Guests) && r.IsInherited == inherited);

        private static bool IsProtected(string directory) => new DirectoryInfo(directory).GetAccessControl().AreAccessRulesProtected;

        private static void SetSecurityOption(RoboMover mover, string option)
        {
            if (option == "/SEC") mover.CopyOptions.CopyFilesWithSecurity = true;
            else mover.CopyOptions.CopyFlags = option;
        }

        [TestMethod]
        [DataRow("/SEC", true)]
        [DataRow("DATS", true)]
        [DataRow("DATSO", true)]
        [DataRow("DAT", false)]
        public async Task FolderPermissions_FollowCopyOptions(string option, bool expected)
        {
            Grant(Path.Combine(Source, "outer"));
            Grant(Path.Combine(Source, "sub"), protect: true);

            var mover = GetMover();
            SetSecurityOption(mover, option);
            await mover.StartAsync();

            Assert.IsTrue(File.Exists(Path.Combine(Destination, "outer", "inner", "inner.txt")));
            Assert.AreEqual(expected, HasGrant(Path.Combine(Destination, "outer"), inherited: false), "outer");
            Assert.AreEqual(expected, HasGrant(Path.Combine(Destination, "outer", "inner"), inherited: true), "inner");
            Assert.AreEqual(expected, HasGrant(Path.Combine(Destination, "sub"), inherited: false), "sub");
            Assert.AreEqual(expected, IsProtected(Path.Combine(Destination, "sub")), "sub inheritance");
        }

        [TestMethod]
        public async Task FolderPermissions_AppliedToNewDestinationRoot()
        {
            Grant(Source);
            var mover = GetMover();
            mover.CopyOptions.CopyFilesWithSecurity = true;
            await mover.StartAsync();
            Assert.IsTrue(HasGrant(Destination, inherited: false));
            Assert.IsTrue(HasGrant(Path.Combine(Destination, "sub"), inherited: true));
        }

        [TestMethod]
        public async Task FolderPermissions_ExistingFoldersAreNotChanged()
        {
            Directory.CreateDirectory(Path.Combine(Destination, "sub"));
            Grant(Source);
            Grant(Path.Combine(Source, "sub"));
            var mover = GetMover();
            mover.CopyOptions.CopyFilesWithSecurity = true;
            await mover.StartAsync();
            Assert.IsFalse(HasGrant(Destination, inherited: false));
            Assert.IsFalse(HasGrant(Path.Combine(Destination, "sub"), inherited: false));
        }
    }
}

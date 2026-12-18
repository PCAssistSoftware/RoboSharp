using Microsoft.VisualStudio.TestTools.UnitTesting;
using RoboSharp.Interfaces;
using RoboSharp.Results;
using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;

#pragma warning disable CA1416 // Validate platform compatibility - robocopy only runs on Windows

namespace RoboSharp.UnitTests
{
    /// <summary>
    /// RoboSharp creates the destination folder before starting robocopy, and robocopy does not apply permissions to a folder that already exists.
    /// <br/> These tests verify that the destination folder still receives the permissions of the source folder.
    /// </summary>
    /// <remarks> <see href="https://github.com/PCAssistSoftware/RoboSharp/issues/218"/> </remarks>
    [TestClass]
    public class DestinationPermissionTests
    {
        private const string SecFix = "/SECFIX";

        private string Root { get; set; }
        private string Source => Path.Combine(Root, "Source");
        private string Destination => Path.Combine(Root, "Destination");

        /// <summary> Create the command to test </summary>
        protected virtual IRoboCommand GetCommand() => new RoboCommand();

        [TestInitialize]
        public void Initialize()
        {
            Root = Test_Setup.GetNewTempPath();
            string subFolder = Path.Combine(Source, "SubFolder");
            Directory.CreateDirectory(subFolder);
            File.WriteAllText(Path.Combine(Source, "File.txt"), "1");
            File.WriteAllText(Path.Combine(subFolder, "File.txt"), "2");

            // Replace the inherited permissions, so that they differ from those a new folder would inherit
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(CreateRule(WindowsIdentity.GetCurrent().User, FileSystemRights.FullControl));
            security.AddAccessRule(CreateRule(new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null), FileSystemRights.Read));
            new DirectoryInfo(Source).SetAccessControl(security);
        }

        [TestCleanup]
        public void Cleanup() => Test_Setup.ClearOutTestDestination(Root);

        private static FileSystemAccessRule CreateRule(SecurityIdentifier sid, FileSystemRights rights)
            => new FileSystemAccessRule(sid, rights, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow);

        private static string GetPermissions(string path)
            => new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);

        private IRoboCommand CreateCommand(string copyFlags)
        {
            var cmd = GetCommand();
            cmd.CopyOptions.Source = Source;
            cmd.CopyOptions.Destination = Destination;
            cmd.CopyOptions.CopySubdirectoriesIncludingEmpty = true;
            cmd.CopyOptions.CopyFlags = copyFlags;
            return cmd;
        }

        private static async Task<RoboCopyResults> Run(IRoboCommand cmd)
        {
            var results = await cmd.StartAsync();
            Assert.IsNotNull(results, "The command did not start");
            Console.WriteLine(results.CommandOptions);
            Assert.IsLessThan(8, results.Status.ExitCodeValue, "Robocopy reported a failure");
            return results;
        }

        [TestMethod]
        [DataRow("DATS", false, DisplayName = "/COPY:DATS")]
        [DataRow("dats", false, DisplayName = "/COPY:dats")]
        [DataRow("DAT", true, DisplayName = "/SEC")]
        public async Task NewDestination_ReceivesPermissions(string copyFlags, bool copyFilesWithSecurity)
        {
            var cmd = CreateCommand(copyFlags);
            cmd.CopyOptions.CopyFilesWithSecurity = copyFilesWithSecurity;
            var results = await Run(cmd);

            Assert.AreEqual(GetPermissions(Source), GetPermissions(Destination));
            Assert.Contains(SecFix, results.CommandOptions);

            // Only applies to that run : The options chosen by the consumer are not modified
            Assert.IsFalse(cmd.CopyOptions.FixFileSecurityOnAllFiles);
            Assert.DoesNotContain(SecFix, cmd.CommandOptions);
        }

        [TestMethod]
        public async Task NewDestination_LogFileInsideDestination()
        {
            var cmd = CreateCommand("DATS");
            cmd.LoggingOptions.LogPath = Path.Combine(Destination, "Log.txt");
            await Run(cmd);

            Assert.IsTrue(File.Exists(cmd.LoggingOptions.LogPath), "Log file was not created");
            Assert.AreEqual(GetPermissions(Source), GetPermissions(Destination));
        }

        [TestMethod]
        public async Task NewDestination_SwitchIsNotDuplicated()
        {
            var cmd = CreateCommand("DATS");
            cmd.CopyOptions.FixFileSecurityOnAllFiles = true;
            var results = await Run(cmd);

            Assert.AreEqual(results.CommandOptions.IndexOf(SecFix), results.CommandOptions.LastIndexOf(SecFix));
            Assert.AreEqual(GetPermissions(Source), GetPermissions(Destination));
        }

        [TestMethod]
        public async Task NewDestination_PermissionsNotRequested()
        {
            var results = await Run(CreateCommand("DAT"));
            Assert.DoesNotContain(SecFix, results.CommandOptions);
            Assert.AreNotEqual(GetPermissions(Source), GetPermissions(Destination));
        }

        [TestMethod]
        [DataRow("DAT", false, false, false, false, false, DisplayName = "Default")]
        [DataRow("DATS", false, false, false, false, true, DisplayName = "/COPY:DATS")]
        [DataRow("DATO", false, false, false, false, true, DisplayName = "/COPY:DATO")]
        [DataRow("DATU", false, false, false, false, true, DisplayName = "/COPY:DATU")]
        [DataRow("DAT", true, false, false, false, true, DisplayName = "/COPYALL")]
        [DataRow("DAT", false, true, false, false, true, DisplayName = "/SEC")]
        [DataRow("DATS", false, false, true, false, false, DisplayName = "/NOCOPY - rejected by robocopy when combined with /SECFIX")]
        [DataRow("DATS", false, false, false, true, false, DisplayName = "/SECFIX already enabled")]
        [DataRow(null, false, false, false, false, false, DisplayName = "No flags")]
        public void IsFixFileSecurityRequired(string copyFlags, bool copyAll, bool copyFilesWithSecurity, bool removeFileInformation, bool fixFileSecurity, bool expected)
        {
            var options = new CopyOptions()
            {
                CopyFlags = copyFlags,
                CopyAll = copyAll,
                CopyFilesWithSecurity = copyFilesWithSecurity,
                RemoveFileInformation = removeFileInformation,
                FixFileSecurityOnAllFiles = fixFileSecurity
            };
            Assert.AreEqual(expected, options.IsFixFileSecurityRequired());
        }

        [TestMethod]
        public async Task ExistingDestination_IsNotModified()
        {
            Directory.CreateDirectory(Destination);
            string expected = GetPermissions(Destination);
            var results = await Run(CreateCommand("DATS"));
            Assert.DoesNotContain(SecFix, results.CommandOptions);
            Assert.AreEqual(expected, GetPermissions(Destination));
        }

        [TestMethod]
        public async Task ListOnly_DestinationIsNotCreated()
        {
            var cmd = CreateCommand("DATS");
            cmd.LoggingOptions.ListOnly = true;
            var results = await Run(cmd);
            Assert.DoesNotContain(SecFix, results.CommandOptions);
            Assert.IsFalse(Directory.Exists(Destination));
        }
    }
}

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace RoboSharp.UnitTests
{
    /// <summary>
    /// Verifies that each constructor assigns the name, source and destination to the matching property.
    /// </summary>
    [TestClass]
    public class RoboCommandConstructorTests
    {
        private const string Source = @"C:\TestSource";
        private const string Destination = @"D:\TestDestination";
        private const string Name = "TestName";

        private static void AssertValues(RoboCommand cmd, string name)
        {
            Assert.AreEqual(name, cmd.Name, "Name");
            Assert.AreEqual(Source, cmd.CopyOptions.Source, "Source");
            Assert.AreEqual(Destination, cmd.CopyOptions.Destination, "Destination");
            Assert.IsTrue(cmd.StopIfDisposing, "StopIfDisposing");
        }

        [TestMethod]
        public void SourceDestination()
            => AssertValues(new RoboCommand(Source, Destination), string.Empty);

        [TestMethod]
        public void SourceDestinationName()
            => AssertValues(new RoboCommand(Source, Destination, Name), Name);

        [TestMethod]
        public void SourceDestinationName_NamedArguments()
            => AssertValues(new RoboCommand(name: Name, source: Source, destination: Destination), Name);

        [TestMethod]
        public void SourceDestinationName_StopIfDisposing()
            => AssertValues(new RoboCommand(Source, Destination, Name, true), Name);

        [TestMethod]
        public void SourceDestinationName_CopyActionFlags()
            => AssertValues(new RoboCommand(Source, Destination, Name, CopyActionFlags.Mirror), Name);
    }
}

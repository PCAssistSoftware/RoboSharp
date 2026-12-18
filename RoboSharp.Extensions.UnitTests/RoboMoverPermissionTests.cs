using Microsoft.VisualStudio.TestTools.UnitTesting;
using RoboSharp.Interfaces;
using RoboSharp.UnitTests;

namespace RoboSharp.Extensions.Tests
{
    /// <summary>
    /// Runs <see cref="DestinationPermissionTests"/> against <see cref="RoboMover"/>. These jobs do not move files, so RoboMover runs them using robocopy.
    /// </summary>
    [TestClass]
    public class RoboMoverPermissionTests : DestinationPermissionTests
    {
        protected override IRoboCommand GetCommand() => new RoboMover();
    }
}

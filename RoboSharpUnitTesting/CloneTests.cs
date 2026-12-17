using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace RoboSharp.UnitTests
{
    /// <summary>
    /// Checks that cloning keeps every setting. <br/>
    /// The properties are found by reflection, so a setting added later is tested automatically, and fails here if it is missing from the copy constructor.
    /// </summary>
    [TestClass]
    public class CloneTests
    {
        [TestMethod]
        public void CopyOptions_CloneKeepsEverySetting()
        {
            // Compress always reads as false unless compression is allowed
            bool canCompress = CopyOptions.CanEnableCompression;
            try
            {
                CopyOptions.SetCanEnableCompression(true);
                AssertCloneKeepsEverySetting(() => new CopyOptions(), o => o.Clone());
            }
            finally
            {
                CopyOptions.SetCanEnableCompression(canCompress);
            }
        }

        [TestMethod]
        public void SelectionOptions_CloneKeepsEverySetting() => AssertCloneKeepsEverySetting(() => new SelectionOptions(), o => o.Clone());

        [TestMethod]
        public void LoggingOptions_CloneKeepsEverySetting() => AssertCloneKeepsEverySetting(() => new LoggingOptions(), o => o.Clone());

        [TestMethod]
        public void RetryOptions_CloneKeepsEverySetting() => AssertCloneKeepsEverySetting(() => new RetryOptions(), o => o.Clone());

        [TestMethod]
        public void JobOptions_CloneKeepsEverySetting() => AssertCloneKeepsEverySetting(() => new JobOptions(), o => o.Clone());

        [TestMethod]
        public void RoboSharpConfiguration_CloneKeepsEverySetting() => AssertCloneKeepsEverySetting(() => new RoboSharpConfiguration(), o => o.Clone());

        [TestMethod]
        public void RoboSharpConfiguration_CloneUsesCustomErrorToken()
        {
            // The regex is created when it is first read, so this must also work when the clone is made before that
            var original = new RoboSharpConfiguration() { ErrorToken = "CUSTOM" };
            Assert.AreEqual(original.Clone().ErrorTokenRegex.ToString(), original.ErrorTokenRegex.ToString());
            StringAssert.Contains(original.Clone().ErrorTokenRegex.ToString(), "CUSTOM");
        }

        [TestMethod]
        public void SelectionOptions_CloneCopiesExclusionLists()
        {
            var original = new SelectionOptions();
            original.ExcludedFiles.Add("file.txt");
            original.ExcludedDirectories.Add("folder");

            var clone = original.Clone();
            CollectionAssert.AreEqual(original.ExcludedFiles, clone.ExcludedFiles);
            CollectionAssert.AreEqual(original.ExcludedDirectories, clone.ExcludedDirectories);

            clone.ExcludedFiles.Clear();
            clone.ExcludedDirectories.Clear();
            Assert.HasCount(1, original.ExcludedFiles, "Changing the clone changed the original.");
            Assert.HasCount(1, original.ExcludedDirectories, "Changing the clone changed the original.");
        }

        [TestMethod]
        public void RoboCommand_CloneKeepsJunctionPointExclusions()
        {
            var original = new RoboCommand("C:\\Source", "C:\\Destination");
            original.SelectionOptions.ExcludeJunctionPoints = true;
            original.SelectionOptions.ExcludeJunctionPointsForDirectories = true;
            original.SelectionOptions.ExcludeJunctionPointsForFiles = true;

            Assert.AreEqual(original.CommandOptions, original.Clone().CommandOptions);
            StringAssert.Contains(original.Clone().CommandOptions, "/XJD");
        }

        /// <summary> Changes one property at a time, so that the result can not depend on any other property. </summary>
        private static void AssertCloneKeepsEverySetting<T>(Func<T> create, Func<T, T> clone)
        {
            var problems = new List<string>();
            var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetSetMethod() != null && p.GetIndexParameters().Length == 0).ToArray();
            Assert.IsNotEmpty(properties);

            foreach (var property in properties)
            {
                T original = create();
                object defaultValue = property.GetValue(original);
                property.SetValue(original, GetDifferentValue(property, defaultValue));
                object expected = property.GetValue(original);

                if (AreEqual(defaultValue, expected))
                    problems.Add($"{property.Name} : the test could not change this property. Add a suitable value to {nameof(GetDifferentValue)}.");
                else if (!AreEqual(expected, property.GetValue(clone(original))))
                    problems.Add($"{property.Name} : not copied");
            }

            Console.WriteLine($"{typeof(T).Name} : {properties.Length} settings checked");
            Assert.IsEmpty(problems, $"\n{typeof(T).Name} :\n{string.Join("\n", problems)}\n");
        }

        private static object GetDifferentValue(PropertyInfo property, object current)
        {
            Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (type == typeof(bool)) return !(bool)(current ?? false);
            if (type == typeof(int)) return (int)(current ?? 0) + 5;
            if (type == typeof(long)) return (long)(current ?? 0L) + 5L;
            if (property.Name == nameof(CopyOptions.RunHours)) return "0100-0200";
            if (type == typeof(string)) return "RASH";
            if (type == typeof(Regex)) return new Regex("CloneTest");
            if (type == typeof(Encoding)) return ReferenceEquals(current, Encoding.BigEndianUnicode) ? Encoding.UTF8 : Encoding.BigEndianUnicode;
            if (typeof(IEnumerable<string>).IsAssignableFrom(type)) return new[] { "*.clone" };
            throw new AssertFailedException($"{property.Name} has the type {type.Name}. Add a suitable value to {nameof(GetDifferentValue)}.");
        }

        private static bool AreEqual(object a, object b)
            => a is IEnumerable<string> x && b is IEnumerable<string> y ? x.SequenceEqual(y) : Equals(a, b);
    }
}

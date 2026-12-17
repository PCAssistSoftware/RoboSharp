using System;
using RoboSharp.Interfaces;

namespace RoboSharp.Results
{
    /// <summary>
    /// Describes a job that was run by a <see cref="RoboQueue"/> but did not produce any results, for example because its source directory does not exist.
    /// </summary>
    public sealed class JobWithoutResult
    {
        internal JobWithoutResult(IRoboCommand command, string error, Exception exception)
        {
            Command = command;
            Error = error;
            Exception = exception;
        }

        /// <summary> The command that did not produce any results. </summary>
        public IRoboCommand Command { get; }

        /// <summary> Description of the first error the command reported. </summary>
        public string Error { get; }

        /// <summary> The exception that caused the error. Null if there was no exception. </summary>
        public Exception Exception { get; }

        /// <summary> Returns the name of the job followed by the error. </summary>
        public override string ToString() => string.IsNullOrWhiteSpace(Command?.Name) ? Error : $"{Command.Name}: {Error}";
    }
}

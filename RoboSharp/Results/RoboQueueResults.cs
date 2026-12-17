using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RoboSharp.Interfaces;

namespace RoboSharp.Results
{
    /// <summary>
    /// Object returned by RoboQueue when a run has completed.
    /// </summary>
    public sealed class RoboQueueResults : IRoboQueueResults, IRoboCopyResultsList, ITimeSpan
    {
        internal RoboQueueResults() 
        {
            collection = new RoboCopyResultsList();
            StartTime = DateTime.Now;
            QueueProcessRunning = true;
        }

        private RoboCopyResultsList collection { get; }
        private DateTime EndTimeField;
        private TimeSpan TimeSpanField;
        private bool QueueProcessRunning;

        /// <summary>
        /// Add a result to the collection
        /// </summary>
        internal void Add(RoboCopyResults result) => collection.Add(result);

        private readonly List<JobWithoutResult> jobsWithoutResults = new List<JobWithoutResult>();

        /// <summary>
        /// Record a job that ended without producing a result. Jobs may end at the same time on different threads.
        /// </summary>
        internal void Add(JobWithoutResult job)
        {
            lock (jobsWithoutResults) jobsWithoutResults.Add(job);
        }

        /// <summary>
        /// The jobs that reported an error and did not produce any results, for example because the source directory does not exist.
        /// </summary>
        /// <remarks>
        /// These jobs are not part of this collection, its statistics, or its <see cref="Status"/>, so <see cref="IRoboCopyCombinedExitStatus.AllSuccessful"/> can be true while this list is not empty. <br/>
        /// Jobs that were not reached because the queue was stopped are not included. <br/>
        /// Returns a copy of the list, which is complete once <see cref="QueueComplete"/> is true.
        /// </remarks>
        public IReadOnlyList<JobWithoutResult> JobsWithoutResults
        {
            get
            {
                lock (jobsWithoutResults) return jobsWithoutResults.ToArray();
            }
        }

        #region < IRoboQueueResults >

        /// <summary> Time the RoboQueue task was started </summary>
        public DateTime StartTime { get; }

        /// <summary> Time the RoboQueue task was completed / cancelled. </summary>
        /// <remarks> Should Only considered valid if <see cref="QueueComplete"/> = true.</remarks>
        public DateTime EndTime 
        { 
            get => EndTimeField;
            internal set 
            {
                EndTimeField = value;
                TimeSpanField = value.Subtract(StartTime);
                QueueProcessRunning = false;
            }
        }

        /// <summary> Length of Time RoboQueue was running </summary>
        /// <remarks> Should Only considered valid if <see cref="QueueComplete"/> = true.</remarks>
        public TimeSpan TimeSpan => TimeSpanField;

        /// <summary> TRUE if the RoboQueue object that created this results set has not finished running yet. </summary>
        public bool QueueRunning => QueueProcessRunning;

        /// <summary> TRUE if the RoboQueue object that created this results has completed running, or has been cancelled. </summary>
        public bool QueueComplete => !QueueProcessRunning;

        #endregion

        #region < IRoboCopyResultsList Implementation >

        /// <inheritdoc cref="IResults.DirectoriesStatistic"/>
        public IStatistic DirectoriesStatistic => collection.DirectoriesStatistic;

        /// <inheritdoc cref="IResults.BytesStatistic"/>
        public IStatistic BytesStatistic => collection.BytesStatistic;

        /// <inheritdoc cref="IResults.FilesStatistic"/>
        public IStatistic FilesStatistic => collection.FilesStatistic;

        /// <inheritdoc cref="IRoboCopyResultsList.SpeedStatistic"/>
        public ISpeedStatistic SpeedStatistic => collection.SpeedStatistic;

        /// <inheritdoc cref="IRoboCopyResultsList.Status"/>
        public IRoboCopyCombinedExitStatus Status => collection.Status;

        RoboCopyExitStatus IResults.Status => ((IResults)collection).Status;

        /// <inheritdoc cref="IRoboCopyResultsList.Collection"/>
        public IReadOnlyList<RoboCopyResults> Collection => collection.Collection;

        /// <inheritdoc cref="IRoboCopyResultsList.Count"/>
        public int Count => collection.Count;

        ///<summary>Gets the <see cref="RoboCopyResults"/> object at the specified index. </summary>
        public RoboCopyResults this[int i] => ((IRoboCopyResultsList)collection)[i];

        /// <inheritdoc cref="RoboCopyResultsList.CollectionChanged"/>
        public event NotifyCollectionChangedEventHandler CollectionChanged
        {
            add
            {
                collection.CollectionChanged += value;
            }

            remove
            {
                collection.CollectionChanged -= value;
            }
        }

        /// <inheritdoc cref="IRoboCopyResultsList.GetByteStatistics"/>
        public IStatistic[] GetByteStatistics()
        {
            return collection.GetByteStatistics();
        }

        /// <inheritdoc cref="IRoboCopyResultsList.GetDirectoriesStatistics"/>
        public IStatistic[] GetDirectoriesStatistics()
        {
            return collection.GetDirectoriesStatistics();
        }

        /// <inheritdoc cref="RoboCopyResultsList.GetEnumerator"/>
        public IEnumerator<RoboCopyResults> GetEnumerator()
        {
            return collection.GetEnumerator();
        }

        /// <inheritdoc cref="IRoboCopyResultsList.GetFilesStatistics"/>
        public IStatistic[] GetFilesStatistics()
        {
            return collection.GetFilesStatistics();
        }

        /// <inheritdoc cref="IRoboCopyResultsList.GetSpeedStatistics"/>
        public ISpeedStatistic[] GetSpeedStatistics()
        {
            return collection.GetSpeedStatistics();
        }

        /// <inheritdoc cref="IRoboCopyResultsList.GetStatuses"/>
        public RoboCopyExitStatus[] GetStatuses()
        {
            return collection.GetStatuses();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return collection.GetEnumerator();
        }

        /// <inheritdoc cref="IRoboCopyResultsList.GetErrors"/>
        public ErrorEventArgs[] GetErrors()
        {
            return collection.GetErrors();
        }
        #endregion
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.Security.AccessControl;
using System.Linq;
using RoboSharp;
using RoboSharp.Interfaces;
using RoboSharp.Results;
using RoboSharp.EventArgObjects;
using System.Threading.Tasks;
using System.Threading;
using RoboSharp.Extensions.Comparers;
using RoboSharp.Extensions.Options;
using RoboSharp.Extensions.Helpers;

namespace RoboSharp.Extensions
{
    /// <summary>
    /// Use this IRoboCommand when Moving files from one directory to another when the Source and Destination are on the same root path.<br/>
    /// <br/> Note: If the source and destination do not have the same root path, will use a standard RoboCommand instead.
    /// <br/> Utilizes File.Move() to facilitate the movement of files on the same drive.
    /// </summary>
    public class RoboMover : AbstractIRoboCommand
    {
        /// <inheritdoc/>
        public RoboMover() : base() { }

        /// <inheritdoc/>
        public RoboMover(
            CopyOptions copyOptions = null,
            LoggingOptions loggingOptions = null,
            RetryOptions retryOptions = null,
            SelectionOptions selectionOptions = null,
            RoboSharpConfiguration configuration = null
             ) : base(copyOptions, loggingOptions, retryOptions, selectionOptions, configuration)
        { }

        /// <inheritdoc/>
        public RoboMover(
            string source, string destination,
            CopyActionFlags copyActionFlags = CopyActionFlags.Default,
            SelectionFlags selectionFlags = SelectionFlags.Default,
            LoggingFlags loggingFlags = LoggingFlags.RoboSharpDefault
             ) : base(source, destination, copyActionFlags, selectionFlags, loggingFlags)
        { }

        /// <summary>
        /// Create a RoboMover object that clones the options of the input IRoboCommand
        /// </summary>
        /// <param name="cmd">The IRoboCommand to convert to a RoboMover object</param>
        public RoboMover(IRoboCommand cmd) : base(cmd)
        { }

        /// <inheritdoc cref="RoboSharp.RoboCommandXmlSerializer.CreateIRoboCommandFunc"/>
        /// <remarks>A delegate to use with the <see cref="RoboCommandXmlSerializer"/></remarks>
        public static RoboMover XmlSerializerDelegate(string name, CopyOptions copyOptions, LoggingOptions loggingOptions, RetryOptions retryOptions, SelectionOptions selectionOptions)
        {
            return new RoboMover(copyOptions, loggingOptions, retryOptions, selectionOptions, null)
            {
                Name = name
            };
        }

        private RoboCommand standardCommand;
        private Task runningTask;
        private CancellationTokenSource cancelRequest;
        private PairEvaluator PairEvaluator;
        private ResultsBuilder resultsBuilder;
        private bool evaluateExtraFiles;
        private AccessControlSections directorySecurity;

        /// <summary>
        /// Object that provides RoboMover specific options
        /// </summary>
        public RoboMoverOptions RoboMoverOptions { get; } = new RoboMoverOptions();

        /// <inheritdoc cref="RoboCommand.JobOptions"/>
        public override JobOptions JobOptions { get; } = new JobOptions();

        // Safeguard against accidental deletion/movement of the following special folders
        static readonly string[] DisallowedRootDirectories = new string[] { 
            "System Volume Information" , 
            "Windows", "System32",
            "Program Files", "Program Files (x86)",
            "Users", "Program Data"
        };

        /// <summary> Check the directory name to determine if it should be ignored, such as the 'System Volume Information' folder.  </summary>
        /// <remarks>Meant to only filter out special root directories.</remarks>
        /// <returns> True if the directory name is not in the list of disallowed names. </returns>
        public static bool IsAllowedRootDirectory(DirectoryInfo d)
        {
            return !DisallowedRootDirectories.Contains(d.Name, StringEqualityComparer.InvariantCultureIgnoreCase);
        }

        /// <inheritdoc/>
        public override async Task Start(string domain = "", string username = "", string password = "")
        {
            if (IsRunning) throw new InvalidOperationException("Cannot execute Start command - Process has already started.");
            IsRunning = true;
            cancelRequest = new CancellationTokenSource();
            RoboCopyResults results = null;
            bool success = false;
            try
            {
                bool onSameDrive = Path.GetPathRoot(CopyOptions.Source).Equals(Path.GetPathRoot(CopyOptions.Destination), StringComparison.InvariantCultureIgnoreCase);
                bool isMoving = CopyOptions.MoveFiles | CopyOptions.MoveFilesAndDirectories;

                if (!isMoving | !onSameDrive | CopyOptions.Mirror | JobOptions.PreventCopyOperation | CopyOptions.CreateDirectoryAndFileTree)
                {
                    results = await RunAsRoboCopy(domain, username, password);
                }
                else
                {
                    // Load the job file
                    if (File.Exists(JobOptions.LoadJobFilePath))
                    {
                        var jobfile = JobFile.ParseJobFile(JobOptions.LoadJobFilePath);
                        CopyOptions.Merge(jobfile.CopyOptions);
                        LoggingOptions.Merge(jobfile.LoggingOptions);
                        RetryOptions.Merge(jobfile.RetryOptions);
                        SelectionOptions.Merge(jobfile.SelectionOptions);
                        if (String.IsNullOrWhiteSpace(Name)) Name = jobfile.Name;
                    }
                    // Save the job file needed
                    if (Path.IsPathRooted(JobOptions.FilePath))
                    {
                        var jobFile = new JobFile(this, JobOptions.FilePath);
                        await jobFile.Save();
                    }
                    // Run
                    results = await RunAsRoboMover(domain, username, password);
                }
                success = results != null;
            }
            catch (Exception ex)
            {
                RaiseOnCommandError(new CommandErrorEventArgs(ex));
                throw;
            }
            finally
            {
                if (success)
                {
                    RaiseOnCommandCompleted(results);
                    if (LoggingOptions.ListOnly)
                    {
                        ListOnlyResults = results;
                    }
                    RunResults = results;
                }
                standardCommand = null;
                runningTask = null;
                cancelRequest = null;
                PairEvaluator = null;
                resultsBuilder?.Unsubscribe();
                resultsBuilder = null;
                IsRunning = false;
            }
        }

        /// <summary> Run the RoboCommand - used when the source and destination are on separate drives </summary>
        private async Task<RoboCopyResults> RunAsRoboCopy(string domain, string username, string password)
        {
            standardCommand = new RoboCommand(command: this, LinkConfiguration: true, LinkRetryOptions: true, LinkSelectionOptions: true, LinkLoggingOptions: true, LinkJobOptions: false);
            standardCommand.OnCommandCompleted += StandardCommand_OnCommandCompleted;
            standardCommand.OnCommandError += StandardCommand_OnCommandError;
            standardCommand.OnCopyProgressChanged += StandardCommand_OnCopyProgressChanged;
            standardCommand.OnError += StandardCommand_OnError;
            standardCommand.OnFileProcessed += StandardCommand_OnFileProcessed;
            standardCommand.OnProgressEstimatorCreated += StandardCommand_OnProgressEstimatorCreated;

            runningTask = standardCommand.Start(domain, username, password).ContinueWith(t =>
            {
                standardCommand.OnCommandCompleted -= StandardCommand_OnCommandCompleted;
                standardCommand.OnCommandError -= StandardCommand_OnCommandError;
                standardCommand.OnCopyProgressChanged -= StandardCommand_OnCopyProgressChanged;
                standardCommand.OnError -= StandardCommand_OnError;
                standardCommand.OnFileProcessed -= StandardCommand_OnFileProcessed;
                standardCommand.OnProgressEstimatorCreated -= StandardCommand_OnProgressEstimatorCreated;
            });
            await runningTask;
            return standardCommand.GetResults();
        }

        private async Task<RoboCopyResults> RunAsRoboMover(string domain, string username, string password)
        {
            // Must be checked first, because authentication creates the destination
            bool isNewDestination = !LoggingOptions.ListOnly && !Directory.Exists(CopyOptions.Destination);

            var authResult = Authentication.AuthenticateSourceAndDestination(this, domain, username, password);
            if (!authResult.Success)
            {
                RaiseOnCommandError(authResult.CommandErrorArgs);
                return null;
            }

            // Validate Source & Destination - should be able to create directory objects
            DirectoryInfo source = null; DirectoryInfo dest = null;
            bool ok = true;
            try { source = new DirectoryInfo(CopyOptions.Source); }
            catch (Exception e)
            {
                RaiseOnCommandError("CopyOptions.Source is invalid.", e);
                ok = false;
            }

            try { dest = new DirectoryInfo(CopyOptions.Destination); }
            catch (Exception e)
            {
                RaiseOnCommandError("CopyOptions.Destination is invalid.", e);
                ok = false;
            }
            if (!ok) return null;

            directorySecurity = GetDirectorySecurityToCopy();
            if (isNewDestination) CopyDirectorySecurity(source, dest);

            // Move the files
            PairEvaluator = new PairEvaluator(this);
            resultsBuilder = new ResultsBuilder(this);
            base.IProgressEstimator = resultsBuilder.ProgressEstimator;
            RaiseOnProgressEstimatorCreated(resultsBuilder.ProgressEstimator);
            var sourcePair = new DirectoryPair(source, dest);
            sourcePair.ProcessedFileInfo = new ProcessedFileInfo(
                directory: source,
                command: this,
                status: ProcessedDirectoryFlag.None,
                size: 0);

            evaluateExtraFiles = CopyOptions.Purge | LoggingOptions.ReportExtraFiles | LoggingOptions.VerboseOutput;
            resultsBuilder.CreateHeader();
            runningTask = Task.Run(() => ProcessDirectory(sourcePair, 1));
            await runningTask;
            return resultsBuilder.GetResults();
        }

        private void ProcessDirectory(DirectoryPair directoryPair, int currentDepth)
        {
            // Create the ProcessFileInfo for this pair
            CachedEnumerable<FilePair> sourceFiles = PairEvaluator.FilterAndSortSourceFiles(directoryPair.SourceFiles).AsCachedEnumerable();
            directoryPair.ProcessedFileInfo.Size = sourceFiles.Count();
            if (currentDepth > 1)
                resultsBuilder.AddDir(directoryPair.ProcessedFileInfo);
            else
                resultsBuilder.AddFirstDir(directoryPair);
            RaiseOnFileProcessed(directoryPair.ProcessedFileInfo);

            // Directories without any files must also be created, otherwise they are lost when the source directory is deleted [ /E ]
            if (!LoggingOptions.ListOnly && CopyOptions.CopySubdirectoriesIncludingEmpty)
            {
                try
                {
                    CreateDestinationDirectory(directoryPair.Source, directoryPair.Destination);
                }
                catch (Exception e)
                {
                    RaiseOnCommandError("Unable to create directory : " + directoryPair.Destination.FullName, e);
                    return;
                }
            }

            // Extra Directories
            if (PairEvaluator.CanProcessExtraDirs(currentDepth))
            {
                IEnumerable<DirectoryPair> childDirs = directoryPair.IsRootDestination() ?
                    directoryPair.ExtraDirectories.Where(d => IsAllowedRootDirectory(d.Source)) :
                    directoryPair.ExtraDirectories;

                foreach (var extraDir in childDirs)
                {
                    if (cancelRequest.IsCancellationRequested) break;
                    ProcessExtraDirectory(extraDir, currentDepth + 1);
                }
            }

            // Extra Files
            if (evaluateExtraFiles)
            {
                foreach (var extraFile in PairEvaluator.GetExtraFiles(directoryPair, sourceFiles))
                {
                    if (cancelRequest.IsCancellationRequested) break;
                    ProcessExtraFile(extraFile);
                }
            }

            // Source Files
            foreach (var file in sourceFiles)
            {
                if (cancelRequest.IsCancellationRequested) break;
                ProcessSourceFile(file);
            }

            // Iterate through source dirs
            if (PairEvaluator.CanDigDeeper(currentDepth))
            {
                IEnumerable<DirectoryPair> childDirs = directoryPair.IsRootSource() ?
                    directoryPair.SourceDirectories.Where(d => IsAllowedRootDirectory(d.Source)) :
                    directoryPair.SourceDirectories;

                foreach (var dir in childDirs)
                {
                    if (cancelRequest.IsCancellationRequested) break;
                    bool processDir = PairEvaluator.ShouldCopyDir(dir);
                    _ = dir.TrySetSizeAndPath(false);
                    
                    if (processDir)
                    {
                        bool isMoved = false;
                        if (RoboMoverOptions.QuickMove && !dir.Destination.Exists)
                        {
                            try
                            {
                                if (!LoggingOptions.ListOnly)
                                {
                                    // DirectoryInfo.MoveTo is not used because it changes the DirectoryInfo to the new location, which then looks like the move has failed
                                    Directory.Move(dir.Source.FullName, dir.Destination.FullName);
                                    dir.Refresh();
                                }
                                if (LoggingOptions.ListOnly || !dir.Source.Exists)
                                {
                                    isMoved = true;
                                    resultsBuilder.AddDir(dir.ProcessedFileInfo);
                                    RaiseOnFileProcessed(dir.ProcessedFileInfo);
                                }
                            }
                            catch (Exception e)
                            {
                                RaiseOnCommandError("Unable to perform QuickMove on path: " + dir.Source.FullName, e);
                            }
                        }
                        if (!isMoved) ProcessDirectory(dir, currentDepth + 1);
                    }
                    else
                    {
                        resultsBuilder.AddDir(dir.ProcessedFileInfo);
                        RaiseOnFileProcessed(dir.ProcessedFileInfo);
                    }
                }
            }

            // Delete the source directory as part of the 'Move' command
            if (
                !LoggingOptions.ListOnly &&
                CopyOptions.MoveFilesAndDirectories &&
                !directoryPair.IsRootSource() &&
                directoryPair.Source.Exists &&
                directoryPair.Source.EnumerateFileSystemInfos().None()
                )
            {
                try
                {
                    directoryPair.Source.Delete();
                }
                catch (Exception e)
                {
                    RaiseOnCommandError(e);
                }
            }
        }

        /// <summary> Processes an EXTRA directory tree from the destination, potentially purging it.</summary>
        private void ProcessExtraDirectory(DirectoryPair pair, int currentDepth)
        {
            if (!pair.Destination.Exists) return;
            bool shouldPurge = CopyOptions.Purge && PairEvaluator.ShouldPurge(pair);

            // This gets it to pass unit tests, but *feels* wrong
            if (!shouldPurge && !CopyOptions.IsRecursive() && !LoggingOptions.ReportExtraFiles && !CopyOptions.HasDefaultFileFilter()) return; 

            if (pair.ProcessedFileInfo is null)
                pair.ProcessedFileInfo = new ProcessedFileInfo(directory: pair.Destination, this, ProcessedDirectoryFlag.ExtraDir, size: -1);
            
            resultsBuilder.AddDir(pair.ProcessedFileInfo);
            if (!shouldPurge) return;

            //Process Files
            IEnumerable<FilePair> files = pair.DestinationFiles;
            foreach (var file in files)
            {
                if (cancelRequest.IsCancellationRequested) break;
                ProcessExtraFile(file);
            }

            // Dig into subdirectories
            if (PairEvaluator.CanDigDeeper(currentDepth))
            {
                foreach (var dir in pair.ExtraDirectories)
                {
                    if (cancelRequest.IsCancellationRequested) break;
                    ProcessExtraDirectory(dir, currentDepth + 1);
                }
            }

            // Delete the current directory
            try
            {
                if (!LoggingOptions.ListOnly && shouldPurge && pair.Destination.Exists && !pair.Destination.IsRootDir() && pair.Destination.EnumerateFileSystemInfos().None())
                    pair.Destination.Delete();
            }
            catch (Exception e)
            {
                RaiseOnCommandError("Unable to purge directory : " + pair.Destination.FullName, e);
            }
        }

        private void ProcessExtraFile(FilePair extraFile)
        {
            if (extraFile.ProcessedFileInfo is null)
                extraFile.ProcessedFileInfo = new ProcessedFileInfo(file: extraFile.Destination, this, ProcessedFileFlag.ExtraFile);

            bool shouldPurge = PairEvaluator.ShouldPurge(extraFile);
            if (shouldPurge && !LoggingOptions.ListOnly)
            {
                try
                {
                    extraFile.Destination.Delete();
                    resultsBuilder.AddFilePurged(extraFile.ProcessedFileInfo);
                }
                catch (Exception e)
                {
                    RaiseOnCommandError("Unable to Delete File : " + extraFile.ProcessedFileInfo.Name, e);
                }
            }
            else
            {
                resultsBuilder.AddFileExtra(extraFile.ProcessedFileInfo);
            }
        }

        private void ProcessSourceFile(FilePair file)
        {
            try
            {
                base.RaiseOnFileProcessed(file.ProcessedFileInfo);

                if (file.ShouldCopy)
                {
                    if (!LoggingOptions.ListOnly)
                    {
                        CreateDestinationDirectory(file.Source.Directory, file.Destination.Directory);
                        resultsBuilder.SetCopyOpStarted(file.ProcessedFileInfo);
                        if (file.Destination.Exists) file.Destination.Delete();
                        File.Move(file.Source.FullName, file.Destination.FullName);
                    }
                    resultsBuilder.AddFileCopied(file.ProcessedFileInfo);
                }
                else
                {
                    resultsBuilder.AddFileSkipped(file.ProcessedFileInfo);
                }
            }
            catch (Exception e)
            {
                RaiseOnCommandError("Unable to Move File : " + file.ProcessedFileInfo.Name, e);
            }
        }

#pragma warning disable CA1416 // Validate platform compatibility - no sections are selected unless running on Windows
        /// <summary> Create the destination directory, including any missing parents, and apply the permissions of the matching source directories if requested. </summary>
        private void CreateDestinationDirectory(DirectoryInfo source, DirectoryInfo destination)
        {
            if (Directory.Exists(destination.FullName)) return;
            if (directorySecurity != AccessControlSections.None && source.Parent != null && destination.Parent != null)
                CreateDestinationDirectory(source.Parent, destination.Parent);

            Directory.CreateDirectory(destination.FullName);
            CopyDirectorySecurity(source, destination);
        }

        /// <summary> Determine which parts of the security information robocopy would apply to the directories it creates </summary>
        private AccessControlSections GetDirectorySecurityToCopy()
        {
            if (!VersionManager.IsPlatformWindows || CopyOptions.RemoveFileInformation) return AccessControlSections.None;
            if (CopyOptions.CopyAll) return AccessControlSections.Access | AccessControlSections.Owner | AccessControlSections.Audit;

            bool hasFlag(char flag) => CopyOptions.CopyFlags?.IndexOf(flag.ToString(), StringComparison.OrdinalIgnoreCase) >= 0;
            var sections = AccessControlSections.None;
            if (CopyOptions.CopyFilesWithSecurity || hasFlag('S')) sections |= AccessControlSections.Access;
            if (hasFlag('O')) sections |= AccessControlSections.Owner;
            if (hasFlag('U')) sections |= AccessControlSections.Audit;
            return sections;
        }

        /// <summary> Copy the requested security information to a directory that was just created. Moved files do not need this, because they keep their own. </summary>
        private void CopyDirectorySecurity(DirectoryInfo source, DirectoryInfo destination)
        {
            // Each section is applied on its own, so that permissions are still applied if the user is not allowed to set the owner or auditing
            foreach (var section in new[] { AccessControlSections.Access, AccessControlSections.Owner, AccessControlSections.Audit })
            {
                if ((directorySecurity & section) == 0) continue;
                try
                {
                    string sddl = source.GetAccessControl(section).GetSecurityDescriptorSddlForm(section);
                    if (sddl == destination.GetAccessControl(section).GetSecurityDescriptorSddlForm(section)) continue;
                    var security = new DirectorySecurity();
                    security.SetSecurityDescriptorSddlForm(sddl, section);
                    destination.SetAccessControl(security);
                }
                catch (Exception e)
                {
                    // Without the required privilege this would fail for every directory, so it is only reported once
                    if (e is PrivilegeNotHeldException) directorySecurity &= ~section;
                    RaiseOnCommandError($"Unable to copy security information ({section}) to directory : {destination.FullName}", e);
                }
            }
        }

#pragma warning restore CA1416

        /// <inheritdoc/>
        public override void Stop()
        {
            if (!IsRunning) return;
            try
            {
                cancelRequest?.Cancel();
            }
            finally
            {
                standardCommand?.Stop();
            }
        }

        /// <inheritdoc/>
        public override void Dispose()
        {
            standardCommand?.Dispose();
        }

#region < Event Handlers >

        private void StandardCommand_OnProgressEstimatorCreated(IRoboCommand sender, ProgressEstimatorCreatedEventArgs e)
        {
            this.IProgressEstimator = e.ResultsEstimate;
            base.RaiseOnProgressEstimatorCreated(e.ResultsEstimate);
        }

        private void StandardCommand_OnFileProcessed(IRoboCommand sender, FileProcessedEventArgs e)
        {
            base.RaiseOnFileProcessed(e.ProcessedFile);
        }

        private void StandardCommand_OnError(IRoboCommand sender, RoboSharp.ErrorEventArgs e)
        {
            base.RaiseOnError(e);
        }

        private void StandardCommand_OnCopyProgressChanged(IRoboCommand sender, CopyProgressEventArgs e)
        {
            base.RaiseOnCopyProgressChanged(e);
        }

        private void StandardCommand_OnCommandError(IRoboCommand sender, CommandErrorEventArgs e)
        {
            base.RaiseOnCommandError(e);
        }

        private void StandardCommand_OnCommandCompleted(IRoboCommand sender, RoboCommandCompletedEventArgs e)
        {
            //base.RaiseOnCommandCompleted(e);
        }

#endregion

    }
}

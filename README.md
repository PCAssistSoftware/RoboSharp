![RoboSharp logo](https://raw.githubusercontent.com/PCAssistSoftware/RoboSharp/dev/robosharp.png)

# RoboSharp

**A .NET wrapper for Robocopy: the speed and reliability of Windows' built-in file copier, with properties, events and results you can use from C# or VB.NET.**

[![NuGet version](https://img.shields.io/nuget/v/RoboSharp?logo=nuget&label=NuGet)](https://www.nuget.org/packages/RoboSharp)
[![NuGet downloads](https://img.shields.io/nuget/dt/RoboSharp?label=downloads)](https://www.nuget.org/packages/RoboSharp)
[![Build and Test](https://img.shields.io/github/actions/workflow/status/PCAssistSoftware/RoboSharp/build-and-test.yml?branch=dev&label=build)](https://github.com/PCAssistSoftware/RoboSharp/actions/workflows/build-and-test.yml)
[![AppVeyor build and publish](https://img.shields.io/appveyor/build/tjscience/RoboSharp/dev?logo=appveyor&label=AppVeyor)](https://ci.appveyor.com/project/tjscience/robosharp)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](https://github.com/PCAssistSoftware/RoboSharp/blob/dev/license)

[Getting started](https://github.com/PCAssistSoftware/RoboSharp/wiki/Getting-Started) |
[Wiki](https://github.com/PCAssistSoftware/RoboSharp/wiki) |
[C# snippets](https://github.com/PCAssistSoftware/RoboSharp/wiki/Code-Snippets-(C%23)) |
[VB snippets](https://github.com/PCAssistSoftware/RoboSharp/wiki/Code-Snippets-(VB)) |
[FAQ](https://github.com/PCAssistSoftware/RoboSharp/wiki/FAQ)

## Why RoboSharp?

[Robocopy](https://learn.microsoft.com/windows-server/administration/windows-commands/robocopy) ships with Windows and is very good at copying files, but driving it from an application means building argument strings and parsing console output. RoboSharp does that for you:

- **Named properties instead of switches** - `CopyOptions.Mirror = true` rather than `/MIR`
- **Live events** - files processed, per-file progress, errors and completion
- **Structured results** - files, folders and bytes copied, skipped or failed, plus speed and exit status
- **Pause, resume and stop** a copy while it is running
- **Dry runs** - see what would be copied before touching anything
- **Queues** - run many jobs in sequence or in parallel with `RoboQueue`
- **Save and load jobs** - as Robocopy job files (`.RCJ`) or XML, or parse an existing `robocopy ...` command line

## Install

```
dotnet add package RoboSharp
```

## Quick start

```csharp
using RoboSharp;

using var backup = new RoboCommand(@"C:\Source", @"D:\Backup");
backup.CopyOptions.CopySubdirectoriesIncludingEmpty = true;   // /E
backup.SelectionOptions.ExcludedFiles.Add("*.tmp");           // /XF *.tmp
backup.RetryOptions.RetryCount = 2;                           // /R:2
backup.RetryOptions.RetryWaitTime = 5;                        // /W:5

backup.OnFileProcessed += (sender, e) => Console.WriteLine(e.ProcessedFile.Name);
backup.OnError += (sender, e) => Console.WriteLine($"{e.ErrorPath}: {e.ErrorDescription}");
backup.OnCommandError += (sender, e) => Console.WriteLine($"Could not start: {e.Error}");

var results = await backup.StartAsync();

if (results != null)   // null when the copy could not start, e.g. the source folder is missing
{
    Console.WriteLine($"Copied {results.FilesStatistic.Copied} of {results.FilesStatistic.Total} files");
    Console.WriteLine($"Failed: {results.FilesStatistic.Failed}");
}
```

Want to see what would happen first? Swap `StartAsync()` for `StartAsync_ListOnly()` and nothing is copied or deleted.

### Copy several folders

```csharp
using RoboSharp;

using var queue = new RoboQueue("Nightly backup", maxConcurrentJobs: 2);
queue.AddCommand(
    new RoboCommand(@"C:\Documents", @"D:\Backup\Documents", CopyActionFlags.CopySubdirectoriesIncludingEmpty),
    new RoboCommand(@"C:\Pictures", @"D:\Backup\Pictures", CopyActionFlags.CopySubdirectoriesIncludingEmpty));

var results = await queue.StartAll();
Console.WriteLine($"{results.FilesStatistic.Copied} files copied by {results.Count} jobs");
```

### Use a Robocopy command you already have

```csharp
using RoboSharp;

var command = RoboCommandParser.Parse(@"robocopy ""C:\Source"" ""D:\Backup"" *.docx /E /XO /R:2 /W:5");
var results = await command.StartAsync();
```

## Packages

| Package | Use it for | Targets |
| --- | --- | --- |
| [RoboSharp](https://www.nuget.org/packages/RoboSharp) | The Robocopy wrapper. Start here. | .NET Framework 4.6.2 and 4.8, .NET Standard 2.0 and 2.1, .NET 8, .NET 10 |
| [RoboSharp.Extensions](https://www.nuget.org/packages/RoboSharp.Extensions) | Fast same-drive moves, batches of individual files, a managed copier that does not need Robocopy, and base classes for your own commands | As above |
| [RoboSharpNET35](https://www.nuget.org/packages/RoboSharpNET35) | Old .NET Framework 3.5 projects | .NET Framework 3.5 |

`RoboCommand` runs `robocopy.exe`, so it needs Windows. For other platforms see `RoboCommandPortable` on the [Extensions page](https://github.com/PCAssistSoftware/RoboSharp/wiki/Extensions).

## Documentation

| Page | What it covers |
| --- | --- |
| [Getting Started](https://github.com/PCAssistSoftware/RoboSharp/wiki/Getting-Started) | Your first copy, step by step |
| [Switch Reference](https://github.com/PCAssistSoftware/RoboSharp/wiki/Switch-Reference) | Find the property for any Robocopy switch |
| [Progress Reporting](https://github.com/PCAssistSoftware/RoboSharp/wiki/Progress-Reporting) | Progress bars for a file or a whole job |
| [Results and Errors](https://github.com/PCAssistSoftware/RoboSharp/wiki/Results-and-Errors) | Find out whether everything was copied |
| [RoboQueue](https://github.com/PCAssistSoftware/RoboSharp/wiki/RoboQueue) | Run several jobs |
| [FAQ](https://github.com/PCAssistSoftware/RoboSharp/wiki/FAQ) | Common questions and problems |

The repository also contains two sample applications: [RoboSharp.BackupApp](https://github.com/PCAssistSoftware/RoboSharp/tree/dev/RoboSharp.BackupApp), a WPF app that demonstrates most of the library, and [Robosharp.ConsoleApp](https://github.com/PCAssistSoftware/RoboSharp/tree/dev/Robosharp.ConsoleApp), a small console app.

## Help and contributing

- **Problem or question?** Check you are on the latest version, then look at the [FAQ](https://github.com/PCAssistSoftware/RoboSharp/wiki/FAQ) and [existing issues](https://github.com/PCAssistSoftware/RoboSharp/issues?q=is%3Aissue) before [opening a new one](https://github.com/PCAssistSoftware/RoboSharp/issues/new).
- **Want to help?** Pull requests are welcome, against the `dev` branch. See the [contributing guidelines](https://github.com/PCAssistSoftware/RoboSharp/blob/dev/CONTRIBUTING.md).
- **Found a security problem?** Please follow the [security policy](https://github.com/PCAssistSoftware/RoboSharp/blob/dev/SECURITY.md) rather than opening a public issue.

If RoboSharp is useful to you, a star on GitHub helps other people find it.

## Thanks

RoboSharp was created by [tjscience](https://github.com/tjscience), who wrote it for a C# backup application and shared it with everyone. Many thanks also to [RFBomb](https://github.com/RFBomb), whose contributions have greatly improved the project, and to everyone who has reported issues or sent pull requests.

## License

[MIT](https://github.com/PCAssistSoftware/RoboSharp/blob/dev/license)

# Etherna Video Importer

Etherna Video Importer is a **.NET console application** (not a library) to import videos on Etherna from different sources. The solution produces one executable, **`evi`** (`EthernaVideoImporter`), importing from YouTube links or from a JSON video list. The videos of the Devcon Archive are imported by `devcon-import.sh`, a script over `evi json`, which replaced the Devcon executable `evid`. The import pipeline: fetch metadata and video from the source, encode to HLS with FFmpeg, upload chunks to the Etherna gateway (Swarm) buying postage batches, publish/update video manifests on the Etherna Index, and optionally clean up videos removed from the source.

## Build, run, test

Target framework is **.NET 10** with `TreatWarningsAsErrors=true` and `AnalysisMode=AllEnabledByDefault` (and `Nullable=enable`, `EnableNETAnalyzers=true`) on every source project — warnings break the build. `NoWarn` suppresses only the NuGet vulnerability audit warnings (`NU1902;NU1903`).

```bash
dotnet restore EthernaVideoImporter.sln
dotnet build EthernaVideoImporter.sln -c Release
dotnet test --solution EthernaVideoImporter.sln -c Release   # runs the xUnit test project
dotnet run --project src/EthernaVideoImporter -- --help                    # evi help text
dotnet run --project src/EthernaVideoImporter -- [OPTIONS] youtube <url>   # import from YouTube
dotnet run --project src/EthernaVideoImporter -- [OPTIONS] json <list.json>
```

Running an import requires **FFmpeg and FFprobe** binaries: by default they are searched in `<app_dir>/FFmpeg` (see `src/EthernaVideoImporter/FFmpeg/Place_Here_FFmpeg.md`) or in the global install, or passed with `-f/--ffmpeg-path`. OS-specific binary names are resolved in `CommonConsts`. The project takes a `FrameworkReference` to `Microsoft.AspNetCore.App` (needed by the SDK's native "code" auth flow), so the ASP.NET Core Runtime is a runtime prerequisite alongside the .NET Runtime — release packages also ship in a `selfcontained` variant. `InvariantGlobalization=true` is set on the project.

The **`Debug-DevEnv`** build configuration defines the `DEVENV` constant, which switches the `#if DEVENV` blocks in `Program.cs` to local dev services: SSO on `https://localhost:44379/`, gateway on `http://localhost:1633/`, index on `https://localhost:44357/`. Plain `Debug`/`Release` builds target the production Etherna endpoints from `EthernaUserClientsBuilder` defaults.

`nuget.config` adds the `ethernaNuget` feed (https://nuget.etherna.io/v3/index.json, Etherna's own NuGet server) next to nuget.org — prerelease dependencies like `Etherna.Sdk.Users.Gateway`/`Etherna.Sdk.Users.Index` and `Etherna.CliHelper` come from there. Versioning is automatic via **GitVersion** (`GitVersion.MsBuild` in every source project). SourceLink comes from the .NET SDK, which includes it since .NET 8: no project references the `Microsoft.SourceLink.GitHub` package. GitVersion can send sampled usage telemetry: the workflow opts out with `GITVERSION_TELEMETRY_OPTOUT=1`, export the same variable in the shell of a local build. CI has two workflows. `.github/workflows/test.yml` builds the solution and runs the tests on Linux, on Windows and on macOS, the systems the releases are published for, since what depends on the system is seen only there (the separator of a path), on every pull request and on the pushes to `dev`, `hotfix/**` and `release/**`: it installs FFmpeg first, because the tests that need it are skipped, not failed, where it is missing. `.github/workflows/publish-stable.yml`: tags `v*.*.*` call the test workflow, and only when it is green run `dotnet publish` for `evi` over a matrix of runtime identifiers (linux/macos/windows × x86/x64/arm/arm64, framework-dependent and self-contained) and attach the archives to the GitHub release.

## Architecture

Solution `EthernaVideoImporter.sln`: one source project and its test project. Project folders are named `EthernaVideoImporter.*` but the root namespace is `Etherna.VideoImporter`; under the root, the namespace mirrors the folder path.

- **`src/EthernaVideoImporter`** (`Etherna.VideoImporter`, assembly **`evi`**) — the whole application, with its types `internal`.
  - `Program.cs` is the entry point: `ConfigureServices` registers the command tree, parses the args, and registers the services of the import and the EthernaSdk clients configured by them; `Main` then builds the container and executes the parsed command line; `Commands/` holds the command tree (`EviCommand` with `EviCommandOptions`, and `Commands/Evi/` with `JsonCommand` and `YouTubeCommand`, both on `ImportCommandBase`); `ServiceCollectionExtensions.AddImporterServices` registers the services of the import, configured with the options of `evi`.
  - `EthernaVideoImporter.cs` (`IEthernaVideoImporter`) — the orchestrator: `RunAsync` takes the `IVideoProvider` and the source uris of the run, authenticates the user, creates the working directory, gets the videos of those sources from the provider, reads the user's already-indexed videos, and per video decides the minimal required operation (skip / manifest-only update via `IMigrationService` / full encode+upload), then reports results and cleans up the index.
  - `Models/Domain/` — domain types (`Video`, `VideoMetadataBase`, `YouTubeVideoMetadataBase`, `SourceListing`, `ThumbnailFile`, the `VideoImportResultBase` hierarchy, and the metadata of each source: `JsonVideoMetadata`, `JsonYouTubeVideoMetadata`, `YouTubeVideoMetadata`, `YouTubeSourceListing`) and the strongly-typed working-directory layout under `Directories/` (`DirectoryBase`, `WorkingDirectory`, `EncodedVideoDirectory`, …). `Models/FFmpeg/` holds encoding enums and the `FFProbeResultDto`; `Models/GitHubDto/` the release-check DTO; `Models/ModelView/` the final `ImportSummaryModelView`; `Models/SourceDtos/` the entries of the json list, `Models/ResultDtos/` the result lines of `-w`.
  - `Services/` — `EncodingService` (HLS encoding), `FFmpegService` (FFmpeg/FFprobe process runner via MedallionShell), `VideoUploaderService` (chunking, postage batch purchase, manifest upload: a bulk upload of chunks that fails is tried again, up to 10 attempts in a row, and the failure of the last one fails the upload, before the video is pinned, funded or published), `CleanerVideoService` (index cleanup, giving the result of each removal as an `IAsyncEnumerable<VideoRemovalResult>`, a failed one included, and removing no other video once the token of the run is canceled), `MigrationService` (rebuilds manifests from old schema versions without re-encoding), `AppVersionService` (GitHub release update check). The two sources: `YouTubeVideoProvider` (command `youtube`) and `JsonListVideoProvider` (command `json`, a list whose videos are files or YouTube videos, each with the id and the texts the list gives it: the `Source` of an entry is a YouTube video when it is an http url of YouTube, a file otherwise), implementing `IVideoProvider`, and `JsonResultReporterService`, implementing `IResultReporterService` and writing the results of `-w`/`--write-file` as JSON Lines (`Models/ResultDtos/VideoResultDto`, a line for each import or removal, with the same keys in the same order): appended to the file, created or emptied by `StartReportAsync`, as soon as each result is reported, or written on the standard output with `IIoService.WriteDataLine` when the path is `-` (`JsonResultReporterOptions.StandardOutputPath`).
  - `Options/` — one options class per service (`FFmpegServiceOptions`, `VideoUploaderServiceOptions`, `JsonListVideoProviderOptions`, …), configured by `ServiceCollectionExtensions.AddImporterServices` with the options of `evi`.
  - `Utilities/` — `YoutubeDownloader` (`IYoutubeDownloader`, wraps Etherna's YoutubeExplode fork `Etherna.YoutubeDownloader.Converter`), `YoutubeCookiesParser`, `UrlBuilder`.
- **`devcon-import.sh`** — the import of the Devcon Archive, a bash script over `evi json`, kept for traceability: it is not tested nor released. It builds a json list from the json files of the archive, with the ids the Devcon executable `evid` published (the path of the file with `/`, and with `\` as old id), runs `evi json -w` on it, and writes the Swarm reference of each imported, updated or skipped video in its file, changing only that line.
- **`test/EthernaVideoImporter.Tests`** — the xUnit v3 + Moq test project, mirroring the folder layout of the source project. The source project opens its internals to it, and to `DynamicProxyGenAssembly2` so that Moq mocks the internal interfaces (`InternalsVisibleTo` in `Properties/AssemblyInfo.cs`). The helpers of the tests (`TestData`, `FakeYouTube`, `FakeSwarm`, `FakeWebServer`, `TempDirectory`, …) are at its root.

### Key cross-cutting points

- **Provider/reporter plugin pattern.** The orchestrator knows no source: each source plugs in its own `IVideoProvider` (where videos come from), and `IResultReporterService` writes the results, both registered by `ServiceCollectionExtensions.AddImporterServices`. A provider is registered by its own type, and never reads its sources from its options: the command that imports from it injects it, and passes it with the source uris of the run to `IEthernaVideoImporter.RunAsync`, which gives the uris to `IVideoProvider.GetVideosMetadataAsync`. To support a new source, implement `IVideoProvider`, with the command that runs it — don't branch inside the orchestrator.
- **Commands come from `Etherna.CliHelper`**, as in the Etherna CLI. Each command is an `internal sealed class` declaring its description with `[CommandDescription]`, on one line (CliHelper refuses more), and what it takes from the args with the class it derives from (`CommandBase`, `CommandWithOptionsBase<TOptions>`, `CommandWithArgumentsBase<TArguments>`, `CommandBase<TArguments, TOptions>`); it overrides `ExecuteAsync(string[] commandArgs, CancellationToken cancellationToken)`, where it reads its `Options` and `Arguments`, set by the run, never in its constructor, and a command dispatching to its sub commands continues the path with `ExecuteSubCommandAsync(commandArgs, cancellationToken)`. The import commands hand the token to `IEthernaVideoImporter.RunAsync`: once it is canceled the importer imports no other video and removes nothing from the index, while the video in progress ends. `Main` doesn't cancel it yet: Ctrl+C is still the handler of `FFmpegService`, until the import stops its processes and its waits on the token. A sub command reads the options of `evi` with `GetParentCommand<EviCommand>().Options` (`ImportCommandBase`). The help is generated by CliHelper from the command types, with no manual help strings and no command created: the only added texts are the license of `evi`, the `Details` of its `[CommandDescription]` printed at the end of its own help, and the format of the json list, which `JsonCommandArguments` appends to the help of its argument under a header of its own (`AppendHelp`). `README.md` embeds the help of `evi` and of `evi json`, and `ProgramTest` compares it with the printed one.
- **Options and arguments are declarative.** A `<Command>Options` class extends `CommandOptionsBase` and declares every option as a property holding its definition (`CommandOption` for a flag, `CommandOption<T>`, `CommandEnumOption<TEnum>`, `CommandConvertedOption<T>` for an option with an arg), in the order the help lists them, with the rules among them in `Requirements`; a `<Command>Arguments` class does the same for the arguments. The two classes use their own sections, `// Options.` or `// Arguments.` (the definitions, in help order and not alphabetical), then `// Requirements.` and `// Helpers.`, where a conversion of the program is named `Convert<Value>`. A value that is not valid throws an `ArgumentException` from the conversion of its option or argument, with a message meant for the user, worded like the ones of CliHelper (`'<value>' is not an absolute http or https url for --gateway-url.`). An option is affirmative: it says what the command does, never what it doesn't (`--pin`, not `--no-pin`), so a flag is off by default and the command passes its `IsFound` as it is. A path is kept as the shell gives it: `PathResolver` is not a conversion of the args (the library documents why). All the options are options of the root command (`EviCommandOptions`, `EvidCommandOptions`): a new one is added there, mapped in `AddImporterServices` or in `Program.ConfigureServices` (or passed to the importer by the command), and it reaches the help and `README.md` by itself.
- **The args are parsed once, before the service provider is built.** `Program.ConfigureServices` parses the whole command line with CliHelper's `Parse<EviCommand>(args)` (`Parse<EvidCommand>`), which creates no command, reads the options with `GetOptions<…>()`, and registers the services with them (the gateway client takes its compatibility, dry mode and url when it is registered, and the services of the import read their options when they are built); `Main` builds the container and executes the parsed command line with `ICommandManager.ExecuteAsync`, which creates each command when the one before it dispatches to it, or prints the help. A mistake in the args throws from the parse, with every violated requirement in its message, before any service is built. So an option is effective wherever CliHelper accepts it: anywhere after the command defining it, among and after the command args too, `evi [OPTIONS] COMMAND [OPTIONS] SOURCE… [OPTIONS]`. `--` ends the options: an arg after it is an arg, whatever it starts with.
- **The sources are parameters of the run**, not options of the providers: a provider is a service built with the others, and the command that imports from it passes it the sources of the run.
- **A mistake in the args is reported by its message.** `Program.Main` writes an `ArgumentException`, which is what CliHelper and the commands throw for args that are not valid, with its message alone on the standard error. Any other exception is written in full on the standard error. The exit code tells a script whether it can rely on the results, as the README documents: `Main` returns the `ExitCode` of the `ImportOutcome` singleton after the command, 0 when the help is printed, and `ImportOutcome.FailureExitCode` (2) for any exception. The orchestrator records in `ImportOutcome` what goes wrong without failing the run: a failed import or removal (`HasFailedResults`, exit code 1), a result it can't report (`IsReportIncomplete`) and a stop for a new version (`IsStopped`), both 2. A test can't run an import through `Main`: the mapping is tested on `ImportOutcome`, the recording on the orchestrator. A command that doesn't exist is reported when the path is executed, not by `Parse`: the services are already built then, and the commands before it already executed.
- **Etherna clients come from the EthernaSdk builders.** `AddEthernaUserClients` registers both authentication flows together; the flow is chosen at sign-in time by the orchestrator through `EthernaVideoImporterOptions.ApiKey`: without `-k/--api-key` the "code" grant flow opens a browser login (local redirect on port 11420), with it the api-key flow is used. Then `AddEthernaGatewayClient(apiCompatibility, dryMode, gatewayBaseUrl)` registers the gateway client, and `AddEthernaIndexClient()` a factory of index clients (`IEthernaUserIndexClientFactory`, the SDK has no default index): `Program.cs` registers the singleton `IEthernaUserIndexClient` of the Etherna index from it, the one the services of the import inject, and whose `AuthenticatedUser` gives the signed-in user. The program customizes neither the api scopes nor the timeouts: the SDK requests the scopes of the registered clients, the Swarm client bounds each operation by its class (the `SwarmClientTimeouts` defaults, a missed bound is a `TimeoutException`), and the REST clients keep the default `HttpClient` timeout. The `--dry` flag propagates as the SDK client's `dryMode` plus `CleanerVideoServiceOptions.IsDryRun` — any new side-effecting operation must respect it.
- **The end of the session stops the run.** Once the SSO refuses the refresh token, Etherna Authentication throws `EthernaSessionEndedException` (an `InvalidOperationException`) from every request of the user's clients, so no retry can succeed. `ExceptionExtensions.FindSessionEnded` finds it also when a library wraps it: a chunk not found reports its failed reads as the inner exception, or as an aggregate. No retry, no fallback and no "go on with the next video" handles it: those catches carry `when (e.FindSessionEnded() is null)`, and a new catch on a path that reaches the clients must too. The orchestrator reports the video in progress as failed, imports no other video and removes nothing more, and prints the summary as "Import stopped.", then rethrows the end of the session, which fails the run. The removals stop the same way: `CleanerVideoService` gives the result of the video being removed, then throws the end of the session from the enumeration, writing it nowhere, since the orchestrator writes it when the run stops.
- **Manifest building is SDK work.** Video manifests, HLS parsing, and chunking come from `Etherna.Sdk.Tools.Video` (`IVideoManifestService`, `IHlsService`), `Etherna.Sdk.Tools.UniversalFiles` (`UUri`/`UFile` over local/online/Swarm resources), and BeeNet (`IChunkService`, `Hasher`) — registered in `AddCoreServices`. This repo only orchestrates them. A manifest that replaces a published one is an update of it: the orchestrator reads the published manifest of an indexed video whenever a new one replaces it, both when only the manifest is rebuilt and when the video is imported again in full, and `VideoUploaderService` writes the new one with its creation date (`Video.FirstCreatedAt`) and the current date as its update date, while the manifest of a new video is created now and has no update date. When only the manifest is rebuilt, the new one keeps the video sources, the thumbnail and the caption sources of the published one: `MigrationService` rebuilds their files with the references they have on Swarm, so the upload writes no chunk of them again. The subtitles are downloaded into the project directory, which is deleted with the video. The thumbnail of a manifest has the aspect ratio of its images (`Video.ThumbnailAspectRatio`), which is not always the one of the video: a json list can give a thumbnail of another ratio. The path of a video source in a manifest is a uri: `VideoUploaderService.GetManifestRelativePath` builds it relative to the directory of the encoding, with `/` on every system, also where the file system joins a path with `\`. The index is not the source of what a manifest says: the creation date never comes from `IndexedVideo.CreationDateTime`, and a published manifest that can't be read is replaced by one created now.
- **Source data are fetched only when an operation needs them.** `IVideoProvider.GetVideosMetadataAsync` lists the videos without reading them: no FFprobe, no YouTube request. A `VideoMetadataBase` always knows its ids, and its title and description when the source gives them (`IsTextFetched`); the rest (the duration, and what its provider needs to build the video) comes with `TryFetchMetadataAsync` (`IsDataFetched`). The orchestrator first looks for the video on the index, then fetches: title and description are enough to skip a video that hasn't changed, every other operation fetches all the data. Every operation that uploads first checks the title and the description against the limits of the index (`IndexParameters`), which refuses at validation a manifest exceeding them: the video fails with nothing uploaded, whether it is imported in full or only its manifest is updated. A video that can't be read fails its own import and stays in the source: if it were left out while listing, `--remove-missing` would remove it from the index. A list that is not valid stops the run instead.
- **Videos are recognized via manifest personal data.** `CommonConsts.ImporterIdentifier`, the name of the provider and a source video id let re-runs match already-uploaded videos (to minimize work) and let `CleanerVideoService` distinguish videos created by this tool (`-m/--remove-missing`) from foreign ones (`--remove-unrecognized`). The index gives the personal data of a video from its last valid manifest: a video without one, still to validate or not valid, can be of anyone, so neither removal takes it. The metadata write and read the source video id (`VideoMetadataBase.BuildSourceVideoId`, `IsSourceOf`): by default it is the hash of the source id, and a video is recognized by the hash of any of its ids, current or old. The source name of a published video is needed only to tell apart the providers with a logic of their own (`IVideoProvider.HasSourceName`): each of them takes only its own name, while the json list, the format managed by the user, adds no logic and takes every other name (today every name but `youtube`), so the `json` it writes tells nothing more, and it recognizes and owns the videos published by the Devcon importer (`devcon`) too. A video of the `youtube` command writes in clear `{id:<video>,c:<channel>}`, plus `,p:<playlist>` when imported from a playlist (the index takes personal data up to 200 chars, and the longest ids fit), and is recognized by its video id alone; a video already on the index keeps the playlist it was published from (`Video.IndexedSourceVideoId`), so a collection listing a video of another one doesn't take it. The id of a YouTube video is the one the YouTube library parses from its url (`VideoId.Parse`, kept in `YouTubeVideoMetadataBase.YoutubeId`), never extracted by hand: it is the same whatever the form of the url, with a slash after the id too. The YouTube videos of a json list keep the hash of the id of the list. `-m` removes only the videos that the sources of the run own and no longer list: `GetVideosMetadataAsync` returns them in a `SourceListing` with the listed videos, so a collection emptied at the source still owns its videos. By default the sources own every video with a source name of their provider and a source video id, since only by its id a source can tell whether it still lists a video; for YouTube (`YouTubeSourceListing`) a channel owns all its videos, also the ones published from a playlist, a playlist the videos published from it, and a video alone nothing. The YouTube videos published by the versions before, with the hash of the video id, are neither recognized nor owned.
- **FFmpeg runs as an external process.** `FFmpegService` (singleton — it owns the located binary paths) shells out via MedallionShell; encoding parameters come from `FFmpegServiceOptions` (`--bitrate-reduction`, `--ffmpeg-preset`). A video is encoded at each height of `EncodingService.VideoHeightResolutions` up to its own, from 360p to 4320p, at the bitrate that `FFmpegService.GetH264BitrateArg` gives for the area of the resolution: the one of the HLS authoring table of Apple, interpolated between its rows and extended proportionally to the area over its last one (1080p), then divided by the reduction. A video lower than 360p is encoded at its own height alone, never upscaled: `FFmpegService.EncodeVideoAsync` replaces the heights it is asked for when the source is lower than all of them, with the one of the source made even, since H.264 takes no odd height with the chroma subsampling of most sources. The HLS variants carry the first audio stream of the source with their video: `EncodeVideoAsync` asks FFprobe whether the source has one, and a source without audio is encoded with its video streams only, while a probe that fails fails the encoding. FFmpeg gets the pattern of the stream playlists with `/` after the output directory on every system, as the one of the segments: it lists each stream playlist in the master one with the separator of that pattern, and a playlist is read as a url. A YouTube video is downloaded as its best MP4 video stream with its best audio stream, and with its video stream alone when YouTube lists no audio stream for it (`YoutubeDownloader`). The duration of a video is read whatever its length, never as the text of a `TimeSpan`, whose hours end at 23 while the ones FFmpeg writes have no limit: FFprobe gives it in seconds (`FFProbeResultDto`, a decimal, since a double loses a tick on some values), and the hours of the `Duration` line of the FFmpeg output are parsed as a number. `EncodeVideoAsync` reads the output of FFmpeg in one place, the task that prints its progress: it takes that line from the task, which it awaits after the end of the command, since the command can end before its output is read. The task keeps the lines that are not progress, and a failed encoding reports them with its exit code: its exception never reads `result.StandardError`, the same stream the task reads. It keeps the last `MaxReportedOutputLines` of them, since an output can grow with the video, and the message says how many lines it leaves out. An interruption of the run (`IIoService.CancelKeyPress`) kills the command of FFmpeg that is running: each command subscribes a handler of its own while the service waits for it (`WaitInterruptibleCommandAsync`), and removes it at its end, since the service outlives every command it runs. The probes of FFprobe subscribe none. Thumbnails are blurhashed with `Blurhash.SkiaSharp`.
- **All console I/O goes through the `IIoService` of CliHelper** (`ConsoleIoService`) — never `Console` directly; this keeps services testable and output consistent. `AddCliHelper` registers it as a singleton, so the commands and the services write through one instance: a progress line left open by a service is closed by the next line, whoever writes it. Its `CancelKeyPress` is the Ctrl+C of the console. The log of the import goes on the standard error, and the standard output is left to the data, the help and the results of `-w -` (`WriteData`, `WriteDataLine`): `Program` gives `AddCliHelper` the `IoServiceOptions` with `IsLogOnStandardError`, so the colors and the progress rewritten in place follow the standard error, and with `IsTimeStampAdded`, so a line starts with the time stamp unless its write refuses it with `addTimeStamp: false`, as the notices around the log do (the banner with the version, the notice of a new release, the separator and the title of each video, "Dry Run"). The progress of a download, an encoding or an upload (`WriteProgress`) is stamped too: it is a line the next progress replaces on a terminal, and a line each in a redirected output, which tells when it was reached. The time left that a progress estimates is written by `TimeSpanExtensions.ToDurationString`, with its days when it is a day or more (`ETA: 1d 02:03:04`). A write continuing a line, like the `". Done"` after `Write("Waiting for batch created...")`, is not stamped, nor are the help and the exceptions (`WriteException`). The successes are in green (`WriteSuccessLine`). The errors, of the args and of the import alike, with the exceptions that explain them, go to the standard error with the log. `Main` writes the error ending the run through an io service of its own, created before the container, which stamps nothing.
- **No `ConfigureAwait(false)`** — this is an application, `CA2007` is disabled in `.editorconfig`. (This is the opposite of the Etherna SDK/library repos.)

## Issue tracker

Bugs and features are tracked in Jira project **EVI** (https://etherna.atlassian.net/projects/EVI). Branch names follow `feature/EVI-<id>-<slug>` / `improve/EVI-<id>-<slug>` / `fix/EVI-<id>-<slug>` — match this when creating branches. Release hotfixes use `hotfix/<version>` (e.g. `hotfix/0.3.12`); `dev` is the integration branch, `main` is stable; stable releases are tagged `v<version>` (which triggers the publish workflow).

# Coding Style

## General Principles

- Keep commits clean: only include changes strictly necessary for the task at hand.
- Never reference AI agents or assistants in commits or code — no agent names, no `Co-Authored-By` agent trailers, no "generated/assisted by" notes. Commit messages and code must read as the team's own work.
- Exceptions to these conventions are accepted when strictly necessary or when they significantly improve code quality. Justify with a comment where needed.
- All elements (usings, properties, methods, fields, enum members, etc.) are always alphabetically ordered within their respective sections.
- The properties of a DTO serialized to JSON are the exception: they are declared in the order of the keys they write, since System.Text.Json writes them in their declaration order, and never ordered with `[JsonPropertyOrder]`. The properties of a derived DTO are written before the ones of its base class, as for the YouTube `SourceMetadata` of a result line.
- Primary constructors are preferred everywhere the constructor is a simple parameter assignment.
- Keep code clean: remove unused variables, dead code, and redundant imports.
- Don't extract a private helper method for logic used in a single place — inline it. Reserve helpers for code shared by two or more call sites (or when extraction materially clarifies an otherwise long, complex method).
- Every source file starts with the standard AGPL-3.0 copyright header (`// Copyright 2022-present Etherna SA` … see any existing file).

## Naming

- **Classes/Structs**: PascalCase (`EncodingService`, `VideoUploaderService`, `ThumbnailFile`)
- **Interfaces**: `I` prefix (`IVideoProvider`, `IIoService`, `IFFmpegService`)
- **Async methods**: always `Async` suffix (`RunAsync`, `EncodeVideoAsync`, `UploadVideoAsync`)
- **Properties**: PascalCase, boolean `Is` prefix (`IsDryRun`)
- **Private fields**: `_camelCase` only when backing a same-named property; otherwise plain `camelCase`
- **Primary constructor parameters**: `camelCase` without underscore
- **Constants**: PascalCase (`ImporterIdentifier`, `DefaultTtlPostageStamp`)
- **Enums**: PascalCase type and members (`FFmpegBitrateReduction.Normal`, `FFmpegH264Preset.Medium`)
- **Namespaces**: `Etherna.VideoImporter.<Feature>` mirroring the folder under the root namespace (e.g. `Etherna.VideoImporter.Models.Domain`, `Etherna.VideoImporter.Services`)
- **Base classes**: `Base` suffix for abstract (`VideoMetadataBase`, `DirectoryBase`, `VideoImportResultBase`)
- **DTOs**: `Dto` suffix (`FFProbeResultDto`, `VideoImportResultDto`)
- **Options**: `<Service>Options` for the options of a service (`FFmpegServiceOptions`), `<Command>Options` and `<Command>Arguments` for the ones of a command (`EviCommandOptions`, `JsonCommandArguments`)

## Code Organization

- One class per file, filename matches class name
- Namespace mirrors folder structure exactly (under the `Etherna.VideoImporter` root namespace)
- Block-scoped namespaces: `namespace X { ... }` — NOT file-scoped
- Using directives at the top of the file, before the namespace block, always alphabetically ordered and kept to the minimum necessary
- No global usings — each file declares its own imports
- The orchestrator and the services of the import know no source: what is specific to a source stays in its provider, its metadata, its options and its command

## Comments

Principal comments (generally multiline, important):
```csharp
// Capital start, ending period.
// Continued on next line if needed.
```

Secondary/separator comments:
```csharp
//no space, no capital, no ending period
```

## Member Ordering Within a Class

Use principal-style section comments to delimit groups, in this order:

```csharp
// Consts.
// Fields.
// Constructors.
// Properties.
// Methods.
// Helpers.
```

## Class Design

- `abstract` for base classes with shared behavior (`VideoMetadataBase`, `DirectoryBase`, `VideoImportResultBase`)
- `sealed` where appropriate
- Primary constructors everywhere the constructor is a simple assignment:
  ```csharp
  public class MigrationService(
      ISwarmClient beeClient,
      Hasher hasher,
      IHlsService hlsService,
      IUFileProvider uFileProvider)
      : IMigrationService
  {
  }
  ```
- Constructor chaining for inheritance
- Extension methods for utility operations (`Extensions/`)

## Async Patterns

- Always suffix with `Async`
- `CancellationToken` propagation through processing pipelines
- Return `Task` or `Task<T>`, never `async void`
- **No `ConfigureAwait(false)`** — this is an application, and `CA2007` is disabled in `.editorconfig`

## Null Handling

- Nullable reference types enabled (`<Nullable>enable</Nullable>`)
- `ArgumentNullException.ThrowIfNull()` for parameter validation
- `is null` / `is not null` (not `== null`)
- Prefer `null` over `default` wherever the type admits it: optional parameter defaults, late-init member initializers (`= null!`, not `= default!`), returns and assignments. Keep `default` only where `null` can't apply: non-nullable value types (e.g. `CancellationToken cancellationToken = default`) and unconstrained generic type parameters.
- Throw expressions: `?? throw new InvalidOperationException()`

## Formatting

- Allman braces (opening brace on new line)
- 4-space indentation
- Expression-bodied members for single-expression methods/properties
- String interpolation; raw string literals for embedded multi-line text (see the details of the root commands)
- LINQ method chains: one operation per line, aligned
- Blank line between member sections

## C# Language Features

- Pattern matching: `is`, `is not`, type patterns, property patterns
- Switch expressions for multi-branch returns
- Primary constructors everywhere applicable
- Collection expressions: `[]`, `[..spread]` — prefer them over constructors to initialize any collection (`[]` not `new()`)
- Target-typed `new()` when type is clear from context (for non-collection types)
- Lock fields: prefer the dedicated `System.Threading.Lock` type (.NET 9+) over a plain `object` — more expressive, and the compiler enforces correct `lock` usage on it.

## LINQ

- Method syntax preferred over query syntax
- Fluent chaining, one operation per line for readability

## Dependency Injection

- Constructor injection exclusively
- `IIoService` for I/O abstraction (testability)
- Registration via `ServiceCollectionExtensions.AddImporterServices`, configuring each options class with the options of `evi`
- `AddTransient` by default; `AddSingleton` for `FFmpegService` and `IUFileProvider`
- A service reads the clock from the `TimeProvider` it injects (`VideoUploaderService`, `YoutubeDownloader`), never from `DateTime` or `DateTimeOffset`: the one of the system (`TimeProvider.System`) is registered as a singleton, and a test gives its own
- The video providers are registered by their own type, and `IResultReporterService` by `JsonResultReporterService`

## Testing (xUnit v3 + Moq)

`EthernaVideoImporter.Tests` mirrors `EthernaVideoImporter`. Tests run on **xUnit.net v3 over Microsoft Testing Platform**: `global.json` sets it as the `dotnet test` runner, so a project or a solution is passed with `--project`/`--solution`, never positionally. The test project is an executable (`OutputType` `Exe`) referencing `xunit.v3`. The xUnit analyzers run under `TreatWarningsAsErrors`: a call taking a `CancellationToken` gets `TestContext.Current.CancellationToken` (xUnit1051). The conventions are the ones of the other Etherna repos:

- One `<Class>Test` class for each class under test, in the same namespace and at the same path of the class
- `[Fact]` for basic tests, `[Theory]` with `[InlineData]`/`[MemberData]` for parameterized cases. A test method is public, so it can't take an internal type: a theory over the values of an internal enum takes their names (`nameof`), and parses them (`Enum.Parse`)
- Test names as `Member_ExpectedBehaviour`; AAA pattern with section comments: `// Setup.`, `// Action.`, `// Assert.`
- Moq for the collaborators that reach the outside (`IIoService`, `IGatewayService`, `IEthernaUserIndexClient`), the real SDK services for everything else (`ChunkService`, `VideoManifestService`, `HlsService`, a `UFileProvider` over files of a `TempDirectory`)
- Nothing touches the network. The outside is replaced by fakes that serve real clients from memory: `FakeYouTube` (an `HttpMessageHandler` under a real `YoutubeClient`: watch pages, streams, captions, playlists, channels) and `FakeSwarm` (a node over a local chunk store, behind a mocked `ISwarmClient` and `IGatewayService`). What FFmpeg and FFprobe read from a url can't be served from memory, since they are processes that read it by themselves: `FakeWebServer` serves the files of a temp directory on the loopback interface, on a free port, and `FakeWebServer.BuildUFileProvider` builds the file provider that reads them with real http clients
- The clock of a service is a `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing`) where a test has to move it, as the tests of the time left of a progress do: with `Advance` from a mocked call, or with `AutoAdvanceAmount` when nothing of the test runs between two reads of the clock. It is `TimeProvider.System` where a test only needs the service
- The tests that run the FFmpeg binaries are `[FFmpegFact]`: they generate their small media with `FFmpegSamplesFixture`, and are skipped where FFmpeg is not installed. What the real FFmpeg can't be asked for, like ending before its output is read, is tested with a shell script in its place, in the custom FFmpeg folder: a plain `[Fact]`, declared `[UnsupportedOSPlatform("windows")]` and skipped there
- The tests that read or redirect the console (also the ones of the code that still writes on it directly) are in the `ConsoleCollection`, which runs alone
- **Open bugs.** A test asserts the right behaviour also when the code is still wrong: it is a plain `[Fact]`/`[FFmpegFact]` that stays red until the bug is fixed. The failing tests of a run are the open bugs, tracked on Jira and closed before the release. Never skip such a test, and never assert a wrong behaviour to keep it green. The issue names its test, the test code carries no issue key
- `ProgramTest` calls `Program.Main`, which builds the real services: a run that reached the import would open the browser sign-in and import for real. So no test there can start an import, not even when what it asserts stops working: a run asks for the help, or its args are refused for two independent reasons, the second being a command or a source that is missing, or an argument too many. What only one check refuses (a second json list) is asserted on the command, never through `Main`. The tests run in an executable of their own, so a test reading the exit code runs the program in the dotnet host of the runtime running the tests. What the args configure in the services is read from the container that `Program.ConfigureServices` fills, without executing anything
- A command is tested on the tree the program registers (`EviCommandFactory`), from a container holding the services its commands ask for (a mocked `IEthernaVideoImporter`), with `RunAsync` on the args of a whole command line: a sub command reads the options of its parent, so it can't run alone. An options class is tested through `ParseArgs`. CliHelper writes the help as data of the program, with `WriteData`, in parts, its headers and names in their colors: a test reads it whole with `GetWrittenData()` on the mocked io service

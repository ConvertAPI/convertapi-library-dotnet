# Changelog

All notable changes to this project will be documented in this file.

The format is based on Keep a Changelog and this project adheres to Semantic Versioning.

## [Unreleased]

## [3.5.0] - 2026-12-04

### Added
- `ConverterParameterRangeDto.Separators` and `ConverterParameterRangeDto.ValidateIncrementSequence`, read from the
  API's `x-ca-range` extension when it sends them. On a string parameter, a range without separators limits the text's
  length (for example `FileName`, 1 to 200 characters); a range with separators is a page range (`PageRange`): digits
  and those separators only, every number between `From` and `To`, and in increasing order when
  `ValidateIncrementSequence` is true. Both are null when the API does not send them.

### Fixed
- `ConverterCatalog` returned no `Range` for parameters whose range is only in the API's `x-ca-range` extension, which
  is every string parameter with a range: `FileName` on 332 converters, `PageRange` on 62 and `WorksheetIndex` on 3.
  The catalog now reads `x-ca-range` and falls back to the schema's `minimum` and `maximum`. Numeric parameters return
  the same ranges as before.

## [3.4.0] - 2026-12-04

### Added
- Per-instance server, token and HTTP client, so one process can call different ConvertAPI servers and accounts
  at the same time, for example `https://eu-v2.convertapi.com` for EU customers and the global server for the
  rest: `new ConvertApi(new ConvertApiOptions { BaseUri = ConvertApiServers.Eu, ApiToken = token })`. Such an
  instance sends every request it makes (conversions, `GetUserAsync`, `GetConverterInfo`) to its own server
  with its own token, and never changes the static `ConvertApi.ApiBaseUri` or `ConvertApi.ApiToken`. A setting
  left null falls back to the static one, read at each request as before.
- `ConvertApiFileParam` constructors that take a `ConvertApi` instance, for example
  `new ConvertApiFileParam(convertApi, "file.docx")`, upload with that instance's server, token and client.
  The constructors without an instance upload with the static settings, as before.
- `new ConverterCatalog(convertApi)` reads the catalog from that instance's server with its client.
- `ConvertApiServers` lists every server on https://www.convertapi.com/docs/servers-location: `Global`
  (`v2`, the default), `Eu` (`eu-v2`), `Uk` (`uk-v2`), `Us` (`us-v2`), `Ca` (`ca-v2`), `As` (`as-v2`,
  Singapore), `Jp` (`jp-v2`) and `Au` (`au-v2`).
- `ConverterCatalog.RefreshInterval` keeps the catalog current in a long-running service without calling
  `Reload()`: `new ConverterCatalog(convertApi) { RefreshInterval = TimeSpan.FromHours(1) }`. The first read after
  the interval loads the catalog again; reads made meanwhile return the catalog already loaded, so concurrent reads
  send one request. If that load fails, reads keep the catalog they have and the load is tried again a minute later
  (or after the interval, if shorter). The first load and `Reload()` still throw on failure. Without the setting the
  catalog is loaded once and refreshed only by `Reload()`, as before.

### Changed
- `ConvertAsync` on an instance created with `ConvertApiOptions`, or with a file parameter created with an
  instance, throws `ArgumentException` before converting when a file is on a different server than the instance
  converts on: uploaded there, given as a FileId with an instance of that server, or an earlier result or
  uploaded file from there. A result keeps this restriction when it was produced from a file that had it, even by
  an instance without settings. Code that uses only the static settings is not affected.
- `ConvertAsync` reads the server once, when it starts, and sends the conversion there. A change to
  `ConvertApi.ApiBaseUri` while its uploads are still running no longer moves the conversion to the new server.
- A literal `new ConvertApi(null)` no longer compiles because it matches two constructors; it always threw
  `ArgumentNullException`. `new ConvertApi((string)null)` still compiles and throws as before. The same holds
  for `new ConvertApiFileParam(null, ...)` with a literal null name: cast it, `(string)null`.

### Fixed
- The first synchronous read of a `ConverterCatalog` (`GetAllConverters`, `GetConverter`, `GetConvertersByTags`,
  `GetTags`) no longer deadlocks when called on a UI thread or in a classic ASP.NET request. It now loads the
  catalog on the thread pool. A refresh made by `RefreshInterval` does the same.

## [3.3.0] - 2026-11-12

### Added
- When no token is set in code, the SDK reads it from the `CONVERTAPI_TOKEN` environment variable, so
  `new ConvertApi()` works without a token in the source. A token set in code (`new ConvertApi("...")` or
  `ConvertApi.ApiToken`) always comes first. The variable is read at each request.
- With no token in code or in the variable, uploads, `ConvertAsync` and `GetUserAsync` throw a
  `ConvertApiException` with status 401 that says how to set the token, before anything is sent. Earlier
  versions uploaded the input files first and then got a 401 from the API.
- `new ConvertApi("")` and `new ConvertApi(null)` still throw `ArgumentNullException`; its message now names
  `CONVERTAPI_TOKEN`.
- The message of a `ConvertApiException` with status 401 or 403 says what to do and links to the page that
  helps: "The API token is missing or invalid. Find or get your token at ..." and "No conversions left or the
  account is suspended. Plans: ...". The exception type, `StatusCode` and `Response` are unchanged.
- XML documentation (`ConvertApi.xml`) ships in the package, so IntelliSense describes `ConvertAsync`,
  `ConvertApiFileParam`, the save and delete helpers and `ConvertApiException`, including what 401 and 403 mean.

### Fixed
- `SaveFileAsync` and `SaveFilesAsync` replace an existing file instead of writing over its start. They
  open it with `FileInfo.OpenWrite`, which does not truncate, and did not cut it to the new length, so a
  result saved over a longer file kept that file's trailing bytes and came out corrupt: a 146,734-byte PDF
  saved over a 400,000-byte file stayed 400,000 bytes. Every version since 2.0.0 (2018) has this bug.
  Hidden and system files on Windows are still written, as before.
- `SaveFileAsync`, `SaveFilesAsync` and `FileStreamAsync` throw a `ConvertApiException` (with the status and the
  body) when the download answers anything but 200 OK. Earlier versions returned the error page as the file, so
  `SaveFileAsync` wrote it into the output file, replacing a good one. Now no file is written.

### Changed
- `SaveFilesAsync(outputDirectory)` creates the folder if it does not exist, instead of throwing
  `DirectoryNotFoundException`. An empty path still means the current directory, and an empty result list
  still saves nothing and creates no folder.
- `SaveFilesAsync` checks the folder before downloading anything:
  - A folder that cannot be created now throws before the download, with the exception
    `Directory.CreateDirectory` throws, for example `UnauthorizedAccessException` (which is not an
    `IOException`) when the parent folder is read-only. 3.2.2 downloaded the first file and then threw
    `DirectoryNotFoundException`.
  - It throws `ArgumentException` when the path is blank, is an existing file, or looks like a result file
    name, such as `SaveFilesAsync("result.pdf")` for PDF results, which would otherwise create a folder named
    `result.pdf`. To save one result as a file, call `SaveFileAsync`. To use a new folder whose name has an
    extension, end the path with a slash: `SaveFilesAsync("archive.pdf/")`.
- Unit tests (`ConvertApi.Tests`, NUnit) run in the `build` check of every pull request. The check fails if
  no test runs.
- The package readme on nuget.org is the repository's `README.md`; the separate `ConvertApi/docs/README.md`
  had drifted and is removed. The publish workflow tags the packed copy's links `utm_source=nuget`.
- Package metadata: the nuget.org project link goes to the C# page on convertapi.com, the description is plain
  ASCII and names the formats, the tags add common searches (word-to-pdf, pdf-to-word, excel-to-pdf and others,
  and a bare `to`, without which nuget.org never finds the package for searches like "docx to pdf") and drop the
  misspelled `prdf-extract` and `pdf2extract`. The icon is embedded in the package instead of the deprecated
  `PackageIconUrl`.
- README: a quick start, C# task sections, and snippets that run as copied on Windows, macOS and Linux.
  They save to a relative `output` folder they create, use `ConvertApiFile` (not `ProcessedFile`),
  `FitToSize` (not the ignored `ScaleImage` and `ScaleProportions`) and the current converter names.

## [3.2.2] — 2026-10-26

### Changed
- The package declares its license as `MIT` (`PackageLicenseExpression`), matching the repository's
  `LICENSE` file. It used the deprecated `PackageLicenseUrl` pointing at the website's terms, so nuget.org
  and license scanners showed no recognised license.

## [3.2.0] — 2026-10-16

### Removed
- The `netcoreapp3.1` target. The package now ships a single `netstandard2.0` assembly, which every
  supported .NET (and .NET Framework 4.6.2+) already uses; .NET Core 3.1 has been out of support since
  December 2022. The library had no `netcoreapp3.1`-specific code, so the public API is unchanged. Apps
  still on .NET Core 3.1 now resolve the `netstandard2.0` build instead.

### Changed
- Examples target `net10.0` (were `net6.0`, out of support since November 2024), and `SplitPDF` builds
  against the library in this repository instead of the `ConvertApi` 3.1.2 package.
- Dependabot opens weekly pull requests for GitHub Actions and NuGet dependencies.
- `Newtonsoft.Json` dependency 13.0.1 → 13.0.4 (the minimum version apps now resolve).

## [3.1.19] — 2026-10-16

### Security
- Bump `Microsoft.OpenApi.Readers` 1.6.23 → 1.6.31, fixing the high-severity YAML alias-expansion
  denial of service [GHSA-7pxr-59rr-hqj2](https://github.com/advisories/GHSA-7pxr-59rr-hqj2)
  (patched in 1.6.30). No API change: the converter catalog returns the same converters and tags.

### Changed
- Releases are now cut from a GitHub Release `v{version}`; the package version comes from the tag.
  The build now fails on any high or critical advisory in the dependency graph.
- Package metadata: repository URL points to `convertapi-library-dotnet`, the description no longer
  names specific .NET versions, release notes link to GitHub Releases, and a symbol package (`.snupkg`)
  is published alongside.

## [3.1.15-dev] — 2026-05-14

### Added
- `IConverterCatalog.SearchConvertersAsync(string query)` — async-canonical form of search.
- `IConverterCatalog.SearchConverters(string query)` — sync overload taking a single string.

### Changed
- **Search is now server-side.** `SearchConverters` and `SearchConvertersAsync` hit the
  server's `/info/openapi?q=...` endpoint on every call instead of running a local scorer
  against the cached OpenAPI document. Results are returned in server-computed relevance
  order. This consolidates ranking logic in one place so SDKs and direct API consumers
  see the same results, and lets scoring tweaks ship without an SDK release. Requires a
  ConvertAPI server build that supports the `?q=` filter; older self-hosted servers will
  not return useful results.
- The existing `SearchConverters(string[] terms)` overload now joins terms with spaces and
  delegates to the new server-backed implementation. Callers don't need to change code,
  but ranking and result count may differ from the previous local scorer.

### Removed
- The in-SDK search scorer (token weighting, format-pair bonuses, virtual converter
  synthesis). Moved to the server.

## [3.1.8-dev] — 2025-11-26

### Changed
- Start next development cycle as `-dev` prerelease: bump version to `3.1.8-dev` (assembly/file version `3.1.8.0`).

## [3.1.7-dev] — 2025-11-25

### Added
- Add `ConverterCatalog` service and demo project for handling ConvertAPI converters.

### Changed
- Downgrade `GetConverterInfoDemo` target framework to .NET 6.0.
- Start next development cycle as `-dev` prerelease: bump version to `3.1.7-dev` (assembly/file version `3.1.7.0`).
- This is a development snapshot; entries will accumulate here until the next stable release.

### Fixed
- Fix `Representation` parameter handling in `ConverterCatalog` (#67).

## [3.1.6] — 2025-11-12

### Added
- Add `UploadOnceReuseTwice` example project for reusing uploaded files in multiple conversions (08dede5)
- Add `GetConverterInfoDemo` example and implement `GetConverterInfo` method (c9500df)
- Add `DeleteFiles` example and implement `DeleteFilesAsync` method (dd7e5d7)

### Changed
- Refactor `ConvertApiFiles` to `ConvertApiFile` across the codebase for clarity and consistency (46e77ef, 721b5ec)
- Upgrade all example projects to .NET 6 for performance and modern SDK features (c0428d3)
- Rename `GetValueAsync` to `GetUploadedFileAsync` (mark old name obsolete) and update `UploadOnceReuseTwice` example (868e16d)
- Enhance `ConvertApiFileParam` constructor validation (4557675)
- Make `UploadOnceReuseTwice` example more robust with dynamic test file path resolution (a4a6e4b)
- Make `CopyToAsync` awaitable in `ConvertApiExtension` for improved asynchronous handling (9839cf5)

### Merged
- Merge pull request #65 from `ConvertAPI/develop` (86f0220)
- Merge remote-tracking branch `origin/develop` into `develop` (5ef1683)

<!--
Compare links can be added once tags are in place, e.g.:
[3.1.6]: https://github.com/ConvertAPI/convertapi-dotnet/compare/v3.1.5...v3.1.6
-->

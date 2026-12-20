<h1 align="center">
  vatSys Extension Template
</h1>

<h3 align="center">
  A batteries-included template for building vatSys extensions.

  [![GitHub Workflow Status](https://img.shields.io/github/actions/workflow/status/YuKitsune/VatSysExtensionTemplate/build.yml?branch=main)](https://github.com/YuKitsune/VatSysExtensionTemplate/actions/workflows/build.yml)
  [![License](https://img.shields.io/github/license/YuKitsune/VatSysExtensionTemplate)](https://github.com/YuKitsune/VatSysExtensionTemplate/blob/main/LICENSE)
  [![Latest Release](https://img.shields.io/github/v/release/YuKitsune/VatSysExtensionTemplate?include_prereleases)](https://github.com/YuKitsune/VatSysExtensionTemplate/releases)
  [![built with Fallout](https://img.shields.io/badge/built%20with-Fallout-F5C800?logo=data%3Aimage%2Fsvg%2Bxml%3Bbase64%2CPHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHZpZXdCb3g9IjAgMCAyNCAyNCI%2BPGNpcmNsZSBjeD0iMTIiIGN5PSIxMiIgcj0iMTIiIGZpbGw9IiNGNUM4MDAiLz48ZyBmaWxsPSIjMTExIj48Y2lyY2xlIGN4PSIxMiIgY3k9IjEyIiByPSIzLjEiLz48cGF0aCBkPSJNOS45OSA5LjAyQTMuNiAzLjYgMCAwIDEgMTQuMDEgOS4wMkwxOC40OSAyLjM4QTExLjYgMTEuNiAwIDAgMCA1LjUxIDIuMzhaTTE1LjU5IDExLjc1QTMuNiAzLjYgMCAwIDEgMTMuNTggMTUuMjRMMTcuMDkgMjIuNDNBMTEuNiAxMS42IDAgMCAwIDIzLjU3IDExLjE5Wk0xMC40MiAxNS4yNEEzLjYgMy42IDAgMCAxIDguNDEgMTEuNzVMMC40MyAxMS4xOUExMS42IDExLjYgMCAwIDAgNi45MSAyMi40M1oiLz48L2c%2BPC9zdmc%2B)](https://github.com/Fallout-build/Fallout)
</h3>

> [!NOTE]
> This is a template, and not a framework. It is a starting point for your extension. Change anything that you want to: the projects, the libraries, the build, the workflows, and this README.

## What's Included

- **[vatSys Extensions](https://github.com/YuKitsune/vatSysToolbox):** The common code that vatSys extensions need. Used for showing errors, WPF views, background work, and inter-plugin messaging.
- **[MediatR](https://github.com/LuckyPennySoftware/MediatR):** Handles commands and requests between the extension and `MyExtension.Core`. It also handles the messages from other plugins.
- **[MVVM Community Toolkit](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/):** Provides MVVM primitives and lightweight messaging for the WPF views.
- **[Polyfill](https://github.com/SimonCropp/Polyfill):** Adds the newer C# features and .NET APIs to .NET Framework 4.7.2.
- **[xUnit](https://xunit.net/), [Shouldly](https://docs.shouldly.org/), and [NSubstitute](https://nsubstitute.github.io/):** Test `MyExtension.Core`. The tests do not need vatSys, so they run on Windows, macOS, and Linux.
- **[Fallout](https://github.com/Fallout-build/Fallout):** Builds the extension. It compiles, tests, installs, packages, and releases the extension.
- **[ILRepack](https://github.com/gluck/il-repack):** Merges the dependencies into the extension assembly to prevent dependency conflicts with other extensions and plugins. See [ILRepack](#ilrepack).
- **[release-please](https://github.com/googleapis/release-please):** Creates releases, manages the changelog, and the version files. See [Distribution](#distribution).
- **GitHub workflows:** Build and test each push and pull request, and upload the extension and the plugin to each release.

## Getting Started

### Prerequisites

You can build and test _most_ of the extension on Windows, macOS, or Linux using the [.NET SDK 10.0.401 or later](https://dotnet.microsoft.com/download).

To build the extension, a Windows computer with [.NET Framework 4.7.2](https://dotnet.microsoft.com/download/dotnet-framework) or later is required.
If vatSys is not installed, it will be downloaded during the build process.

To run the extension in vatSys, the [vatSys Extension Host](https://github.com/YuKitsune/vatSysToolbox/tree/main/source/VatSysExtensionHost) must be installed in vatSys.

### Creating your repository

Select **Use this template** on GitHub to make your repository, then clone it.

### Installing Fallout

The build process uses [Fallout](https://github.com/Fallout-build/Fallout).
To install it, run this command in the root of the repository:

```shell
dotnet tool restore
```

Then run the build targets with `dotnet fallout <target>`. For example:

```shell
dotnet fallout Compile
```

If you do not want to install the tool, use the build scripts in place of `dotnet fallout`: `./build.sh` on macOS and Linux, or `.\build.cmd` on Windows.

### Configuring GitHub

release-please opens the release pull request with the `GITHUB_TOKEN` of the workflow. 
GitHub does not let `GITHUB_TOKEN` open pull requests unless you allow it.
In **Settings** > **Actions** > **General**, select **Allow GitHub Actions to create and approve pull requests**.

### Bootstrapping the extension

The template uses these names:

- `My Extension`: The display name of the extension shown in vatSys.
- `MyExtension`: The name of the projects, the solution, the assemblies, the root namespaces, and the extension directory. **It must be a valid C# namespace.**
- `dev.example.my-extension`: The extension ID, and mailbox name. Other plugins use this name to send messages to your extension. Use a lowercase [reverse DNS name](https://en.wikipedia.org/wiki/Reverse_domain_name_notation).

To replace them with the names of your extension:

1. Run the `Bootstrap` target:

    ```shell
    dotnet fallout Bootstrap --extension-name "Hold Extension" --project-name HoldExtension --mailbox-name dev.example.hold
    ```

2. Commit the changes.

The `Bootstrap` target will configure the project with the values you provide.

### Installing the extension

To compile the extension and install it into vatSys for testing, run this command on Windows:

```shell
dotnet fallout install-extension --profile-name "<profile name>"
```

The `Debug` configuration installs the extension package to `Documents\vatSys Files\Profiles\<profile name>\Plugins\MyExtension - Debug.vsext`.
Without `--profile-name`, the build installs the extension globally, to `<vatSys directory>\bin\Plugins`.
The vatSys directory is usually in Program Files, which may require administrator privileges.

The `install-extension` target installs the extension.
While vatSys runs, you can run `install-extension` again, and then select **Reload** in the Extension Manager to load the new build.

The [vatSys Extension Host](https://github.com/YuKitsune/vatSysToolbox/tree/main/source/VatSysExtensionHost) must be installed to load it.
To install the plugin instead, use `install-plugin`.
**Do not install both, because vatSys will run the extension twice.**

To remove the extension:

```shell
dotnet fallout Uninstall --profile-name "<profile name>"
```

### Testing the extension

To run the tests:

```shell
dotnet fallout Test
```

The tests do not use vatSys. You can run them on Windows, macOS, and Linux.

The `build` workflow runs the tests for each push and pull request to `main`.
The `Package` target also runs them, so the tests must pass before the extension can be released.

## Project Structure

- `MyExtension`: The vatSys extension. It connects vatSys to the logic in `MyExtension.Core`. This is the only project that references vatSys.
- `MyExtension.Core`: The logic of the extension. It targets .NET Framework 4.7.2 for the extension, and .NET 10, so you can develop it on Windows, macOS, and Linux.
- `MyExtension.Tests`: The xUnit tests of `MyExtension.Core`.
- `build`: The Fallout build. It compiles, tests, installs, packages, and releases the extension.

```mermaid
flowchart LR
    vatSys["vatSys"]
    Extension["MyExtension"]
    Core["MyExtension.Core"]
    Tests["MyExtension.Tests"]

    Extension --> vatSys
    Extension --> Core
    Tests --> Core
```

### The example counter

The template contains a small example, so you can see how the projects work together. 
Replace it with the functionality of your extension.

1. In vatSys, select `My Extension` in the `Tools` menu. The extension opens the counter window.
2. The window shows the value of the counter. When you click `INCREMENT`, the `CounterViewModel` sends an `IncrementCounterRequest` using MediatR.
3. The `IncrementCounterHandler` in `MyExtension.Core` adds one to the `Counter`, and returns the new value.
4. The view model sets its `Count` property to the new value, and the window shows it.

```mermaid
flowchart LR
    subgraph Extension["MyExtension"]
        View["CounterView"]
        ViewModel["CounterViewModel"]
    end
    subgraph Core["MyExtension.Core"]
        Handler["IncrementCounterHandler"]
        Counter["Counter"]
    end

    View -- binds to --> ViewModel
    ViewModel -- IncrementCounterRequest --> Handler
    Handler --> Counter
```

The view model uses the [MVVM Community Toolkit](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/).
`MyExtension.Tests` tests the handlers and the counter.

## Extension and plugin

The extension is the main build. The plugin build exists only for compatibility: it is for the users who do not use the vatSys Extension Host.

Each user makes one of these two choices:

1. Install the vatSys Extension Host, and your extension (the `.vsext` file).
2. Install your plugin (the `.zip` file), without the extension host.

A user cannot do both. If both are installed, vatSys runs your extension two times.

```mermaid
flowchart LR
    subgraph WithHost["Choice 1: with the extension host"]
        vatSys1["vatSys"] -- loads --> Host["vatSys Extension Host"]
        Host -- "starts, stops, reloads" --> Extension["MyExtension.vsext"]
    end

    subgraph WithoutHost["Choice 2: without the extension host"]
        vatSys2["vatSys"] -- loads --> Plugin["MyPlugin.dll"]
    end
```

`MyExtension` builds in two ways:

- **Extension** (the default build): `Extension` implements `IExtension`, and `extension.json` describes it. The [vatSys Extension Host](https://github.com/YuKitsune/vatSysToolbox/tree/main/source/VatSysExtensionHost) loads it, and can start, stop, and reload it while vatSys runs.
- **Plugin** (`-p:BuildAsPlugin=true`): Adds a `Plugin` class inheriting from `ExtensionToPluginAdapter`, which runs the extension as a traditional vatSys plugin. vatSys loads it when it starts, without the extension host.

`Extension.StopAsync` must undo everything that `Extension.StartAsync` did, suhc as removing the menu items, closing windows, unsubscribe from the events, etc.
`Extension` keeps an undo action for each step of the start. See [VatSysExtensions.Hosting](https://github.com/YuKitsune/vatSysToolbox/blob/main/source/VatSysExtensions.Hosting/README.md) for the details.

The `Compile` target makes both builds.
The `Package` target makes a `.vsext` package for the extension and a zip file for the plugin. Both are uploaded in the GitHub release.
To make only one of them, set `--build-extension false` or `--build-plugin false`.

## Distribution

The template uses [release-please](https://github.com/googleapis/release-please) and [Conventional Commits](https://www.conventionalcommits.org/) to make releases:

1. When you push commits to `main`, the `build` workflow compiles the extension and runs the tests.
2. The `release-please` workflow opens or updates the release pull request. The pull request updates `CHANGELOG.md` from the commit messages, and updates `version.txt` and `extension.json` with the next version number.
3. When you merge the release pull request, release-please creates the `v<version>` tag and the GitHub release. The release notes are the new entry in `CHANGELOG.md`.
4. The `release-please` workflow then starts the `release` workflow on the tag. The `Release` target builds the extension and the plugin, and uploads both to the release.

The release contains two files:

- `MyExtension.<version>.vsext`: The extension which for the extension host to load.
- `MyPlugin.<version>.zip`: The plugin. It contains the plugin assembly, `unblock-dlls.bat`, `CHANGELOG.md`, and `version.txt`.

On `main` and on release tags, the build uses the version in `version.txt`.
On other branches, the version is `0.0.0-dev.<UTC time of the build>+<short commit hash>` (for example, `0.0.0-dev.20260101120000+1a2b3c4`). So each build has a different version. To force a specific version, set `--force-version`.

### ILRepack

All plugins and extensions are loaded into the same process.
If two extensions or plugins use different versions of the same assembly (for example, VatSysExtensions.Core or MediatR), only one of those versions can be loaded, so one of the plugins would end up with the incorrect version.

To prevent this, the build uses [ILRepack](https://github.com/gluck/il-repack) to merge all the other dependencies into the assembly of each build: `MyExtension.dll` for the extension, and `MyPlugin.dll` for the plugin.
Each extension then has its own copy of its dependencies, inside its own assembly.

Some assemblies must stay separate.
For example, [Harmony](https://github.com/pardeike/Harmony) shares the patches of all the plugins that use it.
If you merge it into your extension, that shared state can break.

To keep an assembly separate, add its file name to `RepackExcludedAssemblyFileNames` in `build/Build.cs`.

```csharp
static readonly string[] RepackExcludedAssemblyFileNames =
[
    // Harmony must stay a separate assembly. Do not merge it into the extension assembly.
    "0Harmony.dll",
];
```

## Resources

- [vatSys Extensions](https://github.com/YuKitsune/vatSysToolbox)
- [Fallout](https://github.com/Fallout-build/Fallout)

using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Fallout.Common;
using Fallout.Common.CI.GitHubActions;
using Fallout.Common.Git;
using Fallout.Common.IO;
using Fallout.Common.Tooling;
using Fallout.Common.Tools.DotNet;
using Fallout.Common.Tools.GitHub;
using Fallout.Common.Tools.ILRepack;
using Octokit;
using Serilog;
using VatSysExtensions.Fallout;

// The project builds as a vatSys extension (Build.Extension.cs), and as a vatSys plugin (Build.Plugin.cs).
// The targets in this file call the methods of both.
// If you build only one of them, delete its file, and remove its calls from the targets.
[SupportedOSPlatform("Windows")]
[GitHubActions(
    "build",
    GitHubActionsImage.WindowsLatest,
    OnPushBranches = ["main"],
    OnPullRequestBranches = ["main"],
    InvokedTargets = [nameof(Compile), nameof(Test)],
    FetchDepth = 0)]
// The release-please workflow starts this workflow on the release tag, after it creates the release.
// A tag that GITHUB_TOKEN pushes does not start other workflows, but a workflow dispatch does.
[GitHubActions(
    "release",
    GitHubActionsImage.WindowsLatest,
    On = [GitHubActionsTrigger.WorkflowDispatch],
    InvokedTargets = [nameof(Release)],
    ImportSecrets = [nameof(GitHubToken)],
    EnableGitHubToken = true,
    FetchDepth = 0,
    WritePermissions = [GitHubActionsPermissions.Contents])]
partial class Build : FalloutBuild
{
    [Parameter("Configuration to build - Default is 'Debug' when running locally, or 'Release' when running on a build server.")]
    readonly Configuration Configuration = IsLocalBuild ? Configuration.Debug : Configuration.Release;

    public static int Main () => Execute<Build>();

    [Parameter("Build the extension. The default is true.")]
    readonly bool BuildExtension = true;

    [Parameter("Build the plugin. The default is true.")]
    readonly bool BuildPlugin = true;

    [Parameter("The name of the vatSys profile to install the extension to. If empty, the extension is installed globally (usually in Program Files).")]
    readonly string ProfileName;

    [Parameter("Path to vatSys.exe. If empty, the build downloads vatSys.")]
    readonly AbsolutePath VatSysExePath;

    [Secret]
    [Parameter("GitHub token for uploading the extension and the plugin to the release")]
    readonly string GitHubToken;

    [GitRepository]
    readonly GitRepository GitRepository;

    [Parameter("Version to use instead of the version in version.txt (e.g. 1.0.0-rc1)")]
    readonly string ForceVersion;

    // The release files are {ReleaseName}Extension.{version}.vsext and {ReleaseName}Plugin.{version}.zip.
    // The Bootstrap target sets the name to the project name without an Extension or Plugin suffix.
    const string ReleaseName = "VSCS";

    // ILRepack does not merge these assemblies into the extension assembly
    static readonly string[] RepackExcludedAssemblyFileNames =
    [
        // Harmony must stay a separate assembly. Do not merge it into the extension assembly.
        // "0Harmony.dll",
    ];

    AbsolutePath ExtensionProjectPath => RootDirectory / "source" / "VSCSExtension" / "VSCSExtension.csproj";
    AbsolutePath TestsProjectPath => RootDirectory / "source" / "VSCSExtension.Tests" / "VSCSExtension.Tests.csproj";

    // release-please keeps the release version in this file
    AbsolutePath VersionFilePath => RootDirectory / "version.txt";

    // The time that the build started. All the files of a build that is not a release get the same version from it.
    readonly DateTime BuildTime = DateTime.UtcNow;

    Target Compile => _ => _
        .DependsOn(BuildFrontend)
        .Executes(async () =>
        {
            Assert.True(
                BuildExtension || BuildPlugin,
                "BuildExtension and BuildPlugin are both false, so the build has nothing to compile");

            var version = GetVersion();
            var vatSysExePath = await GetVatSysExePath();
            Log.Information(
                "Building version {Version} with configuration {Configuration}",
                version,
                Configuration);

            // Each build merges its dependencies into its assembly (see RepackAssembly)
            if (BuildExtension)
            {
                CompileExtension(vatSysExePath, version);
                RepackAssembly(vatSysExePath, ExtensionBuildOutputDirectory, ExtensionAssemblyFileName);
            }

            if (BuildPlugin)
            {
                CompilePlugin(vatSysExePath, version);
                RepackAssembly(vatSysExePath, PluginBuildOutputDirectory, PluginAssemblyFileName);
            }
        });

    // After Compile, when both run: the architecture tests read the extension's assembly that Compile builds
    Target Test => _ => _
        .After(Compile)
        .Executes(() =>
        {
            DotNetTasks.DotNetTest(s => s
                .SetProjectFile(TestsProjectPath)
                .SetConfiguration(Configuration));
        });

    // InstallExtension installs the package of a debug build. The Release target requires the release configuration.
    Target Package => _ => _
        .DependsOn(Compile)
        .DependsOn(Test)
        .Executes(() =>
        {
            if (BuildExtension)
            {
                PackageExtension();
            }

            if (BuildPlugin)
            {
                PackagePlugin();
            }
        });

    // Uninstalls both the extension and the plugin, so that vatSys does not run an old build of the other one.
    Target Uninstall => _ => _
        .Executes(() =>
        {
            UninstallExtension();
            UninstallPlugin();
        });

    Target InstallExtension => _ => _
        .DependsOn(Package)
        .DependsOn(Uninstall)
        .Executes(() =>
        {
            Assert.True(BuildExtension, "Cannot install the extension, because BuildExtension is false");
            InstallExtensionInternal();
        });

    Target InstallPlugin => _ => _
        .DependsOn(Compile)
        .DependsOn(Uninstall)
        .Executes(() =>
        {
            Assert.True(BuildPlugin, "Cannot install the plugin, because BuildPlugin is false");
            InstallPluginInternal();
        });

    Target Release => _ => _
        .DependsOn(Package)
        .Requires(() => GitHubToken)
        .Requires(() => GitRepository)
        .Requires(() => Configuration == Configuration.Release)
        .Executes(async () =>
        {
            var version = GetVersion();
            var tagName = $"v{version}";

            // release-please creates the release. This target only uploads the extension and the plugin to it.
            Log.Information("Finding GitHub release {TagName}", tagName);

            var credentials = new Credentials(GitHubToken);
            var githubClient = new GitHubClient(new ProductHeaderValue("fallout-build"))
            {
                Credentials = credentials
            };

            var repositoryOwner = GitRepository.GetGitHubOwner();
            var repositoryName = GitRepository.GetGitHubName();

            var release = await githubClient.Repository.Release.Get(repositoryOwner, repositoryName, tagName);
            Log.Information("Release found: {ReleaseUrl}", release.HtmlUrl);

            if (BuildExtension)
            {
                await UploadPackages(githubClient, release, ExtensionPackageDirectory);
            }

            if (BuildPlugin)
            {
                await UploadPackages(githubClient, release, PluginPackageDirectory);
            }
        });

    // Locates or downloads vatSys, and returns the path to the vatSys.exe file.
    async Task<AbsolutePath> GetVatSysExePath()
    {
        return VatSysExePath ?? await VatSysBuildTasks.FindOrDownloadVatSys();
    }

    // Merges all the dependencies into the extension assembly, and deletes the merged files.
    void RepackAssembly(AbsolutePath vatSysExePath, AbsolutePath outputDirectory, string assemblyFileName)
    {
        var mainAssembly = outputDirectory / assemblyFileName;
        var assembliesToMerge = outputDirectory
            .GlobFiles("*.dll")
            .Except([mainAssembly, ..RepackExcludedAssemblyFileNames.Select(f => outputDirectory / f)])
            .ToArray();

        if (!mainAssembly.FileExists())
        {
            throw new Exception($"Main assembly not found: {mainAssembly}");
        }

        if (assembliesToMerge.Length == 0)
        {
            Log.Information("No assemblies found to repack, skipping");
            return;
        }

        // Do not internalize: the extension host finds the VatSysExtensions.Hosting types by their public full names
        var settings = new ILRepackSettings()
            .SetAssemblies([mainAssembly.ToString(), ..assembliesToMerge.Select(a => a.ToString())])
            .SetInternalize(false)
            .SetParallel(true)
            .SetOutput(mainAssembly.ToString())
            .SetLib(outputDirectory.ToString())  // Tell ILRepack where to find referenced assemblies
            // vatSys's own assemblies, used by the "Say Again" feature
            .AddProcessAdditionalArguments($"--lib:\"{vatSysExePath.Parent}\"");

        Log.Information("Repacking {Count} assemblies into {MainAssembly}", assembliesToMerge.Length, mainAssembly);
        foreach (var assembly in assembliesToMerge)
        {
            Log.Information("  - {Assembly}", assembly.Name);
        }

        ILRepackTasks.ILRepack(settings);

        foreach (var assembly in assembliesToMerge)
        {
            assembly.DeleteFile();
        }
    }

    // Uploads each file in the directory to the release
    static async Task UploadPackages(GitHubClient githubClient, Octokit.Release release, AbsolutePath packageDirectory)
    {
        foreach (var packagePath in packageDirectory.GetFiles())
        {
            await using var packageStream = File.OpenRead(packagePath);
            var assetUpload = new ReleaseAssetUpload
            {
                FileName = packagePath.Name,
                ContentType = "application/zip", // The .vsext package is a zip file too
                RawData = packageStream
            };

            var asset = await githubClient.Repository.Release.UploadAsset(release, assetUpload);
            Log.Information("Asset uploaded: {AssetUrl}", asset.BrowserDownloadUrl);
        }
    }

    // The version of a release build (e.g., "1.2.3"), or 0.0.0-dev.<UTC time of the build>+<commit sha> for all other
    // builds (e.g., "0.0.0-dev.20260101120000+1a2b3c4").
    string GetVersion()
    {
        if (!string.IsNullOrEmpty(ForceVersion))
        {
            return ForceVersion;
        }

        var releaseVersion = VersionFilePath.ReadAllText().Trim();

        // A tag build checks out the release commit without a branch. So also use the release version when the
        // commit has the tag of the release version.
        var isReleaseBuild =
            GetBranchName() is "main" or "master" ||
            GitRepository?.Tags.Contains($"v{releaseVersion}") == true;

        // The time is in the pre-release label, and not only in the build metadata, because SemVer ignores the build
        // metadata when it compares versions. So two builds of the same commit (for example, with changes that are not
        // committed) get different versions, and the later build has the higher version.
        var shortCommit = GitRepository!.Commit[..7];
        return isReleaseBuild ? releaseVersion : $"0.0.0-dev.{BuildTime:yyyyMMddHHmmss}+{shortCommit}";
    }

    // Some CI environments give the branch as a full ref (e.g., "refs/heads/main")
    string GetBranchName()
    {
        const string branchRefPrefix = "refs/heads/";
        var branch = GitRepository?.Branch;
        return branch?.StartsWith(branchRefPrefix) == true ? branch[branchRefPrefix.Length..] : branch;
    }
}

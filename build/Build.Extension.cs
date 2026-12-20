using Fallout.Common.IO;
using Fallout.Common.Tools.DotNet;
using VatSysExtensions.Fallout;

// The vatSys extension. The vatSys Extension Host loads it, and can start, stop, and reload it while vatSys runs.
partial class Build
{
    const string ReleaseExtensionName = "VSCSExtension";
    const string ExtensionAssemblyFileName = "VSCSExtension.dll";
    const string DebugExtensionName = "VSCSExtension - Debug";

    string ExtensionDirectoryName => Configuration == Configuration.Debug
        ? DebugExtensionName
        : ReleaseExtensionName;

    AbsolutePath ExtensionBuildOutputDirectory => TemporaryDirectory / "build" / "extension";

    // The release uploads the .vsext package in this directory
    AbsolutePath ExtensionPackageDirectory => TemporaryDirectory / "package" / "extension";
    AbsolutePath ExtensionPackagePath => ExtensionPackageDirectory / $"{ReleaseName}Extension.{GetVersion()}.vsext";

    void CompileExtension(AbsolutePath vatSysExePath, string version)
    {
        DotNetTasks.DotNetBuild(s => s
            .SetProjectFile(ExtensionProjectPath)
            .SetConfiguration(Configuration)
            .SetOutputDirectory(ExtensionBuildOutputDirectory)
            .SetProperty("VatSysExePath", vatSysExePath)

            // Embeds the web UI that BuildFrontend built
            .SetProperty("UiDirectory", FrontendBuildOutputDirectory)

            // Do not set the assembly version. The SDK makes it from the version. If the build or the project sets it,
            // the XAML compiler adds it to the pack URIs of the views, and WPF can read the XAML of another build that
            // has the same assembly version (for example, two debug builds). The file version cannot have a pre-release
            // label or build metadata.
            .SetVersion(version)
            .SetFileVersion(version.Split('-', '+')[0])
            .SetInformationalVersion(version));
    }

    // Packages the extension into the .vsext file
    void PackageExtension()
    {
        ExtensionPackageDirectory.CreateOrCleanDirectory();
        ExtensionBuildTasks.Pack(
            ExtensionBuildOutputDirectory,
            ExtensionPackageDirectory,
            $"{ReleaseName}Extension",
            GetVersion());
    }

    // Installs the .vsext package that the Package target made. The installed file has the same name for each build, so
    // that Reload in the Extension Manager loads the new build while vatSys runs.
    void InstallExtensionInternal()
    {
        ExtensionBuildTasks.Install(ExtensionPackagePath, ExtensionDirectoryName, ProfileName);
    }

    void UninstallExtension()
    {
        ExtensionBuildTasks.Uninstall(DebugExtensionName, ProfileName);
        ExtensionBuildTasks.Uninstall(ReleaseExtensionName, ProfileName);
    }
}

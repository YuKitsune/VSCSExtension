using Fallout.Common;
using Fallout.Common.IO;
using Fallout.Common.Tooling;
using Fallout.Common.Tools.Npm;
using Serilog;

// The web UI (source/ui). The extension and plugin builds embed it into their assembly, and the extension's web
// server serves it.
partial class Build
{
    AbsolutePath FrontendDirectory => RootDirectory / "source" / "ui";

    // The compile steps pass this directory to the project in the UiDirectory property, which embeds its files
    AbsolutePath FrontendBuildOutputDirectory => TemporaryDirectory / "build" / "ui";

    Target BuildFrontend => _ => _
        .Executes(() =>
        {
            // npm ci installs exactly what package-lock.json lists. Without a lock file, npm install makes one.
            if ((FrontendDirectory / "package-lock.json").FileExists())
            {
                NpmTasks.NpmCi(s => s.SetProcessWorkingDirectory(FrontendDirectory));
            }
            else
            {
                NpmTasks.NpmInstall(s => s.SetProcessWorkingDirectory(FrontendDirectory));
            }

            FrontendBuildOutputDirectory.CreateOrCleanDirectory();
            NpmTasks.NpmRun(s => s
                .SetProcessWorkingDirectory(FrontendDirectory)
                .SetCommand("build")
                .SetArguments("--outDir", FrontendBuildOutputDirectory.ToString(), "--emptyOutDir"));

            Log.Information("Built the frontend into {Directory}", FrontendBuildOutputDirectory);
        });
}

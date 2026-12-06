using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PluginToolbox;

internal static class DotnetCmd
{
    private const string DesiredRuntimeVersion = "8.0.0";

    /// <summary>
    /// Runs the local <c>dotnet build</c> CLI for one project. This is a developer-side
    /// packaging step only; it is never executed by the game or by players.
    /// </summary>
    /// <remarks>
    /// Safety notes: the executable is fixed to <c>dotnet</c> with no shell
    /// (<c>UseShellExecute = false</c>), and every argument is passed as a separate
    /// <c>ArgumentList</c> entry so nothing is parsed by a shell. The project path must
    /// point at an existing file, so a typo cannot silently build something else.
    /// </remarks>
    /// <param name="deployDir">Overrides ModDeployDir from UserBuildData.props for this build.</param>
    public static bool CompileProject(string projectPath, Configuration configuration, Runtime runtime, string deployDir)
    {
        if (!File.Exists(projectPath))
        {
            Logger.LogError($"Project file not found: {projectPath}");
            return false;
        }

        ProcessStartInfo psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            ArgumentList =
            {
                "build",
                projectPath,
                "-c",
                configuration.ToString(),
                "-clp:ErrorsOnly;Summary",
                "-r",
                runtime.Identifier,
                "/p:Platform=AnyCPU",
                $"/p:RuntimeFrameworkVersion={DesiredRuntimeVersion}",
                $"/p:ModDeployDir={deployDir}"
            },
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using var process = Process.Start(psi) ?? throw new Exception("Failed to start dotnet process");

        bool errorOccurred = false;

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                if (e.Data.Contains("error"))
                {
                    errorOccurred = true;
                    Logger.LogError(e.Data);
                }
                else
                {
                    Logger.Log(e.Data);
                }
            }
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                Logger.LogError(e.Data);
                errorOccurred = true;
            }
        };

        process.WaitForExit();

        if (errorOccurred)
        {
            Logger.LogError($"Failed to build {projectPath}");
        }
        else
        {
            Logger.Log($"Successfully built {projectPath}");
        }

        return !errorOccurred;
    }
}
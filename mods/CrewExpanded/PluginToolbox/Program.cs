namespace PluginToolbox;

internal static class Program
{
    private static string ProjectRoot
    {
        get
        {
            return Path.Combine(Path.GetDirectoryName(typeof(Program).Assembly.Location)!, "..", "..", "..", "..");
        }
    }

    internal static void Main(string[] args)
    {
        foreach (string arg in args)
        {
            switch (arg)
            {
                case "--build":
                    Build();
                    return;
            }
        }

        string? action = AskForInput("What to do? [build]");
        if (action == null) { return; }

        switch (action)
        {
            case "build":
                Build();
                break;
        }
    }

    /// <summary>
    /// Release output folder, used only by this tool. It is kept apart from ModDeployDir
    /// (where local test builds go), so a Debug build can never end up in a release.
    /// </summary>
    private static string PublishRoot => Path.GetFullPath(Path.Combine(ProjectRoot, "Publish"));

    private static void Build()
    {
        // Start from an empty folder so no file from an earlier build is left in the release.
        if (Directory.Exists(PublishRoot))
        {
            Directory.Delete(PublishRoot, recursive: true);
        }

        List<(string ProjectPath, Runtime Runtime)> projects = [
            (Path.Combine(ProjectRoot, "ClientProject", "WindowsClient.csproj"), Runtime.Windows),
            (Path.Combine(ProjectRoot, "ClientProject", "LinuxClient.csproj"), Runtime.Linux),
            (Path.Combine(ProjectRoot, "ClientProject", "MacClient.csproj"), Runtime.Mac),
            (Path.Combine(ProjectRoot, "ServerProject", "WindowsServer.csproj"), Runtime.Windows),
            (Path.Combine(ProjectRoot, "ServerProject", "LinuxServer.csproj"), Runtime.Linux),
            (Path.Combine(ProjectRoot, "ServerProject", "MacServer.csproj"), Runtime.Mac)
        ];

        bool buildFailed = false;

        foreach (var project in projects)
        {
            Logger.Log($"Building {project.ProjectPath}");
            if (!DotnetCmd.CompileProject(project.ProjectPath, Configuration.Release, project.Runtime, PublishRoot))
            {
                buildFailed = true;
                break;
            }
        }

        if (buildFailed)
        {
            Logger.LogError("One of the projects failed to build, exiting...");
        }
        else
        {
            Logger.Log($"Finished building! Release package: {PublishRoot}");
        }
    }

    private static string? AskForInput(string prompt)
    {
        Logger.Log($"{prompt}: ");
        return Console.ReadLine();
    }
}
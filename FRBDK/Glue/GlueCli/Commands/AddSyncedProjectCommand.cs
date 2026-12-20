using System.IO;
using System.Net.Http;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.Projects;
using Npc;
using Npc.Data;
using Npc.ViewModels;
using ToolsUtilities;

namespace GlueCli.Commands;

/// <summary>
/// <c>add-synced-project</c>: the editor's "Add Synced Project" without its New Project wizard. Creates the project
/// with the same <c>ProjectCreationHelper.MakeNewProject</c> the wizard runs, then the same
/// <c>NewProjectHelper.AddCreatedSyncedProjectAsync</c> the button runs after the wizard closes.
/// </summary>
public static class AddSyncedProjectCommand
{
    static readonly (string Keyword, string TemplateNamespace)[] Templates =
    {
        ("web", "FlatRedBallWebTemplate"),
        ("desktop", "FlatRedBallDesktopGlMonoGameTemplate"),
        ("fna", "FlatRedBallDesktopFnaTemplate"),
    };

    public static readonly CliCommand Definition = new()
    {
        Name = "add-synced-project",
        Summary = "Create a project for another platform (such as web) that mirrors the game's code and content.",
        Usage = "add-synced-project <project> --template <template> --name <name>",
        Description =
@"Does what the editor's ""Add Synced Project"" does: creates a new project from a FlatRedBall template next to
the game's .sln, using the game's namespace, adds it to the .gluj's SyncedProjects, removes its Game1.cs so it
uses the game's, builds its content, and syncs every code and content file into it as links. From then on every
Glue change keeps it in step.

The template is downloaded from the FlatRedBall templates release, the same zip the New Project wizard uses.
--template also takes a folder holding an unzipped template, for working on the templates themselves.

When the game references FRB source (Link Game to FRB Source), the new project does too, using the FlatRedBall
and Gum repositories next to the game's folder. --link-source asks for it either way.

References to the game's own libraries (a .Logic project, say) are not synced: add those to the new .csproj by
hand once.

The run fails (exit 1, nothing created) when the name is invalid or its folder already has files.

With --json, ""edit"" holds {project, template, linkedSource}.",
        Options = new CliOption[]
        {
            new("template", "template", "web, desktop or fna, or a folder holding an unzipped template. Required."),
            new("name", "name", "The new project's name, such as MyGameWeb. Required."),
            new("link-source", null, "Reference FRB and Gum source even when the game does not."),
        },
        Examples = new[]
        {
            ("add-synced-project MyGame --template web --name MyGameWeb", "Add a browser build of MyGame."),
        },
        IsEdit = true,
        ValidateArguments = context =>
            !context.Has("template") ? "add-synced-project needs --template." :
            !context.Has("name") ? "add-synced-project needs --name." :
            null,
        Run = RunAsync,
    };

    /// <summary>What --json reports under <c>edit</c>.</summary>
    public sealed record AddSyncedProject(string Project, string Template, bool LinkedSource);

    static async Task RunAsync(CliContext context)
    {
        var templateArgument = context.Get("template")!;
        var template = GetTemplate(templateArgument, out var templateError);
        if (template == null)
        {
            context.Fail(templateError!);
            return;
        }

        var slnDirectory = GlueState.Self.CurrentSlnFileName?.GetDirectoryContainingThis()
            ?? GlueState.Self.CurrentMainProject.FullFileName.GetDirectoryContainingThis();
        var viewModel = new NewProjectViewModel
        {
            ProjectName = context.Get("name")!,
            ProjectDestinationLocation = slnDirectory.FullPath,
            IsCreateProjectDirectoryChecked = true,
            IsDifferentNamespaceChecked = true,
            DifferentNamespace = GlueState.Self.ProjectNamespace,
            OpenSlnFolderAfterCreation = false,
            IsOpenNewProjectWizardChecked = false,
            UseLocalCopy = template.LocalSourceFile != null,
            SelectedProject = template,
        };
        NewProjectHelper.ApplySyncedProjectDefaults(viewModel, GlueState.Self.CurrentMainProject);
        if (context.Has("link-source"))
        {
            viewModel.IsSourceCheckboxChecked = true;
        }
        viewModel.SourceCheckboxVisibility = System.Windows.Visibility.Visible;

        if (viewModel.ValidationResponse is { Succeeded: false } invalid)
        {
            context.Fail(invalid.Message);
            return;
        }

        var notifier = new CollectingNotifier();
        var originalNotifier = ProjectCreationHelper.Notifier;
        var originalDownloader = ProjectCreationHelper.Downloader;
        var originalOut = Console.Out;
        bool created;
        try
        {
            ProjectCreationHelper.Notifier = notifier;
            ProjectCreationHelper.Downloader = new HttpDownloadService();
            // MakeNewProject prints the new folder to stdout, which would break --json.
            Console.SetOut(TextWriter.Null);
            created = await ProjectCreationHelper.MakeNewProject(viewModel);
        }
        finally
        {
            Console.SetOut(originalOut);
            ProjectCreationHelper.Notifier = originalNotifier;
            ProjectCreationHelper.Downloader = originalDownloader;
        }

        if (!created)
        {
            context.Fail(notifier.Messages.Count > 0
                ? string.Join(Environment.NewLine, notifier.Messages)
                : $"Could not create {viewModel.ProjectName} from {templateArgument}.");
            return;
        }

        var project = await NewProjectHelper.AddCreatedSyncedProjectAsync(viewModel);
        await TaskManager.Self.WaitForAllTasksFinished();

        var relativePath = FlatRedBall.IO.FileManager.MakeRelative(project.FullFileName.FullPath,
            GlueState.Self.CurrentGlueProjectDirectory);
        context.Report(new AddSyncedProject(relativePath, templateArgument, viewModel.IsIncludeSourceEffectivelyChecked),
            $"Created synced project {relativePath}" + (viewModel.IsIncludeSourceEffectivelyChecked ? ", linked to FRB source." : "."));
    }

    static PlatformProjectInfo? GetTemplate(string argument, out string? error)
    {
        error = null;
        if (Directory.Exists(argument))
        {
            var folder = new DirectoryInfo(argument);
            return new PlatformProjectInfo
            {
                FriendlyName = folder.Name,
                Namespace = folder.Name,
                LocalSourceFile = new FilePath(folder.FullName),
                SupportedInGlue = true,
            };
        }

        var match = Templates.FirstOrDefault(item => string.Equals(item.Keyword, argument, StringComparison.OrdinalIgnoreCase));
        var template = match.TemplateNamespace == null ? null :
            EmptyTemplates.Projects.FirstOrDefault(item => item.Namespace == match.TemplateNamespace);
        if (template == null)
        {
            error = $"Unknown template {argument}. Use {string.Join(", ", Templates.Select(item => item.Keyword))}, or a folder holding an unzipped template.";
        }
        return template;
    }

    sealed class CollectingNotifier : IProjectCreationNotifier
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message) => Messages.Add(message);
    }

    /// <summary>Downloads the template zip without the wizard's download window.</summary>
    sealed class HttpDownloadService : IDownloadService
    {
        public GeneralResponse Download(NewProjectViewModel viewModel, string destinationZip, string fileToDownload)
        {
            try
            {
                using var client = new HttpClient();
                var bytes = client.GetByteArrayAsync(fileToDownload).GetAwaiter().GetResult();
                Directory.CreateDirectory(Path.GetDirectoryName(destinationZip)!);
                File.WriteAllBytes(destinationZip, bytes);
                return GeneralResponse.SuccessfulResponse;
            }
            catch (Exception e)
            {
                return GeneralResponse.UnsuccessfulWith($"Downloading {fileToDownload} failed: {e.Message}");
            }
        }
    }
}

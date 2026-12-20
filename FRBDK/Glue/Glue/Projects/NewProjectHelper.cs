using System;
using System.Collections.Generic;
using FlatRedBall.IO;
using System.Windows.Forms;
using System.IO;
using FlatRedBall.Glue.Plugins.ExportedImplementations.CommandInterfaces;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using Npc.ViewModels;
using FlatRedBall.Glue.Plugins;
using FlatRedBall.Glue.Managers;
using L = Localization;
using System.Threading.Tasks;
using FlatRedBall.Glue.VSHelpers.Projects;
using System.Security.Cryptography.X509Certificates;

namespace FlatRedBall.Glue.Projects;

public class NewProjectHelper
{
    static async Task<NewProjectViewModel> RunNewProjectCreatorAsync(FilePath directoryForNewProject = null, string namespaceForNewProject = null, bool creatingSyncedProject = false)
    {
        string commandLineArguments = null;
        if (directoryForNewProject != null)
        {
            // Directory is the location of the existing project to use when using synced projects
            commandLineArguments = "directory=\"" + directoryForNewProject.FullPath + "\"" +
                                   " namespace=" + namespaceForNewProject;
        }

        if (string.IsNullOrEmpty(commandLineArguments))
        {
            commandLineArguments = "openedby=glue";
        }
        else
        {
            commandLineArguments += " openedby=glue";
        }

        if (creatingSyncedProject)
        {
            commandLineArguments += " emptyprojects";
        }

        var hasDefaultRepositories = GlueCommands.Self.FrbSourceCommands?.HasFrbAndGumReposInDefaultLocation() == true;
        if(hasDefaultRepositories)
        {
            commandLineArguments += " showsourcecheckbox";
        }

        if(!string.IsNullOrEmpty(GlueState.Self.GlueSettingsSave?.DefaultNewProjectDirectory))
        {
            commandLineArguments += $" defaultdestinationdirectory=\"{GlueState.Self.GlueSettingsSave.DefaultNewProjectDirectory}\"";
        }

        //Process process = Process.Start(processStartInfo);

        //return process;

        var window = new Npc.MainWindow();
        window.ViewModel.OpenSlnFolderAfterCreation = false;
        if(creatingSyncedProject)
        {
            window.ViewModel.IsOpenNewProjectWizardChecked = false;
            window.ViewModel.NewProjectWizardVisibility = System.Windows.Visibility.Collapsed;
        }
        window.ProcessCommandLineArguments(commandLineArguments);
        if (creatingSyncedProject)
        {
            ApplySyncedProjectDefaults(window.ViewModel, GlueState.Self.CurrentMainProject);
        }


        NewProjectViewModel viewModelToReturn = null;

        GlueCommands.Self.DialogCommands.MoveToCursor(window);

        if (window.ShowDialog() == true)
        {
            viewModelToReturn = window.ViewModel;
        }
        return viewModelToReturn;
    }

    /// <summary>
    /// A synced project links to FRB source when the game it mirrors does, since sync never copies
    /// project references.
    /// </summary>
    internal static void ApplySyncedProjectDefaults(NewProjectViewModel viewModel, ProjectBase mainProject)
    {
        if (mainProject?.IsFrbSourceLinked() == true)
        {
            viewModel.IsSourceCheckboxChecked = true;
        }
    }

    public async static void CreateNewProject()
    {
        // Run the new project creator
        // First see if the NewProjectCreator is in this directory

        var viewModel = await RunNewProjectCreatorAsync();

        string createdProject = null;

        if(viewModel != null)
        {
            // Not every template puts the project Glue should open at the same place - a dotnet
            // template can produce several projects, only one of which is the game.
            createdProject = Npc.ProjectCreationHelper.GetProjectToOpen(
                viewModel.SelectedProject, viewModel.ProjectName, viewModel.FinalDirectory);
        }

        GlueCommands.Self.DialogCommands.ShowSpinner("Preparing Project...");

        if(string.IsNullOrEmpty(createdProject))
        {
            GlueCommands.Self.DialogCommands.HideSpinner();
        }
        else //if (!string.IsNullOrEmpty(createdProject))
        {
            // see if the default directory changed:
            var newDefaultDirectory = viewModel.ProjectDestinationLocation;
            if(newDefaultDirectory != GlueState.Self.GlueSettingsSave.DefaultNewProjectDirectory)
            {
                GlueState.Self.GlueSettingsSave.DefaultNewProjectDirectory = newDefaultDirectory;
                GlueCommands.Self.GluxCommands.SaveSettings();
            }

            GlueCommands.Self.DialogCommands.ShowSpinner("Loading Project...");


            await GlueCommands.Self.LoadProjectAsync(createdProject);

            GlueCommands.Self.DialogCommands.ShowSpinner("Waiting for Tasks to finish...");


            await TaskManager.Self.WaitForAllTasksFinished();

            GlueCommands.Self.DialogCommands.HideSpinner();


            if (GlueState.Self.CurrentGlueProject == null)
            {
                GlueCommands.Self.DialogCommands.ShowMessageBox(L.Texts.CouldNotLoadProjectSeeOutput);
            }
            else
            {

                if(viewModel.IsAddGitIgnoreChecked && GlueCommands.Self.GitCommands != null)
                {
                    try
                    {
                        GlueCommands.Self.GitCommands.AddGitIgnore();
                    }
                    catch (Exception e)
                    {
                        GlueCommands.Self.PrintError($"Could not add .gitignore\n{e}");
                    }
                }

                if(viewModel.IsIncludeSourceEffectivelyChecked && GlueCommands.Self.FrbSourceCommands != null)
                {
                    await GlueCommands.Self.FrbSourceCommands.AddFrbSourceToDefaultLocationAsync(GlueState.Self.CurrentMainProject);
                }

                // open the project
                if (viewModel.IsOpenNewProjectWizardChecked && GlueCommands.Self.WizardCommands != null)
                {
                    GlueCommands.Self.DoOnUiThread(GlueCommands.Self.WizardCommands.RunWizard);
                }
            }

        }
    }

    public async Task<NewProjectViewModel?> CreateNewSyncedProject()
    {
        //////////////////////Early Out//////////////////////
        if(GlueState.Self.CurrentMainProject == null)
        {
            GlueCommands.Self.PrintError(
                "Can not create a new Synced Project because there is no open project.");
            return null;
        }
        ///////////////////End Early Out/////////////////////

        // Gotta find the .sln of this project so we can put the synced project in there
        var directory = GlueState.Self.CurrentSlnFileName?.GetDirectoryContainingThis();

        var viewModel = await RunNewProjectCreatorAsync(directory, 
            GlueState.Self.ProjectNamespace, creatingSyncedProject:true);

        if (viewModel != null)
        {
            await AddCreatedSyncedProjectAsync(viewModel);
        }

        return viewModel;
    }

    /// <summary>
    /// Everything "Add Synced Project" does after the New Project wizard has created the project: adds it as a
    /// synced project, removes its Game1.cs, builds its content, links FRB source if asked, and saves, which syncs
    /// it. GlueCli's add-synced-project runs this too.
    /// </summary>
    internal static async Task<VisualStudioProject> AddCreatedSyncedProjectAsync(NewProjectViewModel viewModel)
    {
        var createdProject = $@"{viewModel.FinalDirectory}\{viewModel.ProjectName}\{viewModel.ProjectName}.csproj";
        // The return value could be null if the project being added
        // already exists as a synced project, but this should never be
        // the case here.
        var newProjectBase = GlueCommands.Self.ProjectCommands.AddSyncedProject(createdProject) as VisualStudioProject;

        RemoveDuplicateFiles(newProjectBase);

        if (GlueCommands.Self.ContentPipelineCommands != null)
        {
            await GlueCommands.Self.ContentPipelineCommands.RefreshXnbsForProjectAsync(newProjectBase);
        }

        if (viewModel.IsIncludeSourceEffectivelyChecked && GlueCommands.Self.FrbSourceCommands != null)
        {
            await GlueCommands.Self.FrbSourceCommands.AddFrbSourceToDefaultLocationAsync(newProjectBase);
        }

        // This line is slow. Not sure why..maybe the project is saving after every file is added?
        // I could make it an async call but I want to figure out why it's slow at the core.
        // Update 10/26/2024 - currentl SaveProjects handles syncing, so we can get rid of this
        // and have it happen automatically when we save:
        //newProjectBase.SyncTo(GlueState.Self.CurrentMainProject, false);

        GlueCommands.Self.ProjectCommands.SaveProjects();

        return newProjectBase;
    }

    private static void RemoveDuplicateFiles(VisualStudioProject? newProjectBase)
    {
        // Remove Game1.cs so that it will just use the same Game1 of the master project.
        string fileName = "Game1.cs";

        if (File.Exists(newProjectBase.Directory + fileName))
        {
            newProjectBase.RemoveItem(newProjectBase.Directory + fileName);
            File.Delete(newProjectBase.Directory + fileName);
        }

    }
}

using FlatRedBall.Glue.Elements;
using FlatRedBall.Glue.Managers;
using FlatRedBall.Glue.Plugins.ExportedImplementations;
using FlatRedBall.Glue.SaveClasses;
using FlatRedBall.Glue.VSHelpers.Projects;
using FlatRedBall.IO;
using Microsoft.Build.Evaluation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace FlatRedBall.Glue.Plugins.EmbeddedPlugins.SyncedProjects
{
    public class SyncedProjectLogic : Singleton<SyncedProjectLogic>
    {
        public void SyncContentFromTo(VisualStudioProject from, VisualStudioProject to)
        {
            var evaluatedItems = ((VisualStudioProject)from.ContentProject).EvaluatedItems;
            List<ProjectItem> contentItemsToSync;
            // IsContentFile looks up the file's ReferencedFileSave for every item, which otherwise walks
            // every screen and entity each time.
            GlueCommands.Self.GluxCommands.RequestFileCache(this);
            try
            {
                contentItemsToSync =
                    evaluatedItems
                    .Where(item => IsContentFile(item, from.ContentProject, to))
                    .ToList();
            }
            finally
            {
                GlueCommands.Self.GluxCommands.RemoveFileCache(this);
            }

            foreach (var bi in contentItemsToSync)
            {
                FilePath absoluteFileName = from.ContentProject.MakeAbsolute(bi.UnevaluatedInclude);

                bool forceToContent = false;
                if (from.ContentCopiedToOutput)
                {
                    forceToContent = !bi.HasMetadata("CopyToOutputDirectory") &&
                        !(to is CombinedEmbeddedContentProject);
                }

                GlueCommands.Self.ProjectCommands.UpdateFileMembershipInProject(to, absoluteFileName, useContentPipeline: forceToContent, shouldLink: true,
                    recursive:false,
                    reasonForAdd: $"{from} (original project) references file");
            }
        }



        private bool IsContentFile(ProjectItem bi, ProjectBase buildItemOwner, VisualStudioProject targetProject)
        {
            bool shouldSkipContent = false;

            if (bi.ItemType == "Folder" || bi.ItemType == "_DebugSymbolsOutputPath" || bi.ItemType == "Reference")
            {
                // Skip trying to add the folder.  We don't need to do this because if it
                // contains anything, then the contained objects will automatically put themselves in a folder
                shouldSkipContent = true;
            }

            // MGCBs from one project type to another are not compatible, so do not sync them.
            if(bi.UnevaluatedInclude.EndsWith(".mgcb"))
            {
                shouldSkipContent = true;
            }

            if (!shouldSkipContent)
            {
                if (bi.ItemType != "Compile" && bi.ItemType != "None")
                {
                    // but wait, the containing project may embed its content, so if so we need to check that
                    if (buildItemOwner is CombinedEmbeddedContentProject &&
                        ((CombinedEmbeddedContentProject)buildItemOwner).DefaultContentAction == bi.ItemType)
                    {
                        // Looks like it really is content
                        shouldSkipContent = false;
                    }
                    else
                    {
                        shouldSkipContent = true;
                    }
                }
            }

            // The include is relative to the project, so resolve it there. A relative string passed to
            // GetReferencedFileSaveFromFile is taken as relative to the content folder and finds nothing.
            FilePath absoluteFile = buildItemOwner.MakeAbsolute(bi.UnevaluatedInclude);
            var rfs = GlueCommands.Self.GluxCommands.GetReferencedFileSaveFromFile(absoluteFile);

            if (!shouldSkipContent)
            {
                string extension = FileManager.GetExtension(bi.UnevaluatedInclude);
                bool isHandledByContentPipelinePlugin = GetIfHandledByContentPipelinePlugin(targetProject, extension, rfs);
                if (isHandledByContentPipelinePlugin)
                {
                    shouldSkipContent = true;
                }

                if (bi.ItemType == "Compile" && extension == "cs")
                {
                    shouldSkipContent = true;
                }
            }


            // Now that we have checked if we should process this, we want to check if we should exclude it
            if (!shouldSkipContent)
            {

                if (rfs != null && rfs.ProjectsToExcludeFrom.Contains(targetProject.Name))
                {
                    shouldSkipContent = true;
                }
            }

            if (!shouldSkipContent)
            {
                // If we got to this point, then the file has not been explicitly excluded as content. However, we still may want to skip it if it's not in the content directory.
                string containingProjectContent = FileManager.Standardize(buildItemOwner.ContentDirectory).ToLowerInvariant();
                string standardUnevaluatedInclude = FileManager.Standardize(bi.UnevaluatedInclude).ToLowerInvariant();
                var isRelativeToContentFolder = standardUnevaluatedInclude.StartsWith(containingProjectContent);

                // This could still be content if it's an XNB, but XNBs are platform-specific. We don't want to sync an XNB from one platform to another. We'll let the 
                // XNB builder handle this. See the ContentPipelinePlugin for more information.

                shouldSkipContent = !isRelativeToContentFolder;
            }

            return !shouldSkipContent;
        }

        public bool GetIfHandledByContentPipelinePlugin(VisualStudioProject targetProject, string extension, ReferencedFileSave rfs)
        {
            if(rfs?.GetAssetTypeInfo()?.CanBeAddedToContentPipeline == false)
            {
                return false;
            }

            // this depends on the type of project:
            if(targetProject is AndroidMonoGameNet8Project)
            {
                return extension == "wav" ||
                    extension == "fbx" ||
                    (extension == "png" && rfs != null && rfs.UseContentPipeline);
            }
            else if(targetProject is MonoGameDesktopGlBaseProject)
            {
                // DesktopGL can support other audio engines like NAudio. I don't know if other
                // platforms will get this, but we may want to expand this at some point in the future...
                if (extension == "fbx") return true;

                return 
                    (extension == "wav" || extension == "mp3" || extension == "png") && 
                    rfs?.UseContentPipeline == true;
            }
            else if(targetProject is IosMonoGameNet8Project)
            {
                // Turns out we don't want to ignore MP3s on iOS.
                // We just need to make an additional XNB which is
                // going to be handled by a plugin
                //this.ExtensionsToIgnore.Add("mp3");
                return extension == "fbx" || extension == "wav";
            }
            else
            {
                return rfs?.UseContentPipeline == true &&
                    (extension == "wav" || extension == "mp3");
            }
            //return targetProject.ExtensionsToIgnore.Contains(extension);
        }
    }
}

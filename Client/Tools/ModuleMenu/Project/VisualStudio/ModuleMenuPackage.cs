using System;
using System.ComponentModel.Design;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using EnvDTE;
using Microsoft.VisualBasic;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Shit.Editor.Templates;
using Task = System.Threading.Tasks.Task;

namespace UnityWork.ModuleMenu
{
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true, RegisterUsing = RegistrationMethod.CodeBase)]
    [ProvideAutoLoad(VSConstants.UICONTEXT.SolutionExists_string, PackageAutoLoadFlags.BackgroundLoad)]
    // Increment when Commands.vsct changes so VS merges the new menu placement on upgrade.
    [ProvideMenuResource("Menus.ctmenu", 8)]
    [Guid("d8b002d1-5755-40f9-9549-ab6fbde25c35")]
    public sealed class ModuleMenuPackage : AsyncPackage
    {
        private DTE automation;

        protected override async Task InitializeAsync(CancellationToken cancellation, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellation);
            var dte = await GetServiceAsync(typeof(DTE)) as DTE;
            var commands = await GetServiceAsync(typeof(IMenuCommandService)) as IMenuCommandService;
            if (dte == null || commands == null) return;
            automation = dte;
            var id = new CommandID(new Guid("cbc774dc-0da0-4150-bfd3-629b69363919"), 0x0100);
            var command = new OleMenuCommand(Create, id);
            command.BeforeQueryStatus += (sender, args) => command.Visible = SelectedFolder() != null;
            commands.AddCommand(command);
            var complete = new OleMenuCommand(Complete, new CommandID(id.Guid, 0x0101));
            complete.BeforeQueryStatus += (sender, args) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var folder = SelectedFolder();
                complete.Visible = folder != null && ModuleCreator.CanComplete(folder.FileNames[1]);
            };
            commands.AddCommand(complete);
        }

        private ProjectItem SelectedFolder()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var items = automation.SelectedItems;
                if (items == null || items.Count != 1) return null;
                var folder = items.Item(1).ProjectItem;
                return folder != null && ModuleCreator.CanCreateIn(folder.FileNames[1]) ? folder : null;
            }
            catch (COMException)
            {
                return null;
            }
        }

        private void Create(object sender, EventArgs args) => Run(false);
        private void Complete(object sender, EventArgs args) => Run(true);

        private void Run(bool complete)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var folder = SelectedFolder();
            if (folder == null) return;
            string title = complete ? "补全模组" : "创建模组";
            try
            {
                string parent = folder.FileNames[1];
                if (complete)
                {
                    string root = ModuleCreator.Complete(parent);
                    string project = Path.Combine(Path.GetDirectoryName(folder.ContainingProject.FullName), "GamePlay.csproj");
                    if (File.Exists(project)) IncludeMissingParent(project, root);
                    return;
                }
                string name = Interaction.InputBox("模块名", title).Trim();
                if (name.Length == 0) return;
                string script = ModuleCreator.Create(parent, name);
                ShowModule(folder, Path.Combine(parent, name));
                VsShellUtilities.OpenDocument(this, Path.GetFullPath(script));
            }
            catch (Exception error)
            {
                VsShellUtilities.ShowMessageBox(this, error.Message, title, OLEMSGICON.OLEMSGICON_WARNING,
                    OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
            }
        }

        private void ShowModule(ProjectItem selected, string modulePath)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string owner = selected.ContainingProject.FullName;
            string gamePlayPath = Path.Combine(Path.GetDirectoryName(owner), "GamePlay.csproj");
            ProjectItem parent = selected;
            if (!string.Equals(owner, gamePlayPath, StringComparison.OrdinalIgnoreCase))
            {
                // The selected physical folder may be visible in several Unity projects.
                // Add the full module tree only to the gameplay project.
                var solution = (IVsSolution)GetService(typeof(SVsSolution));
                if (solution == null || ErrorHandler.Failed(solution.GetProjectOfUniqueName(gamePlayPath, out var hierarchy)) ||
                    hierarchy == null) return;
                string parentPath = Path.GetDirectoryName(modulePath);
                parent = null;
                if (ErrorHandler.Succeeded(hierarchy.ParseCanonicalName(parentPath, out uint itemId)) &&
                    ErrorHandler.Succeeded(hierarchy.GetProperty(itemId, (int)__VSHPROPID.VSHPROPID_ExtObject, out var item)))
                    parent = item as ProjectItem;
                if (parent == null)
                {
                    IncludeMissingParent(gamePlayPath, modulePath);
                    return;
                }
            }
            var module = parent.ProjectItems.AddFromDirectory(modulePath);
            SetBrowseOnly(module.ProjectItems.Item("test"));
            SetBrowseOnly(module.ProjectItems.Item("runtime").ProjectItems.Item("core"));
        }

        private static void IncludeMissingParent(string projectPath, string modulePath)
        {
            // Unity may not have emitted the selected parent folder in GamePlay yet.
            // Use the same browse items as Unity's project generator, relative to the actual module.
            string root = Path.GetDirectoryName(projectPath) + Path.DirectorySeparatorChar;
            if (!modulePath.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return;
            string relative = modulePath.Substring(root.Length).Replace('\\', '/');
            string original = File.ReadAllText(projectPath);
            string updated = ModuleProjectPostprocessor.IncludeModuleFolders(projectPath, original, new[] { relative });
            if (updated == original) return;
            string temporary = projectPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, updated, new UTF8Encoding(false));
                if (File.ReadAllText(projectPath) == original)
                    File.Replace(temporary, projectPath, null);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static void SetBrowseOnly(ProjectItem folder)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            // Unity compiles these files in Game.Test or Shit.Runtime.
            foreach (ProjectItem file in folder.ProjectItems)
            {
                if (string.Equals(Path.GetExtension(file.FileNames[1]), ".cs", StringComparison.OrdinalIgnoreCase))
                    file.Properties.Item("ItemType").Value = "None";
            }
        }
    }
}

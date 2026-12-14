package unitywork;

import com.intellij.openapi.actionSystem.ActionUpdateThread;
import com.intellij.openapi.actionSystem.AnActionEvent;
import com.intellij.openapi.actionSystem.CommonDataKeys;
import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.application.PathManager;
import com.intellij.openapi.fileEditor.FileEditorManager;
import com.intellij.openapi.project.DumbAwareAction;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.ui.Messages;
import com.intellij.openapi.vfs.LocalFileSystem;
import com.intellij.openapi.vfs.VirtualFile;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;

public final class ModuleMenuAction extends DumbAwareAction {
    private static final String TITLE = "创建或补全模组";

    @Override
    public ActionUpdateThread getActionUpdateThread() {
        return ActionUpdateThread.BGT;
    }

    @Override
    public void update(AnActionEvent event) {
        event.getPresentation().setEnabledAndVisible(event.getProject() != null && selectedFolder(event) != null);
    }

    private static VirtualFile selectedFolder(AnActionEvent event) {
        VirtualFile[] files = event.getData(CommonDataKeys.VIRTUAL_FILE_ARRAY);
        if (files != null && files.length > 1) return null;
        VirtualFile file = files != null && files.length == 1 ? files[0] : event.getData(CommonDataKeys.VIRTUAL_FILE);
        return file != null && file.isValid() && file.isDirectory() && file.isInLocalFileSystem() ? file : null;
    }

    @Override
    public void actionPerformed(AnActionEvent event) {
        Project project = event.getProject();
        VirtualFile folder = selectedFolder(event);
        if (project == null || folder == null) return;
        VirtualFile manifest = folder.findChild("module.json");
        String input;
        try {
            boolean complete = manifest != null && !new String(manifest.contentsToByteArray(), StandardCharsets.UTF_8)
                    .matches("(?s).*\"type\"\\s*:\\s*\"group\".*");
            input = complete ? folder.getName() : Messages.showInputDialog(project, "模块名（输入当前目录名可原地补全）", TITLE, Messages.getQuestionIcon());
        } catch (IOException error) {
            Messages.showErrorDialog(project, error.getMessage(), TITLE);
            return;
        }
        if (input == null || input.isBlank()) return;
        String name = input.trim();
        Path destination = folder.toNioPath();
        ApplicationManager.getApplication().executeOnPooledThread(() -> {
            try {
                Path jar = PathManager.getJarForClass(ModuleMenuAction.class);
                Path generator = jar.getParent().resolve("../generator/ModuleCreator.dll").normalize();
                Process process = new ProcessBuilder("dotnet", generator.toString(), destination.toString(), name)
                        .redirectErrorStream(true).start();
                String result = new String(process.getInputStream().readAllBytes(), StandardCharsets.UTF_8).trim();
                if (process.waitFor() != 0) throw new IOException(result);
                if (project.isDisposed()) return;
                LocalFileSystem fs = LocalFileSystem.getInstance();
                VirtualFile module = fs.refreshAndFindFileByNioFile(Path.of(result).getParent().getParent().getParent());
                if (module != null) module.refresh(false, true);
                VirtualFile script = fs.refreshAndFindFileByNioFile(Path.of(result));
                ApplicationManager.getApplication().invokeLater(() -> {
                    if (script != null && !project.isDisposed())
                        FileEditorManager.getInstance(project).openFile(script, true);
                });
            } catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
            } catch (Exception error) {
                ApplicationManager.getApplication().invokeLater(() -> {
                    if (!project.isDisposed()) Messages.showErrorDialog(project, error.getMessage(), TITLE);
                });
            }
        });
    }
}

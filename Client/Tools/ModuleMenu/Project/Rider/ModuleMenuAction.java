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

public class ModuleMenuAction extends DumbAwareAction {
    public static final class Complete extends ModuleMenuAction {}
    private final boolean complete = this instanceof Complete;
    private final String title = complete ? "补全模组" : "创建模组";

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
        String input = complete ? "" : Messages.showInputDialog(project, "模块名", title, Messages.getQuestionIcon());
        if (input == null || (!complete && input.isBlank())) return;
        String name = input.trim();
        Path destination = folder.toNioPath();
        ApplicationManager.getApplication().executeOnPooledThread(() -> {
            try {
                Path jar = PathManager.getJarForClass(ModuleMenuAction.class);
                Path generator = jar.getParent().resolve("../generator/ModuleCreator.dll").normalize();
                Process process = new ProcessBuilder("dotnet", generator.toString(),
                        complete ? "--complete" : destination.toString(), complete ? destination.toString() : name)
                        .redirectErrorStream(true).start();
                String result = new String(process.getInputStream().readAllBytes(), StandardCharsets.UTF_8).trim();
                if (process.waitFor() != 0) throw new IOException(result);
                if (project.isDisposed()) return;
                LocalFileSystem fs = LocalFileSystem.getInstance();
                VirtualFile module = fs.refreshAndFindFileByNioFile(complete ? Path.of(result) : Path.of(result).getParent().getParent().getParent());
                if (module != null) module.refresh(false, true);
                if (complete) return;
                VirtualFile script = fs.refreshAndFindFileByNioFile(Path.of(result));
                ApplicationManager.getApplication().invokeLater(() -> {
                    if (script != null && !project.isDisposed())
                        FileEditorManager.getInstance(project).openFile(script, true);
                });
            } catch (InterruptedException interrupted) {
                Thread.currentThread().interrupt();
            } catch (Exception error) {
                ApplicationManager.getApplication().invokeLater(() -> {
                    if (!project.isDisposed()) Messages.showErrorDialog(project, error.getMessage(), title);
                });
            }
        });
    }
}

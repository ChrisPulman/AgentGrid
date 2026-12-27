package org.agentgrid.editor;

import com.google.gson.*;
import com.intellij.ide.impl.TrustedProjects;
import com.intellij.openapi.actionSystem.*;
import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.editor.Editor;
import com.intellij.openapi.fileEditor.FileDocumentManager;
import com.intellij.openapi.fileEditor.OpenFileDescriptor;
import com.intellij.openapi.progress.*;
import com.intellij.openapi.project.DumbAwareAction;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.ui.*;
import com.intellij.openapi.vfs.LocalFileSystem;
import org.jetbrains.annotations.NotNull;
import javax.swing.*;
import java.awt.*;
import java.io.*;
import java.net.URI;
import java.net.http.*;
import java.nio.file.*;
import java.time.Duration;
import java.util.ArrayList;

/** Sends reviewed snapshots through the local bridge. Tokens remain in this action instance only. */
public final class SendContextAction extends DumbAwareAction {
    private String token;
    private static final String EMPTY = "00000000-0000-0000-0000-000000000000";
    private final HttpClient client = HttpClient.newBuilder().proxy(java.net.ProxySelector.of(null)).connectTimeout(Duration.ofSeconds(5)).followRedirects(HttpClient.Redirect.NEVER).build();

    @Override public @NotNull ActionUpdateThread getActionUpdateThread() { return ActionUpdateThread.BGT; }
    @Override public void update(@NotNull AnActionEvent event) {
        event.getPresentation().setEnabled(event.getProject() != null && event.getData(CommonDataKeys.EDITOR) != null);
    }
    @Override public void actionPerformed(@NotNull AnActionEvent event) {
        Project project = event.getProject();
        Editor editor = event.getData(CommonDataKeys.EDITOR);
        if (project == null || editor == null) return;
        if (!TrustedProjects.isTrusted(project)) { error(project, "Trust this project before sending context."); return; }
        var file = FileDocumentManager.getInstance().getFile(editor.getDocument());
        String text = editor.getSelectionModel().getSelectedText();
        if (file == null || !file.isInLocalFileSystem() || text == null || text.isEmpty() || text.length() > 131072 || project.getBasePath() == null) {
            error(project, "Save the file inside a local project and select between 1 and 131072 characters."); return;
        }
        if (token == null) {
            token = Messages.showPasswordDialog(project, "Enter the local bridge token. It stays in memory until the IDE closes.", "AgentGrid Local Bridge Token", null);
            if (token == null || token.length() < 32) { token = null; error(project, "The bridge token must have at least 32 characters."); return; }
        }
        String portText = Messages.showInputDialog(project, "Local bridge port", "AgentGrid Connection", null, "42871", null);
        if (portText == null) return;
        final int port;
        try { port = Integer.parseInt(portText); if (port < 1024 || port > 65535) throw new NumberFormatException(); }
        catch (NumberFormatException failure) { error(project, "Enter a port between 1024 and 65535."); return; }
        long stamp = editor.getDocument().getModificationStamp();
        int first = editor.getDocument().getLineNumber(editor.getSelectionModel().getSelectionStart()) + 1;
        boolean dirty = FileDocumentManager.getInstance().isDocumentUnsaved(editor.getDocument());
        new Task.Backgroundable(project, "AgentGrid editor context", true) {
            @Override public void run(@NotNull ProgressIndicator indicator) {
                try {
                    Path root = Path.of(project.getBasePath()).toRealPath();
                    Path source = Path.of(file.getPath()).toRealPath();
                    if (!source.startsWith(root)) throw new IOException("The selected file is outside the local project.");
                    JsonObject catalog = json(port, "/catalog", null);
                    ArrayList<JsonObject> mappings = new ArrayList<>();
                    for (JsonElement entry : catalog.getAsJsonArray("projects")) {
                        JsonObject mapping = entry.getAsJsonObject();
                        if (Path.of(mapping.get("root").getAsString()).toRealPath().equals(root)) mappings.add(mapping);
                    }
                    if (mappings.isEmpty()) throw new IOException("No exact local host and project mapping matches this project. Add its folder in AgentGrid.");
                    JsonObject[] approved = new JsonObject[1];
                    ApplicationManager.getApplication().invokeAndWait(() -> {
                        if (project.isDisposed()) return;
                        String[] labels = mappings.stream().map(mapping -> mapping.get("name").getAsString() + " / " + mapping.get("hostId").getAsString() + " / " + mapping.get("projectId").getAsString()).toArray(String[]::new);
                        int selected = choose(project, "Match the project and local host", "AgentGrid Project", labels);
                        if (selected < 0) return;
                        JsonObject mapping = mappings.get(selected);
                        ArrayList<String> taskIds = new ArrayList<>(); taskIds.add(EMPTY);
                        ArrayList<String> tasks = new ArrayList<>(); tasks.add("New task");
                        for (JsonElement entry : catalog.getAsJsonArray("tasks")) {
                            JsonObject task = entry.getAsJsonObject();
                            if (task.get("projectId").equals(mapping.get("projectId"))) { taskIds.add(task.get("taskId").getAsString()); tasks.add(task.get("title").getAsString()); }
                        }
                        int task = choose(project, "Choose a new or existing task", "AgentGrid Target Task", tasks.toArray(String[]::new));
                        if (task < 0) return;
                        String prompt = Messages.showInputDialog(project, "What should the grid do?", "AgentGrid Task Instruction", null);
                        if (prompt == null || prompt.isBlank()) return;
                        if (prompt.length() > 16384) { error(project, "The instruction exceeds 16384 characters."); return; }
                        String relative = root.relativize(source).toString().replace('\\', '/');
                        String preview = prompt + "\n\n[Editor source " + relative + "#L" + first + " | " + (dirty ? "unsaved snapshot" : "saved snapshot") + "]\n" + text + "\n[End of editor source]";
                        if (!new Preview(project, preview, labels[selected] + " / " + tasks.get(task)).showAndGet()) return;
                        if (!TrustedProjects.isTrusted(project) || stamp != editor.getDocument().getModificationStamp()) { error(project, "The document or trust changed. Preview the selection again."); return; }
                        JsonObject body = mapping.deepCopy();
                        body.addProperty("path", relative); body.addProperty("firstLine", first); body.addProperty("text", text); body.addProperty("prompt", prompt);
                        body.addProperty("taskId", taskIds.get(task)); body.addProperty("isDirty", dirty); body.addProperty("isTrusted", true);
                        approved[0] = body;
                    });
                    if (approved[0] == null || indicator.isCanceled()) return;
                    String taskId = json(port, "/context", approved[0]).get("taskId").getAsString();
                    JsonObject latest = null;
                    boolean active = true;
                    while (active && !indicator.isCanceled() && !project.isDisposed()) {
                        HttpResponse<InputStream> response = client.send(request(port, "/progress?task=" + taskId, null), HttpResponse.BodyHandlers.ofInputStream());
                        try (var reader = new BufferedReader(new InputStreamReader(response.body(), java.nio.charset.StandardCharsets.UTF_8))) {
                            if (response.statusCode() != 200) throw new IOException("Progress failed. Check AgentGrid before retrying the task.");
                            String row;
                            while (!indicator.isCanceled() && (row = reader.readLine()) != null) {
                                if (row.length() > 2097152) throw new IOException("Bridge response exceeds the limit.");
                                latest = JsonParser.parseString(row).getAsJsonObject();
                                indicator.setText(latest.get("state").getAsString());
                                active = latest.get("isActive").getAsBoolean();
                            }
                        }
                    }
                    JsonObject result = latest;
                    if (result != null && !indicator.isCanceled()) ApplicationManager.getApplication().invokeLater(() -> openChange(project, root, result));
                } catch (Exception failure) {
                    if (!indicator.isCanceled()) ApplicationManager.getApplication().invokeLater(() -> error(project, failure.getMessage() + " Check AgentGrid before retrying. The task may continue."));
                }
            }
        }.queue();
    }
    private HttpRequest request(int port, String route, JsonObject body) {
        var request = HttpRequest.newBuilder(URI.create("http://127.0.0.1:" + port + route)).timeout(Duration.ofSeconds(45)).header("Authorization", "Bearer " + token);
        if (body == null) return request.GET().build();
        return request.header("Content-Type", "application/json").POST(HttpRequest.BodyPublishers.ofString(body.toString())).build();
    }
    private JsonObject json(int port, String route, JsonObject body) throws IOException, InterruptedException {
        var response = client.send(request(port, route, body), HttpResponse.BodyHandlers.ofString());
        if (response.body().length() > 2097152) throw new IOException("Bridge response exceeds the limit.");
        if (response.statusCode() != 200) {
            if (response.statusCode() == 403) token = null;
            throw new IOException("Local bridge returned " + response.statusCode() + ". " + (response.statusCode() == 400 ? response.body() : "Check token, port and project mapping."));
        }
        return JsonParser.parseString(response.body()).getAsJsonObject();
    }
    private static void openChange(Project project, Path root, JsonObject frame) {
        if (project.isDisposed() || !TrustedProjects.isTrusted(project)) return;
        var changes = frame.getAsJsonArray("changes");
        if (changes.isEmpty()) return;
        String[] names = new String[changes.size()];
        for (int i = 0; i < names.length; i++) names[i] = changes.get(i).getAsJsonObject().get("path").getAsString();
        int choice = choose(project, "Current working tree changes may include earlier edits", "AgentGrid Open Changed File", names);
        if (choice < 0) return;
        try {
            Path path = root.resolve(names[choice]).toRealPath();
            if (!path.startsWith(root)) throw new IOException("The file is outside the matched project.");
            var file = LocalFileSystem.getInstance().refreshAndFindFileByNioFile(path);
            if (file != null) new OpenFileDescriptor(project, file, Math.max(0, changes.get(choice).getAsJsonObject().get("line").getAsInt() - 1), 0).navigate(true);
        } catch (IOException failure) { error(project, failure.getMessage()); }
    }
    private static void error(Project project, String message) {
        if (!project.isDisposed()) Messages.showErrorDialog(project, message, "AgentGrid");
    }
    private static int choose(Project project, String prompt, String title, String[] choices) {
        var dialog = new Choice(project, prompt, title, choices);
        return dialog.showAndGet() ? dialog.values.getSelectedIndex() : -1;
    }
    private static final class Choice extends DialogWrapper {
        private final String prompt;
        private final JComboBox<String> values;
        Choice(Project project, String prompt, String title, String[] choices) {
            super(project); this.prompt = prompt; values = new JComboBox<>(choices);
            var renderer = new DefaultListCellRenderer(); renderer.putClientProperty("html.disable", Boolean.TRUE); values.setRenderer(renderer);
            setTitle(title); init();
        }
        @Override protected JComponent createCenterPanel() {
            var panel = new JPanel(new BorderLayout(0, 8));
            var label = new JLabel(prompt); label.setLabelFor(values);
            values.getAccessibleContext().setAccessibleName(prompt);
            panel.add(label, BorderLayout.NORTH); panel.add(values, BorderLayout.CENTER);
            return panel;
        }
        @Override public JComponent getPreferredFocusedComponent() { return values; }
    }
    private static final class Preview extends DialogWrapper {
        private final String text;
        private final String target;
        Preview(Project project, String text, String target) { super(project); this.text = text; this.target = target; setTitle("AgentGrid Context Preview"); setOKButtonText("Send"); init(); }
        @Override protected JComponent createCenterPanel() {
            var panel = new JPanel(new BorderLayout(0, 8));
            var label = new JLabel(); label.putClientProperty("html.disable", Boolean.TRUE); label.setText(target); panel.add(label, BorderLayout.NORTH);
            var area = new JTextArea(text, 20, 80); area.setEditable(false); area.setLineWrap(true); area.setWrapStyleWord(true);
            area.getAccessibleContext().setAccessibleName("Selected source and instruction preview");
            panel.add(new JScrollPane(area), BorderLayout.CENTER);
            panel.add(new JLabel("Unsaved text is a snapshot. AgentGrid approvals still apply."), BorderLayout.SOUTH);
            return panel;
        }
    }
}

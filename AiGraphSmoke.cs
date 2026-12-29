using System.Net;
using System.Text.Json;

namespace KlikerBlocks;

internal static class AiGraphSmoke
{
    private const string FakeKey = "fake-local-test-key";
    private const string FakeOpenRouterKey = "sk-or-v1-local-test-fixture";
    private const string Description = "Wait half a second and write Done to the journal.";

    private sealed class RouteHandler(bool cloud, string mode = "") : HttpMessageHandler
    {
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Calls++;
            Check(req.RequestUri!.Host == (cloud ? "openrouter.ai" : "127.0.0.1"), "host");
            Check((req.Headers.Authorization != null) == cloud, "credentials isolated");
            if (mode == "alternate" && req.RequestUri!.Port is 49111 or 50123)
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"data":[{"id":"other-model-7b","owned_by":"strata","meta":{"label":"Example 7B"}}]}""") };
            if (req.RequestUri!.Port == 8080)
            {
                if (mode == "offline") throw new HttpRequestException();
                if (mode == "desktop") return new(HttpStatusCode.OK) { Content = new StringContent("""{"data":[{"id":"iq3_s","owned_by":"strata","meta":{"label":"Qwen3.8-Flash-Next IQ3_S"}},{"id":"foreign","owned_by":"other"}]}""") };
                if (req.Method == HttpMethod.Get)
                {
                    Check(req.RequestUri.AbsolutePath == "/v1/models", "Strata discovery");
                    return new(HttpStatusCode.OK) { Content = new StringContent("""{"data":[{"id":"demo"}]}""") };
                }
                Check(req.RequestUri.AbsolutePath == "/v1/chat/completions", "Strata generation");
                using var payload = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
                Check(!payload.RootElement.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean(), "Strata direct response");
                return new(HttpStatusCode.OK) { Content = new StringContent(Response(AiGraphGenerator.Example)) };
            }
            if (req.Method == HttpMethod.Get)
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"models":[{"name":"demo"},{"name":"remote:cloud"},{"name":"remote","remote_host":"external"}]}""") };
            using var body = JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
            var messages = body.RootElement.GetProperty("messages");
            if (messages.GetArrayLength() == 0)
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"done":true}""") };
            if (mode == "long")
            {
                Check(messages[1].GetProperty("content").GetString() == new string('я', 5000) &&
                    messages[0].GetProperty("content").GetString()!.Contains("SkyNotes recipe"), "unabridged local task");
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
                    { done = true, message = new { content = AiGraphGenerator.Example } })) };
            }
            Check(messages.GetArrayLength() == 2 && messages[0].GetProperty("content").GetString() == AiGraphGenerator.CurrentPrompt("custom", Description, "demo", !cloud) &&
                messages[1].GetProperty("content").GetString() == Description, "prompt, description and clean history");
            if (mode == "fail") return new(HttpStatusCode.ServiceUnavailable);
            if (mode == "timeout") throw new TaskCanceledException();
            if (mode == "cancel") await Task.Delay(Timeout.Infinite, ct);
            var code = AiGraphGenerator.Example;
            if (!cloud)
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { done = true, message = new { content = code } })) };
            var chunk = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = code }, finish_reason = "stop" } } });
            return new(HttpStatusCode.OK) { Content = new StringContent("data: " + chunk + "\n\ndata: [DONE]\n\n", System.Text.Encoding.UTF8, "text/event-stream") };
        }
    }

    internal static void TestModelWindow()
    {
        var store = new AiGraphSettings(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            foreach (string language in new[] { "ru", "en" })
            {
                UiLanguage.Configure(language);
                new GraphPreferences().Save(store);
                using var form = new AiGraphForm(store) { StartPosition = FormStartPosition.Manual,
                    Location = new Point(-10000, -10000), ShowInTaskbar = false };
                form.Show();
                Application.DoEvents();
                var layout = form.Controls.OfType<TableLayoutPanel>().Single();
                var row = layout.Controls.OfType<TableLayoutPanel>().Single();
                var generate = (Button)layout.GetControlFromPosition(0, 5)!;
                var insert = (Button)layout.GetControlFromPosition(1, 9)!;
                foreach (var size in new[] { form.MinimumSize, form.Size })
                {
                    form.Size = size;
                    var tools = layout.GetControlFromPosition(1, 3)!;
                    Check(tools.Right <= layout.Width && tools.Bottom <= layout.GetControlFromPosition(0, 4)!.Top &&
                        generate.Top >= layout.GetControlFromPosition(0, 4)!.Bottom &&
                        insert.Top >= layout.GetControlFromPosition(0, 8)!.Bottom && insert.Right <= layout.Width &&
                        insert.Left > generate.Right && !insert.Enabled, "action layout");
                }
                var cloud = (ComboBox)row.GetControlFromPosition(1, 0)!;
                var local = (ComboBox)row.GetControlFromPosition(1, 1)!;
                Check(local.Visible && cloud.Visible && local.Width > 120 && local.Top >= cloud.Bottom, "model row layout");
                Check(cloud.SelectedIndex == 0 && local.SelectedIndex == 0, "none selected");
                cloud.SelectedIndex = 1;
                Check(GraphPreferences.Load(store).Cloud, "saved cloud selection");
                local.SelectedIndex = local.Items.Add(new LocalChoice("Strata", "demo", 8090, false));
                Check(GraphPreferences.Load(store) is { Model: "demo", Provider: "Strata", Port: 8090, Cloud: true },
                    "saved Strata selection and cloud fallback");
                var activity = layout.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<ProgressBar>()).Single();
                var phase = (Label)layout.GetControlFromPosition(0, 9)!;
                form.Working("2/5", "Strata", 10);
                Check(activity.Visible && phase.Text.Contains("2/5") && phase.Text.Contains("00:"), "retry countdown");
                form.Working("2/5", "Strata");
                Check(activity.Visible && phase.Text.StartsWith("2/5"), "correction activity");
                form.Finish("OK", Color.SeaGreen);
                Check(!activity.Visible && phase.Text == "OK", "activity stopped");
                local.SelectedIndex = 0;
                cloud.SelectedIndex = 0;
                var open = layout.Controls.OfType<FlowLayoutPanel>().SelectMany(x => x.Controls.OfType<Button>())
                    .Single(x => x.Text == AiGraphText.Local("Системный промпт…", "System prompt…"));
                foreach (bool restore in new[] { false, true })
                {
                    Exception? failure = null;
                    form.BeginInvoke((Action)(() =>
                    {
                        var window = Application.OpenForms.Cast<Form>().Single(x => x.Text == AiGraphText.Local("Системный промпт", "System prompt"));
                        try
                        {
                            var text = window.Controls.OfType<TextBox>().Single();
                            var buttons = window.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>();
                            Check(text.Visible && !text.ReadOnly && text.Text.ReplaceLineEndings("\n") ==
                                (restore ? "custom" : AiGraphGenerator.DefaultInstructions), "prompt reopened");
                            if (restore) buttons.Single(b => b.Text == AiGraphText.Local("Восстановить исходный", "Restore original")).PerformClick();
                            else text.Text = "custom";
                            buttons.Single(b => b.Text == AiGraphText.Local("Сохранить", "Save")).PerformClick();
                        }
                        catch (Exception ex) { failure = ex; window.Close(); }
                    }));
                    open.PerformClick();
                    if (failure != null) throw failure;
                    Check(GraphPreferences.Load(store).Prompt == (restore ? null : "custom"), "window prompt saved");
                }
                form.Close();
                Console.WriteLine("AI window " + language + " passed.");
            }
        }
        finally { File.Delete(store.FilePath + ".preferences"); }
    }

    private sealed class FixedReply(string graph) : HttpMessageHandler
    {
        public int Calls;
        internal string LastFeedback = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var messages = json.RootElement.GetProperty("messages");
            LastFeedback = messages[messages.GetArrayLength() - 1].GetProperty("content").GetString()!;
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
                { done = true, message = new { content = graph } })) };
        }
    }

    internal static void TestPaths()
    {
        var graph = ProjectCompatibility.Read(Path.Combine(AppContext.BaseDirectory, "Examples", "Notepad_dialog_checked.klb"));
        var code = GraphCodeCodec.Serialize(graph).ReplaceLineEndings("\n");
        AiGraphGenerator.ValidateCode(code);
        try
        {
            AiGraphGenerator.ValidateCode(code.Replace("project_folder", "unknown_folder"));
            throw new Exception("Undefined folder accepted");
        }
        catch (AiGraphException ex) when (ex.Message.Contains("unknown_folder")) { }

        var folder = Directory.CreateTempSubdirectory("Kliker Paths ");
        try
        {
            var create = graph.Nodes.Single(n => n.Kind == "CreateFile");
            create.Links["Далее"] = null; // Test only the file branches, never launch a process.
            foreach (var node in graph.Nodes.Where(n => n.Kind is "CreateFile" or "IfPathExists"))
                node.Values["Path"] = @"${project_folder}\nested\dialog.txt";
            var logs = new List<string>();
            void Run() => new Runner(graph, logs.Add, (_, _) => { }, folder.FullName).RunAsync(default).GetAwaiter().GetResult();
            string file = Path.Combine(folder.FullName, "nested", "dialog.txt");
            Run();
            if (File.ReadAllText(file) != create.Value("Content")) throw new Exception("Dialog mismatch");
            File.WriteAllText(file, "keep");
            Run();
            if (File.ReadAllText(file) != "keep") throw new Exception("File overwritten");
            File.Delete(file);
            Directory.CreateDirectory(file);
            Run();
            if (!Directory.Exists(file) || logs.Count(line => line.Contains("Путь занят")) != 2)
                throw new Exception("Expected both file and directory conflicts");
        }
        finally { folder.Delete(true); }
        Console.WriteLine("Project path, unknown variable and file/folder conflicts passed.");
    }

    internal static async Task TestLinks(string? fixture = null)
    {
        const string sample = """
            # Kliker Blocks GRAPH 1
            block b1 Start 40 80
              link "Далее" -> b2
            end
            block b2 CreateFile 580 80
              value "Path" = "Dialog.txt"
              value "Content" = "Hello"
            end
            block b3 RunFile 1120 80
              value "Path" = "C:\\Windows\\System32\\notepad.exe"
              value "Arguments" = "\"${created_file}\""
              value "WaitForExit" = "Нет"
              link "Далее" -> b4
            end
            block b4 Log 1660 80
              value "Text" = "Done"
            end
            """;
        var source = (fixture ?? sample.Replace(@"C:\\Windows\\System32", Environment.SystemDirectory.Replace(@"\", @"\\"))).ReplaceLineEndings("\n").Trim();
        var target = new AiGraphConnection(AiGraphGenerator.Ollama, "demo", "");
        const string link = "link \"Далее\" -> b3";
        string? repaired = null;
        using var handler = new FixedReply(source);
        using var client = new HttpClient(handler);
        var code = await AiGraphGenerator.GenerateAsync(target, Description, default, client, correctionCount: 10,
            waitForCorrection: (_, _) => Task.CompletedTask, onLinkRepair: statement => repaired = statement);
        var expected = source.Split('\n').ToList();
        expected.Insert(7, "  " + link);
        Check(handler.Calls == 1 && repaired == link && code == string.Join("\n", expected), "restore only the missing Notepad link");
        var unsafeGraph = source.Replace("notepad.exe", "other.exe");
        using var blocked = new FixedReply(unsafeGraph);
        using var other = new HttpClient(blocked);
        try
        {
            await AiGraphGenerator.GenerateAsync(target, Description, default, other, correctionCount: 10,
                waitForCorrection: (_, _) => Task.CompletedTask);
            throw new Exception("Unexpected automatic link to a different executable");
        }
        catch (AiGraphException ex)
        {
            Check(blocked.Calls == 3 && blocked.LastFeedback.Contains("Line 8:") &&
                blocked.LastFeedback.Contains("b2 (CreateFile)") && blocked.LastFeedback.Contains(link) &&
                ex.Message.Contains(link), "precise upstream feedback and bounded retries");
        }
        foreach (var invalid in new[] {source.Replace("created_file", "other"),
            source.Replace("\nend\nblock b3", "\n  link \"Далее\" -> none\nend\nblock b3"),
            source.Replace(" Log ", " TypeText ")})
        {
            try { AiGraphGenerator.ValidateCode(invalid, "test", _ => throw new Exception("Unsafe automatic link")); }
            catch (AiGraphException) { continue; }
            throw new Exception("Unexpected successful validation");
        }
        Console.WriteLine("Notepad link, feedback, negative cases and retry limit passed.");
    }

    internal static void TestWindowReadiness()
    {
        var prompt = AiGraphGenerator.CurrentPrompt("custom", "Открой блокнот и напиши диалог", "demo", true);
        foreach (var kind in new[] { "RunFile", "CreateFile", "WaitEvent", "ActivateWindow", "TypeText", "Key", "DateTools", "IfPathExists" })
            Check(prompt.Contains("\n\n" + kind + " | "), "Notepad reference " + kind);

        Check(prompt.Contains("File safety:") && prompt.Contains("${project_folder}"), "file rules for custom prompts");
        var sky = AiGraphGenerator.CurrentPrompt("custom", "Сделай заметку SkyNotes", "demo", true);
        Check(sky.Contains("SkyNotes is block Note") && sky.Split("\n\nNote | ").Length == 2 &&
            BlockCatalog.Get("Note").Fields.All(field => sky.Contains("  " + field.Key + " | ")), "complete SkyNotes reference");
        var brightnessPrompt = AiGraphGenerator.PreviewSystemPrompt(AiGraphSettings.DefaultModel, "откроет окно для регулировки яркости монитора");
        Check(brightnessPrompt.Contains("RunFile | "), "legacy compact reference retains RunFile");
        var graph = new ProjectModel();
        graph.Nodes.Clear();
        BlockNode Add(string kind)
        {
            var item = BlockCatalog.Create(kind, 40 + graph.Nodes.Count * 540, 80);
            graph.Nodes.Add(item);
            return item;
        }
        var start = Add("Start");
        var launch = Add("RunFile");
        launch.Values["Path"] = @"C:\Windows\System32\notepad.exe";
        var input = Add("TypeText");
        start.Links["Далее"] = launch.Id;
        launch.Links["Далее"] = input.Id;
        void Invalid(string hint)
        {
            try { AiGraphGenerator.ValidateCode(GraphCodeCodec.Serialize(graph).ReplaceLineEndings("\n")); }
            catch (AiGraphException ex) when (ex.Message.Contains(hint)) { return; }
            throw new Exception("Expected readiness failure: " + hint);
        }
        Invalid("Перед вводом");
        var pause = Add("Wait");
        launch.Links["Далее"] = pause.Id;
        pause.Links["Далее"] = input.Id;
        Invalid("Перед вводом");
        var wait = Add("WaitEvent");
        pause.Links["Далее"] = wait.Id;
        wait.Links["Событие"] = input.Id;
        Invalid("Перед вводом");
        var activate = Add("ActivateWindow");
        wait.Links["Событие"] = activate.Id;
        activate.Links["Далее"] = input.Id;
        wait.Links["Таймаут"] = activate.Id;
        Invalid("Разделите");
        wait.Links["Таймаут"] = Add("Stop").Id;
        AiGraphGenerator.ValidateCode(GraphCodeCodec.Serialize(graph).ReplaceLineEndings("\n"));

        const string task = "Открывай программу блокнот, и там печатается текст в виде поочередного печатания их сообщений";
        var liveGraph = ProjectCompatibility.Read(Path.Combine(AppContext.BaseDirectory, "Examples", "Notepad_live_typing.klb"));
        var liveCode = AiGraphGenerator.ValidateCode(GraphCodeCodec.Serialize(liveGraph).ReplaceLineEndings("\n"));
        AiGraphGenerator.CheckTypingRequest(task, liveCode, "test");
        Check(liveGraph.Nodes.Count(n => n.Kind == "TypeText") == 13 && liveGraph.Nodes.Count(n => n.Kind == "Key") == 12 &&
            liveGraph.Nodes.Single(n => n.Kind == "CreateFile").Value("Content") == "", "live dialog structure");
        var sent = new List<string>();
        var delays = new List<int>();
        Task Delay(int ms, CancellationToken _) { delays.Add(ms); return Task.CompletedTask; }
        Runner.TypePacedAsync("А🙂я", 50, sent.Add, () => true, Delay, default).GetAwaiter().GetResult();
        Check(sent.SequenceEqual(new[] { "А", "🙂", "я" }) && delays.SequenceEqual(new[] { 50, 50 }), "paced Unicode");
        try
        {
            Runner.TypePacedAsync("аб", 50, sent.Add, () => sent.Count == 3, Delay, default).GetAwaiter().GetResult();
            throw new Exception("Expected focus loss");
        }
        catch (InvalidOperationException) when (sent.Count == 4) { }
        var example = ProjectCompatibility.Read(Path.Combine(AppContext.BaseDirectory, "Examples", "Notepad_dialog.klb"));
        try
        {
            AiGraphGenerator.CheckTypingRequest(task, GraphCodeCodec.Serialize(example), "test");
            throw new Exception("Expected rejection of prefilled text");
        }
        catch (AiGraphException ex) when (ex.Message.Contains("печать")) { }
        try
        {
            AiGraphGenerator.ValidateCode(liveCode.Replace("stamp", "_time_t"));
            throw new Exception("Live timestamp accepted");
        }
        catch (AiGraphException ex) when (ex.Message.Contains("_time_t")) { }
        Console.WriteLine("Live typing, focus loss, clock variable and prefilled graph rejection passed.");
        AiGraphGenerator.ValidateCode(GraphCodeCodec.Serialize(example).ReplaceLineEndings("\n"));
        // Execute only file generation in a temporary directory, never start a GUI during this test.
        var create = example.Nodes.Single(x => x.Kind == "CreateFile");
        create.Links["Далее"] = null;
        Check(example.Nodes.Take(3).Select(x => x.Kind).SequenceEqual(new[] { "Start", "DateTools", "CreateFile" }), "example prefix");
        example.Nodes = example.Nodes.Take(3).ToList();
        var temp = Directory.CreateTempSubdirectory("kliker-dialog-");
        try
        {
            new Runner(example, _ => { }, (_, _) => { }, temp.FullName).RunAsync(default).GetAwaiter().GetResult();
            var lines = File.ReadAllLines(temp.GetFiles("Dialog-*.txt").Single().FullName);
            Check(lines.Length == 11 && lines[0] == "Давай играть вместе" &&
                Enumerable.Range(1, 10).All(i => lines[i].StartsWith($"Игрок {2 - i % 2}: ")), "heading and ten alternating lines");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Launch readiness and 10-message Notepad example passed.");
    }

    internal static async Task TestRoutes()
    {
        var store = new AiGraphSettings(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var prefs = new GraphPreferences(false, "demo", AiGraphGenerator.SystemPrompt + "\ncustom");
            prefs.Save(store);
            Check(GraphPreferences.Load(store) == prefs, "persist full prompt and local choice");
            new GraphPreferences().Save(store);
            Check(GraphPreferences.Load(store) == new GraphPreferences(), "reset prompt and models");
        }
        finally { File.Delete(store.FilePath + ".preferences"); }
        var remote = new AiGraphConnection(AiGraphSettings.OpenRouter, AiGraphSettings.NemotronModel, FakeOpenRouterKey);
        foreach (var mode in new[] { "both", "local", "cloud", "fail", "timeout", "cancel", "none", "offline" })
        {
            var a = new RouteHandler(false, mode == "offline" ? "fail" : mode);
            var b = new RouteHandler(true);
            using var local = new HttpClient(a);
            using var cloud = new HttpClient(b);
            using var cancel = new CancellationTokenSource();
            if (mode == "cancel") cancel.CancelAfter(100);
            try
            {
                var result = await AiGraphGenerator.GeneratePreferredAsync(mode is "none" or "cloud" ? null : "demo",
                    mode is "local" or "none" or "offline" ? null : remote, Description, "custom", cancel.Token,
                    _ => { }, localClient: local, cloudClient: cloud);
                Check(mode is not ("cancel" or "none" or "offline") && result.Code == AiGraphGenerator.Example, "valid route " + mode);
            }
            catch (OperationCanceledException) when (mode == "cancel") { }
            catch (AiGraphException) when (mode is "none" or "offline") { }
            Check(b.Calls == (mode is "cloud" or "fail" or "timeout" ? 1 : 0), "cloud calls " + mode);
            Check(a.Calls == (mode is "cloud" or "none" ? 0 : 2), "local calls " + mode);
        }
        using var stub = new HttpClient(new RouteHandler(false));
        Check((await AiGraphGenerator.InstalledAsync(default, stub)).SequenceEqual(["demo"]), "exclude remote models");
        await AiGraphGenerator.PreloadAsync("demo", default, stub);
        var root = Directory.CreateTempSubdirectory("kliker-strata-");
        try
        {
            var install = root.CreateSubdirectory("install");
            File.WriteAllText(Path.Combine(install.FullName, "strata-demo.json"), """{"model_name":"demo","port":8080}""");
            File.WriteAllText(Path.Combine(install.FullName, "strata-bad.json"), "{");
            var (models, _) = await AiGraphGenerator.DiscoverModels(default, root.FullName, stub);
            Check(models.Length == 2 && models.All(x => x.Name == "demo" && x.Ready) &&
                models.Select(x => x.Provider).Distinct().Count() == 2, "keep same name across providers");
            using var offline = new HttpClient(new RouteHandler(false, "offline"));
            using var alternate = new HttpClient(new RouteHandler(false, "alternate"));
            foreach (int port in new[] { 49111, 50123 })
            {
                var list = await AiGraphGenerator.ServedAsync(port, default, alternate, desktop: true);
                var match = AiGraphGenerator.MatchDesktop(list, "example-7b");
                Check(match?.ActivePort == port && match.ApiId == "other-model-7b" &&
                    AiGraphGenerator.MatchDesktop(list, "qwen3.8-flash-next-iq3_s") == null, "changed Strata port and model");
            }
            using var desktop = new HttpClient(new RouteHandler(false, "desktop"));
            var live = await AiGraphGenerator.ServedAsync(8080, default, desktop, desktop: true);
            Check(live is [{ Name: "qwen3.8-flash-next-iq3_s", ApiId: "iq3_s" }], "Strata Desktop model alias");
            var (saved, _) = await AiGraphGenerator.DiscoverModels(default, root.FullName, offline);
            Check(saved.Any(x => x.Provider == "Strata" && !x.Ready), "discover stopped Strata");
            var graph = await AiGraphGenerator.GeneratePreferredAsync("demo", null, Description, null, default,
                _ => { }, localClient: stub, localProvider: "Strata");
            Check(graph.Provider == "Strata" && graph.Code == AiGraphGenerator.Example, "Strata response validated");
            using var fallback = new HttpClient(new RouteHandler(true));
            var backup = await AiGraphGenerator.GeneratePreferredAsync("demo", remote, Description, "custom", default,
                _ => { }, localClient: offline, cloudClient: fallback, localProvider: "Strata");
            Check(backup.Provider == "OpenRouter", "Strata fallback");
        }
        finally { root.Delete(true); }
        using (var local = new HttpClient(new RouteHandler(false, "long")))
        {
            var large = new string('я', 5000);
            var result = await AiGraphGenerator.GeneratePreferredAsync("demo", null, large, null, default, _ => { }, localClient: local);
            Check(result.Provider == "Ollama", "long local task accepted");
            var remoteHandler = new RouteHandler(true);
            using var offline = new HttpClient(new RouteHandler(false, "offline"));
            using var fallback = new HttpClient(remoteHandler);
            try
            {
                await AiGraphGenerator.GeneratePreferredAsync("demo", remote, large, null, default,
                    _ => { }, localClient: offline, cloudClient: fallback, localProvider: "Strata");
                throw new Exception("Large task should not reach cloud");
            }
            catch (AiGraphException) when (remoteHandler.Calls == 0) { }
        }
        var full = AiGraphGenerator.CurrentPrompt("custom", Description, "demo", false);
        var compact = AiGraphGenerator.CurrentPrompt("custom", "Use WaitSystem", "demo", true);
        Check(compact.StartsWith("custom") && compact.Length > full.Length && compact.Contains(full) && compact.Contains("WaitSystem | "),
            "complete local reference with custom instructions");
        Check(full.StartsWith("custom\nKliker Blocks " + AppIdentity.VersionLabel), "current capabilities with custom prompt");
        foreach (var spec in BlockCatalog.All.Where(x => x.Kind != "ShowcaseStep"))
            Check(full.Split("\n\n" + spec.Kind + " | ").Length == 2, "one current entry per kind " + spec.Kind);
        var legacy = "user notes" + full[full.IndexOf("\nBlock reference: each entry", StringComparison.Ordinal)..] + "\nmore notes";
        var migrated = AiGraphGenerator.CurrentPrompt(legacy, Description, "demo", false);
        Check(migrated.StartsWith("user notes\nmore notes\n") && migrated.Split("\n\nStart | ").Length == 2, "legacy prompt");
        Check(AiGraphGenerator.PreviewSystemPrompt(AiGraphSettings.DefaultModel, "Wait").Contains("Wait | "), "compact reference");
        Console.WriteLine("Local model routing and settings tests passed.");
    }

    public static void Run()
    {
        var path = Path.Combine(Path.GetTempPath(), "kliker-ai-test-" + Guid.NewGuid().ToString("N") + ".json");
        var store = new AiGraphSettings(path);
        var connection = new AiGraphConnection(AiGraphSettings.Groq, AiGraphSettings.DefaultModel, FakeKey);
        try
        {
            foreach (var language in new[] { "ru", "en" })
            {
                UiLanguage.Configure(language);
                var prompt = AiGraphGenerator.VerifySystemPrompt(AiGraphGenerator.SystemPrompt);
                Check(UiLanguage.T(AiGraphText.HelpTitle) == (language == "ru" ? AiGraphText.HelpTitle : "Generate a graph with AI"),
                    "the AI Help article label is localized");
                Check(prompt.Contains("IfAnd |", StringComparison.Ordinal) && prompt.Contains("CreateFile |", StringComparison.Ordinal),
                    "the generated prompt includes current block entries");
                using var view = AiGraphForm.CreateSystemPromptView();
                var displayed = view.Controls.OfType<TextBox>().Single();
                Check(!displayed.ReadOnly && displayed.Text.ReplaceLineEndings("\n") == AiGraphGenerator.DefaultInstructions,
                    "the prompt editor accepts changes and shows the exact system prompt");
                Check(view.Text == (language == "ru" ? "Системный промпт" : "System prompt"),
                    "the prompt viewer is localized");
                using var settingsForm = new AiGraphSettingsForm(store);
                var keyField = settingsForm.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<TextBox>()
                    .Single(field => field.UseSystemPasswordChar);
                Check(keyField.Text.Length == 0, "settings never display a saved API key");

                using var handler = new TestHandler(HttpStatusCode.OK, Response(AiGraphGenerator.Example));
                using var client = new HttpClient(handler);
                Reject(() => Generate(connection, client, prompt + "\nchanged"), language == "ru" ? "целостности" : "integrity");
                Reject(() => Generate(connection, client, description: FakeKey), language == "ru" ? "Удалите ключ" : "Remove the API key");
                Check(handler.Sends == 0, "invalid prompt and leaked key are rejected before any HTTP request");
                Check(Generate(connection, client) == AiGraphGenerator.Example && handler.Sends == 1, "valid Groq response produces a usable graph");
                using var denied = new HttpClient(new ModelsHandler(AiGraphSettings.DefaultModel, networkDenied: true));
                Reject(() => AiGraphGenerator.CheckConnectionAsync(connection, CancellationToken.None, denied).GetAwaiter().GetResult(),
                    language == "ru" ? "с текущей сети (HTTP 403)" : "from the current network (HTTP 403)");
            }

            Check(store.Load() is null, "no AI settings on a fresh installation");
            string pathGraph = AiGraphGenerator.Example.Replace("block b2 Wait 580 80", "block b2 InputDialog 580 80")
                .Replace("""value "Milliseconds" = "500" """.TrimEnd(), """value "Default" = "%USERPROFILE%\Documents" """.TrimEnd());
            try
            {
                AiGraphGenerator.ValidateCode(pathGraph);
                throw new InvalidOperationException("The unescaped path passed validation.");
            }
            catch (AiGraphException error)
            {
                Check(error.Message.Contains("line 6", StringComparison.OrdinalIgnoreCase) &&
                    error.Message.Contains("Default", StringComparison.Ordinal),
                    "an invalid Windows path identifies the exact line and field");
            }
            var fixedPathGraph = GraphCodeCodec.Parse(AiGraphGenerator.ValidateCode(AiGraphGenerator.RepairGeneratedCode(pathGraph)));
            Check(fixedPathGraph[1].Value("Default") == @"%USERPROFILE%\Documents",
                "the malformed path from diagnostics is repaired without changing the decoded value");
            Reject(() => AiGraphGenerator.ValidateCode(pathGraph.Replace("""\Documents""", """\\Documents""") + "\nend"),
                "extra end line");
            var unreachable = AiGraphGenerator.Example.Replace("link \"Далее\" -> b3", "link \"Далее\" -> none");
            Reject(() => AiGraphGenerator.ValidateCode(unreachable), "cannot be reached");
            string ambiguousPath = pathGraph.Replace(@"\Documents", @"\temp\Documents");
            Check(AiGraphGenerator.RepairGeneratedCode(ambiguousPath) == ambiguousPath,
                "local repair leaves ambiguous Windows path escapes for the provider");
            var diagnostics = AiGraphDiagnostics.Create(Path.GetDirectoryName(path)!, FakeOpenRouterKey);
            try
            {
                Check(Path.GetDirectoryName(diagnostics.FilePath) == Path.GetDirectoryName(path) &&
                    Path.GetFileName(diagnostics.FilePath).StartsWith("kliker-ai-") && File.Exists(diagnostics.FilePath),
                    "diagnostics automatically creates a uniquely named file in the supplied directory");
            }
            finally { File.Delete(diagnostics.FilePath); }
            store.Save(connection);
            var openRouter = new AiGraphConnection(AiGraphSettings.OpenRouter, AiGraphSettings.NemotronModel, FakeOpenRouterKey);
            var fence = new string((char)96, 3);
            string recoverable = fence + "text\n" + pathGraph + "\nend\n" + fence;
            using (var handler = new OpenRouterHandler(firstReply: recoverable))
            using (var client = new HttpClient(handler))
            {
                var result = GraphCodeCodec.Parse(Generate(openRouter, client));
                Check(handler.Sends == 1 && result[1].Value("Default") == @"%USERPROFILE%\Documents",
                    "the full generation flow fixes unambiguous representation errors before returning a validated graph");
            }
            string needsModel = pathGraph.Replace("link \"Далее\" -> b3", "link \"Далее\" -> none");
            using (var handler = new OpenRouterHandler(firstReply: needsModel))
            using (var client = new HttpClient(handler))
            {
                Check(Generate(openRouter, client) == AiGraphGenerator.Example && handler.Sends == 2,
                    "a remaining graph error goes back to the model after the local repair");
            }
            const string inventedPowerShell = """
                # Kliker Blocks GRAPH 1
                block b1 Start 40 80
                  link "Далее" -> b2
                end
                block b2 InputDialog 580 80
                  Message = "Enter the output path"
                  DelaySeconds = "0"
                  Result = "report_path"
                  link "Далее" -> b3
                end
                block b3 PowerShell 1120 80
                  Path = "powershell.exe"
                end
                """;
            using (var handler = new OpenRouterHandler(firstReply: inventedPowerShell, expectedFeedback: "PowerShell is not a block kind",
                expectedDraft: """value "Message" = "Enter the output path" """.TrimEnd()))
            using (var client = new HttpClient(handler))
                Check(Generate(openRouter, client) == AiGraphGenerator.Example && handler.Sends == 2,
                    "the mixed-format draft is normalized and the invented block gets a catalog-specific correction");
            const string malformedCommand = """
                # Kliker Blocks GRAPH 1
                block b1 Start 40 80
                  link "Далее" -> b2
                end
                block b2 RunFile 580 80
                  value "Path" = "C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe"
                  value "Arguments" = "-NoProfile -Command Write-Output 'Ready'
                end
                """;
            using (var handler = new OpenRouterHandler(firstReply: malformedCommand,
                expectedFeedback: "The RunFile Arguments value is not a complete quoted JSON string", expectedDraft: null))
            using (var client = new HttpClient(handler))
                Check(Generate(openRouter, client) == AiGraphGenerator.Example && handler.Sends == 2,
                    "a malformed command is sent back with a concrete quoting example");
            store.Save(openRouter);
            Check(store.Load() == connection && new AiGraphSettings(path).Load(AiGraphSettings.OpenRouter) == openRouter &&
                !File.ReadAllText(store.PathFor(AiGraphSettings.OpenRouter)).Contains(FakeOpenRouterKey, StringComparison.Ordinal),
                "the two provider keys are separate, encrypted and survive reopening settings");
            using (var form = new AiGraphForm(store))
            {
                var layout = form.Controls.OfType<TableLayoutPanel>().Single();
                var models = layout.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<ComboBox>().ToArray();
                Check(models.Length == 2 && models.All(box => box.SelectedIndex == 0) &&
                    models.Any(box => box.Items.Count == 2), "both model selectors support None");
            }
            using (var handler = new OpenRouterHandler())
            using (var client = new HttpClient(handler))
            {
                AiGraphGenerator.CheckConnectionAsync(openRouter, CancellationToken.None, client).GetAwaiter().GetResult();
                var progress = new InlineProgress();
                Check(AiGraphGenerator.GenerateAsync(openRouter, Description, CancellationToken.None, client, progress: progress)
                    .GetAwaiter().GetResult() == AiGraphGenerator.Example && handler.Sends == 2 && progress.Stages.SequenceEqual([AiGraphGenerator.Stage.Waiting, AiGraphGenerator.Stage.Receiving]),
                    "OpenRouter key check and Nemotron generation use the expected API contracts");
                Reject(() => Generate(openRouter with { ApiKey = FakeKey }, client), "does not match");
                Reject(() => Generate(connection with { ApiKey = FakeOpenRouterKey }, client), "does not match");
                Reject(() => Generate(openRouter, client, AiGraphGenerator.SystemPrompt + "\nchanged"), "integrity");
                Check(handler.Sends == 2, "cross-provider keys and modified prompts are rejected before sending");
            }
            using (var interrupted = new HttpClient(new OpenRouterHandler(streamEnding: "")))
                Reject(() => Generate(openRouter, interrupted), "stream ended before the graph was complete");
            using (var providerTimeout = new HttpClient(new OpenRouterHandler(streamEnding: "data: {\"error\":{\"code\":504}}\n\n")))
                Reject(() => Generate(openRouter, providerTimeout), "model timeout (HTTP 504)");
            using (var limitHandler = new OpenRouterHandler(truncateAttempts: 1))
            using (var client = new HttpClient(limitHandler))
                Check(Generate(openRouter, client) == AiGraphGenerator.Example && limitHandler.Budgets.SequenceEqual([16_384, 65_536]),
                    "OpenRouter retries a truncated generation once with the model's full output budget");
            using (var invalidHandler = new OpenRouterHandler(invalidAttempts: 3))
            using (var client = new HttpClient(invalidHandler))
            {
                var delays = new List<TimeSpan>();
                string logPath = path + ".jsonl";
                var corrected = AiGraphGenerator.GenerateAsync(openRouter, Description, CancellationToken.None, client,
                    correctionCount: 3, correctionDelaySeconds: 180, waitForCorrection: (delay, _) =>
                    {
                        delays.Add(delay);
                        Check(invalidHandler.Sends == delays.Count, "waits before sending each correction");
                        return Task.CompletedTask;
                    }, diagnostics: new AiGraphDiagnostics(logPath, FakeOpenRouterKey)).GetAwaiter().GetResult();
                Check(corrected == AiGraphGenerator.Example && invalidHandler.Sends == 4 &&
                    delays.SequenceEqual(Enumerable.Repeat(TimeSpan.FromSeconds(180), 3)),
                    "several invalid replies trigger the configured number of delayed Nemotron corrections");
                var logLines = File.ReadAllLines(logPath);
                Check(logLines.Length == 12 && logLines.Any(line => line.Contains("bad declaration")) &&
                    logLines.Any(line => line.Contains("Rewrite the malformed statement")) &&
                    logLines.All(line => !line.Contains(FakeOpenRouterKey) && !line.Contains("Authorization")),
                    "the opt-in diagnostics include requests, previous replies, and validation, with no authorization data");
            }
            using (var invalidHandler = new OpenRouterHandler(invalidAttempts: 2))
            using (var client = new HttpClient(invalidHandler))
            {
                Reject(() => Generate(openRouter, client), "invalid after 1 correction");
                Check(invalidHandler.Sends == 2, "the initial request is separate from the correction limit");
            }
            using (var invalidHandler = new OpenRouterHandler(invalidAttempts: 1))
            using (var cancellation = new CancellationTokenSource())
            using (var client = new HttpClient(invalidHandler))
            {
                var pending = AiGraphGenerator.GenerateAsync(openRouter, Description, cancellation.Token, client);
                cancellation.Cancel();
                try { pending.GetAwaiter().GetResult(); throw new InvalidOperationException("Correction wait failed to cancel"); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
                Check(invalidHandler.Sends == 1, "cancellation prevents the next correction from being sent");
            }
            using (var handler = new TestHandler(HttpStatusCode.OK, Response(AiGraphGenerator.Example), invalidFirst: true))
            using (var client = new HttpClient(handler))
                Check(Generate(connection, client) == AiGraphGenerator.Example && handler.Sends == 2,
                    "Groq corrects an unknown block field and keeps its request within the byte budget");
            using (var doubleLimit = new OpenRouterHandler(truncateAttempts: 2))
            using (var client = new HttpClient(doubleLimit))
            {
                Reject(() => Generate(openRouter, client), "output limit");
                Check(doubleLimit.Sends == 2, "OpenRouter stops retrying after exhausting the model's output limit");
            }
            using (var cancellation = new CancellationTokenSource())
            using (var client = new HttpClient(new OpenRouterHandler(waitForCancellation: true)))
            {
                var pending = AiGraphGenerator.GenerateAsync(openRouter, Description, cancellation.Token, client);
                Check(!pending.IsCompleted, "the generation remains pending while the provider has yet to reply");
                cancellation.Cancel();
                try { pending.GetAwaiter().GetResult(); throw new InvalidOperationException("Generation failed to cancel"); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            }
            using (var settings = new AiGraphSettingsForm(store))
            {
                var controls = settings.Controls.OfType<TableLayoutPanel>().Single().Controls;
                var provider = controls.OfType<ComboBox>().Single();
                var model = controls.OfType<TextBox>().Single(input => input.Text == AiGraphSettings.NemotronModel);
                Check(provider.Items.Count == 1 && (string?)provider.SelectedItem == AiGraphSettings.OpenRouter &&
                    model.ReadOnly && !controls.OfType<TextBox>().Single(input => input.UseSystemPasswordChar).Text.Any(),
                    "OpenRouter settings pin the free model and never display the saved key");
            }
            store.Clear(AiGraphSettings.OpenRouter);
            Check(store.Load(AiGraphSettings.OpenRouter) is null && store.Load() == connection, "deleting OpenRouter settings preserves Groq");
            Check(new AiGraphSettings(path).Load() == connection && !File.ReadAllText(path).Contains(FakeKey, StringComparison.Ordinal),
                "a new session can read previously encrypted AI settings");
            var originalSettings = File.ReadAllBytes(path);
            using (var handler = new TestHandler(HttpStatusCode.OK, Response(AiGraphGenerator.Example), simulateFailedAttempts: true))
            using (var client = new HttpClient(handler))
            {
                Reject(() => Generate(store.Load()!, client), "(DNS)");
                Reject(() => Generate(store.Load()!, client), "(HTTP 403)");
                Check(Generate(new AiGraphSettings(path).Load()!, client) == AiGraphGenerator.Example && handler.Sends == 3,
                    "each attempt reuses the saved key after a network failure and access denial, including after reopening settings");
                Check(File.ReadAllBytes(path).SequenceEqual(originalSettings), "request failures never rewrite the encrypted settings");
            }
            store.Save(openRouter);
            using (var settings = new AiGraphSettingsForm(store))
            {
                var buttons = settings.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<FlowLayoutPanel>().Single();
                settings.PerformLayout();
                var check = buttons.Controls.OfType<Button>().Single(button => button.Text == "Check connection");
                Check(check.Enabled && check.Right <= buttons.ClientSize.Width, "saved-key check is available in the settings dialog");
            }
            using (var client = new HttpClient(new ModelsHandler(AiGraphSettings.DefaultModel)))
                AiGraphGenerator.CheckConnectionAsync(connection, CancellationToken.None, client).GetAwaiter().GetResult();
            using (var client = new HttpClient(new ModelsHandler("different-model")))
                Reject(() => AiGraphGenerator.CheckConnectionAsync(connection, CancellationToken.None, client).GetAwaiter().GetResult(),
                    "selected model is missing");
            var updated = connection with { Model = "openai/gpt-oss-20b" };
            store.Save(updated);
            Check(store.Load() == updated, "changing the model preserves the selected key");
            store.Clear();
            Check(!File.Exists(path) && store.Load() is null, "removing settings deletes the local key");
            File.WriteAllText(path, "{}");
            Reject(() => store.Load(), "Could not read the Groq key");

            var journal = new List<string>();
            var reportPrompt = AiGraphGenerator.PreviewSystemPrompt(AiGraphSettings.DefaultModel, "Составь отчёт об автозапуске Windows");
            Check(reportPrompt.Contains(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", StringComparison.Ordinal) &&
                reportPrompt.Contains("does not search the Windows PATH", StringComparison.Ordinal),
                "the compact prompt retains the RunFile path rule for a Windows inventory request");
            var example = new ProjectModel { Nodes = GraphCodeCodec.Parse(AiGraphGenerator.Example), VariableNamesAsciiOnly = true };
            new Runner(example, journal.Add, (_, _) => { }).RunAsync(CancellationToken.None).GetAwaiter().GetResult();
            Check(journal.Contains("Done"), "the example returned by the test provider runs in the normal scenario runner");

            Reject(() => AiGraphGenerator.ValidateCode(AiGraphGenerator.Example.Replace("Milliseconds", "Duration")), "valid graph code");
            Reject(() => AiGraphGenerator.ValidateCode(AiGraphGenerator.Example.Replace("Далее", "Next")), "valid graph code");
            Reject(() => AiGraphGenerator.ValidateCode(AiGraphGenerator.Example.Replace("Log 1120", "Stop 1120")), "valid graph code");
            var crowded = AiGraphGenerator.Example + "\nblock b4 Stop 40 80\nend\nblock b5 Stop 40 80\nend\nblock b6 Stop 40 80\nend";
            var placed = GraphCodeCodec.Parse(AiGraphGenerator.ValidateCode(crowded));
            Check(placed[4].X == 2200 && placed[4].Y == 80 && placed[5].X == 40 && placed[5].Y == 620,
                "AI output is laid out in rows of five even if the model gave duplicate coordinates");
            Reject(() => AiGraphGenerator.ValidateCode("```\n" + AiGraphGenerator.Example), "valid graph code");
            Reject(() => AiGraphGenerator.ValidateCode("""
                # Kliker Blocks GRAPH 1
                block b1 Start 40 80
                  link "Далее" -> b2
                end
                block b2 IfAnd 300 80
                end
                """), "valid graph code");
            using var unauthorized = new HttpClient(new TestHandler(HttpStatusCode.Unauthorized, FakeKey));
            Reject(() => Generate(connection, unauthorized), "saved API key (HTTP 401)");
            using var blocked = new HttpClient(new TestHandler(HttpStatusCode.Forbidden,
                JsonSerializer.Serialize(new { error = new { code = "model_permission_blocked_project", message = FakeKey } })));
            Reject(() => Generate(connection, blocked), "organization or project blocks this model (HTTP 403)");
            using var cutoff = new HttpClient(new TestHandler(HttpStatusCode.OK, Response(AiGraphGenerator.Example, "length")));
            Reject(() => Generate(connection, cutoff), "output limit");
            using var oversized = new HttpClient(new TestHandler(HttpStatusCode.RequestEntityTooLarge, FakeKey));
            Reject(() => Generate(connection, oversized), "request size (HTTP 413)");
            const string brightness = "создай мне граф который откроет окно для регулировки яркости монитора";
            using var brightnessClient = new HttpClient(new TestHandler(HttpStatusCode.OK, Response(AiGraphGenerator.Example), description: brightness));
            Check(Generate(connection, brightnessClient, description: brightness) == AiGraphGenerator.Example &&
                AiGraphGenerator.PreviewSystemPrompt(connection.Model, brightness).Contains("\n\nRunFile |", StringComparison.Ordinal),
                "the request about brightness includes the file launcher reference");
            using var excerptView = AiGraphForm.CreateSystemPromptView(AiGraphGenerator.PreviewSystemPrompt(connection.Model, brightness));
            var preview = excerptView.Controls.OfType<TextBox>().Single();
            var toggle = excerptView.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<CheckBox>().Single();
            Check(preview.ReadOnly && preview.Text.Contains("RunFile |") && preview.Text.Length < AiGraphGenerator.SystemPrompt.Length,
                "the viewer starts with the read-only request excerpt");
            toggle.Checked = true;
            Check(preview.Text.ReplaceLineEndings("\n") == AiGraphGenerator.SystemPrompt, "the viewer can show the full protected reference");
            using var tooLong = new HttpClient(new TestHandler(HttpStatusCode.OK, Response(AiGraphGenerator.Example)));
            Reject(() => Generate(connection, tooLong, description: new string('я', 1001)), "2,000-byte limit");
            Check(AiGraphGenerator.DescriptionByteCount(new string('a', 2000)) == 2000 &&
                AiGraphGenerator.DescriptionByteCount(new string('я', 1000)) == 2000 &&
                AiGraphGenerator.DescriptionByteCount("a\"b") == 4,
                "the counter measures UTF-8 bytes and JSON escaping");
            var limitDescription = new string('я', 1000);
            using var atLimit = new HttpClient(new TestHandler(HttpStatusCode.OK, Response(AiGraphGenerator.Example), description: limitDescription));
            Check(Generate(connection, atLimit, description: limitDescription) == AiGraphGenerator.Example,
                "an exactly 2,000-byte Cyrillic description is accepted");
            using var echoed = new HttpClient(new TestHandler(HttpStatusCode.OK, Response(AiGraphGenerator.Example + "\n# " + FakeKey)));
            Reject(() => Generate(connection, echoed), "valid graph code");
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".jsonl");
            File.Delete(store.PathFor(AiGraphSettings.OpenRouter));
            UiLanguage.Configure("ru");
        }
        Console.WriteLine("AI graph tests passed (RU/EN, protected settings, HTTP contract, prompt integrity and graph validation).");
    }

    private static string Generate(AiGraphConnection connection, HttpClient client, string? prompt = null, string description = Description) =>
        AiGraphGenerator.GenerateAsync(connection, description, CancellationToken.None, client, prompt,
            waitForCorrection: (_, _) => Task.CompletedTask).GetAwaiter().GetResult();

    private static string Response(string code, string finishReason = "stop") =>
        JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = finishReason, message = new { content = code } } } });

    private static void Reject(Action test, string message)
    {
        try { test(); }
        catch (AiGraphException error)
        {
            Check(error.Message.Contains(message, StringComparison.Ordinal) && !error.Message.Contains(FakeKey, StringComparison.Ordinal) &&
                !error.Message.Contains(FakeOpenRouterKey, StringComparison.Ordinal),
                "expected a safe, localized AI error: " + message);
            return;
        }
        throw new InvalidOperationException("AI smoke test expected rejection: " + message);
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("AI smoke test: " + name);
    }

    private sealed class TestHandler(HttpStatusCode status, string response, bool simulateFailedAttempts = false,
        string description = Description, bool invalidFirst = false) : HttpMessageHandler
    {
        public int Sends { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sends++;
            Check(request.Method == HttpMethod.Post && request.RequestUri?.AbsoluteUri == "https://api.groq.com/openai/v1/chat/completions",
                "fixed official HTTPS endpoint without credentials in its URL");
            Check(request.Headers.Authorization?.Scheme == "Bearer" && request.Headers.Authorization.Parameter == FakeKey, "key in the authorization header");
            var body = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            int bytes = System.Text.Encoding.UTF8.GetByteCount(body);
            Check(request.Content.Headers.ContentLength == bytes && bytes <= 13_000 &&
                (invalidFirst && Sends > 1 || bytes - AiGraphGenerator.DescriptionByteCount(description) <= 11_000),
                "the serialized generation request stays within the byte budget and has a content length");
            using var json = JsonDocument.Parse(body);
            Check(json.RootElement.GetProperty("max_completion_tokens").GetInt32() == 2048, "the completion budget leaves room for the input");
            var messages = json.RootElement.GetProperty("messages");
            bool correction = invalidFirst && Sends > 1;
            Check(messages.GetArrayLength() == (correction ? 4 : 2) &&
                messages[0].GetProperty("role").GetString() == "system" &&
                (correction || messages[0].GetProperty("content").GetString() == AiGraphGenerator.PreviewSystemPrompt(AiGraphSettings.DefaultModel, description)) &&
                messages[1].GetProperty("role").GetString() == "user" &&
                messages[1].GetProperty("content").GetString() == description &&
                !body.Contains(FakeKey, StringComparison.Ordinal), "only the verified prompt and user's description are sent as messages");
            if (correction)
                Check(messages[2].GetProperty("content").GetString()!.Contains("InvalidDelay") &&
                    messages[3].GetProperty("content").GetString()!.Contains("Line 5: Expected valid graph code. A value field is unknown for Wait"),
                    "Groq receives the rejected code and the location of the invalid block field");
            if (invalidFirst && Sends == 1)
                return new HttpResponseMessage(status) { Content = new StringContent(Response(AiGraphGenerator.Example.Replace("Milliseconds", "InvalidDelay"))) };
            if (simulateFailedAttempts && Sends == 1) throw new HttpRequestException(HttpRequestError.NameResolutionError, "Simulated DNS failure");
            if (simulateFailedAttempts && Sends == 2)
                return new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("<html>Denied</html>") };
            return new HttpResponseMessage(status) { Content = new StringContent(response) };
        }
    }

    private sealed class InlineProgress : IProgress<AiGraphGenerator.GenerationProgress>
    {
        public List<AiGraphGenerator.Stage> Stages { get; } = [];
        public void Report(AiGraphGenerator.GenerationProgress value) => Stages.Add(value.Stage);
    }

    private sealed class OpenRouterHandler(string streamEnding = "data: {\"choices\":[{\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n",
        int truncateAttempts = 0, bool waitForCancellation = false, int invalidAttempts = 0, string? firstReply = null,
        string expectedFeedback = "cannot be reached", string? expectedDraft = @"%USERPROFILE%\\Documents") : HttpMessageHandler
    {
        public int Sends { get; private set; }
        public List<int> Budgets { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sends++;
            Check(request.Headers.Authorization?.Scheme == "Bearer" && request.Headers.Authorization.Parameter == FakeOpenRouterKey,
                "only the OpenRouter key is used for OpenRouter");
            if (request.Method == HttpMethod.Get)
            {
                Check(request.RequestUri?.AbsoluteUri == "https://openrouter.ai/api/v1/key" && request.Content is null,
                    "checking the OpenRouter key does not submit a prompt");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"data\":{}}") };
            }
            Check(request.Method == HttpMethod.Post && request.RequestUri?.AbsoluteUri == "https://openrouter.ai/api/v1/chat/completions",
                "Nemotron uses the official OpenRouter chat API");
            var body = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var json = JsonDocument.Parse(body);
            Budgets.Add(json.RootElement.GetProperty("max_completion_tokens").GetInt32());
            var messages = json.RootElement.GetProperty("messages");
            Check(!body.Contains(FakeOpenRouterKey) && !body.Contains(FakeKey) &&
                json.RootElement.GetProperty("model").GetString() == AiGraphSettings.NemotronModel &&
                json.RootElement.GetProperty("stream").GetBoolean() &&
                !json.RootElement.GetProperty("reasoning").GetProperty("enabled").GetBoolean() &&
                (Budgets[^1] == 16_384 || Budgets[^1] == 65_536) &&
                messages[0].GetProperty("role").GetString() == "system" &&
                messages[0].GetProperty("content").GetString() == AiGraphGenerator.CurrentPrompt(null, Description, AiGraphSettings.NemotronModel, false) &&
                messages[1].GetProperty("role").GetString() == "user" && messages[1].GetProperty("content").GetString() == Description,
                "Nemotron receives the verified full reference and the description with the pinned free model ID");
            Check(request.Headers.Accept.Any(header => header.MediaType == "text/event-stream"), "requests an SSE response");
            if (waitForCancellation) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            if (Budgets.Count <= truncateAttempts)
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("data: {\"choices\":[{\"finish_reason\":\"length\"}]}\n\ndata: [DONE]\n\n",
                        System.Text.Encoding.UTF8, "text/event-stream")
                };
            if (Budgets.Count > 1 && invalidAttempts > 0)
                Check(messages.GetArrayLength() == 2 * Budgets.Count && messages[2].GetProperty("role").GetString() == "assistant" &&
                    messages[2].GetProperty("content").GetString()!.Contains(Budgets.Count == 2 ? "bad declaration" : "Identical draft") &&
                    messages[3].GetProperty("content").GetString()!.Contains("Line 5: Expected a block declaration") &&
                    (Budgets.Count < 3 || messages[5].GetProperty("content").GetString()!.Contains("already occurred")) &&
                    (Budgets.Count < 4 || messages[7].GetProperty("content").GetString()!.Contains("Line 6: Malformed value statement")),
                    "each correction keeps all previous replies and distinct validation results");
            if (Budgets.Count == 2 && firstReply is not null)
            {
                var originalAnswer = messages[2].GetProperty("content").GetString();
                var feedback = messages[3].GetProperty("content").GetString() ?? "";
                Check(originalAnswer == firstReply.ReplaceLineEndings("\n").Trim() && feedback.Contains(expectedFeedback) &&
                    (expectedDraft is null || feedback.Contains(expectedDraft)),
                    "the model sees the original answer, the locally repaired draft, and the remaining problem");
            }
            var code = Budgets.Count == 1 && firstReply is not null ? firstReply :
                Budgets.Count > invalidAttempts ? AiGraphGenerator.Example :
                Budgets.Count == 3 ? AiGraphGenerator.Example.Replace("value \"Milliseconds\" = \"500\"", "value Milliseconds = 500") :
                AiGraphGenerator.Example.Replace("block b2 Wait 580 80", "bad declaration");
            var head = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = code[..24] } } } });
            var tail = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { content = code[24..] } } } });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($": OPENROUTER PROCESSING\n\ndata: {head}\n\n: heartbeat\n\ndata: {tail}\n\n{streamEnding}",
                    System.Text.Encoding.UTF8, "text/event-stream")
            };
        }
    }

    private sealed class ModelsHandler(string modelId, bool networkDenied = false) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Check(request.Method == HttpMethod.Get && request.RequestUri?.AbsoluteUri == "https://api.groq.com/openai/v1/models" &&
                request.Headers.Authorization?.Parameter == FakeKey && request.Content is null,
                "the connection check uses the saved key and sends no graph or prompt");
            if (networkDenied)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent("""{"error":{"message":"Access denied. Please check your network settings."}}""")
                });
            var body = JsonSerializer.Serialize(new { data = new[] { new { id = modelId } } });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}

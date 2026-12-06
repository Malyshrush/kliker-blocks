using System.Net;
using System.Text.Json;

namespace KlikerBlocks;

internal static class AiGraphSmoke
{
    private const string FakeKey = "fake-local-test-key";
    private const string FakeOpenRouterKey = "sk-or-v1-local-test-fixture";
    private const string Description = "Wait half a second and write Done to the journal.";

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
                Check(displayed.ReadOnly && displayed.Text.ReplaceLineEndings("\n") == prompt,
                    "the prompt viewer is read-only and shows the exact system prompt");
                Check(view.Text == (language == "ru" ? "Системный промпт — только чтение" : "System prompt — read-only"),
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
                var models = layout.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<ComboBox>().Single();
                var notice = layout.Controls.OfType<Label>().Single(label => label.Text.Contains("OpenRouter receives"));
                Check(models.Items.Count == 1 && models.SelectedItem?.ToString()?.Contains("Nemotron") == true &&
                    notice.Text.Contains("attempt history"), "the generator only offers Nemotron and explains the correction history");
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
                messages[0].GetProperty("content").GetString() == AiGraphGenerator.SystemPrompt &&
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
                Check(messages[2].GetProperty("content").GetString() == firstReply &&
                    messages[3].GetProperty("content").GetString() is { } feedback &&
                    feedback.Contains(expectedFeedback) && (expectedDraft is null || feedback.Contains(expectedDraft)),
                    "the model sees the original answer, the locally repaired draft, and the remaining problem");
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

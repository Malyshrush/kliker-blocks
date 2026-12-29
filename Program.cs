namespace KlikerBlocks;

internal static class Program
{
    internal static string? ProjectPathFromArguments(string[] args) =>
        args.Length == 1 && !args[0].StartsWith("--", StringComparison.Ordinal) &&
        Path.GetExtension(args[0]).Equals(".klb", StringComparison.OrdinalIgnoreCase) ? args[0] : null;

    internal static string? NotePathFromArguments(string[] args) =>
        args.Length == 1 && Path.GetExtension(args[0]).Equals(".klnote", StringComparison.OrdinalIgnoreCase) ? args[0] : null;

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.SequenceEqual(new[] { "--export-ai-system-prompt" }))
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.Write(AiGraphGenerator.SystemPrompt);
            return;
        }
        if (args.SequenceEqual(new[] { "--graph-file-smoke" }))
        {
            ApplicationConfiguration.Initialize();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            try { MainWindowLayoutSmoke.GraphFiles(); }
            catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
            return;
        }
        if (args.SequenceEqual(new[] { "--ai-window-smoke" }))
        {
            ApplicationConfiguration.Initialize();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            try { AiGraphSmoke.TestModelWindow(); }
            catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
            return;
        }
        if (args.Length is 1 or 2 && args[0] == "--local-ai-smoke")
        {
            UiLanguage.Configure("ru");
            try
            {
                AiGraphSmoke.TestPaths();
                AiGraphSmoke.TestLinks().GetAwaiter().GetResult();
                AiGraphSmoke.TestWindowReadiness();
                AiGraphSmoke.TestRoutes().GetAwaiter().GetResult();
                if (args.Length == 2)
                {
                    using var cancel = new CancellationTokenSource(TimeSpan.FromMinutes(3));
                    var (installed, _) = AiGraphGenerator.DiscoverModels(cancel.Token).GetAwaiter().GetResult();
                    foreach (var model in installed) Console.WriteLine(model);
                    AiGraphGenerator.PreloadAsync(args[1], cancel.Token).GetAwaiter().GetResult();
                    Console.WriteLine("Preload passed.");
                    var result = AiGraphGenerator.GeneratePreferredAsync(args[1], null,
                        "Подожди 500 миллисекунд и запиши в журнал Done.", null, cancel.Token, _ => { }).GetAwaiter().GetResult();
                    Console.WriteLine($"Validated graph from {result.Provider}, {result.Code.Length} characters.");
                }
            }
            catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
            return;
        }
        if (args.Contains("--capture-window-smoke"))
        {
            ApplicationConfiguration.Initialize();
            UiLanguage.Configure("ru");
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            try { ScreenshotEditorSmoke.RunWindowCapture(); }
            catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
            return;
        }
        if (args.Contains("--journal-ui-smoke"))
        {
            SelfTest.RunJournalUiSmoke();
            return;
        }
        if (args.Contains("--skynotes-smoke"))
        {
            SelfTest.RunSkyNotesSmoke();
            return;
        }
        if (args.Contains("--logic-example-smoke"))
        {
            SelfTest.RunLogicExampleSmoke();
            return;
        }
        if (args.Contains("--telegram-smoke"))
        {
            SelfTest.RunTelegramSmoke();
            return;
        }
        if (args.Length == 2 && args[0] == "--check-widget-examples")
        {
            SelfTest.CheckWidgetExamples(args[1]);
            return;
        }
        if (args.Contains("--self-test"))
        {
            SelfTest.Run();
            return;
        }
        if (args.Contains("--scheduler-smoke"))
        {
            UiLanguage.Configure("en");
            var scenario = Path.Combine(Path.GetTempPath(), "KlikerBlocks-schedule-smoke-" + Guid.NewGuid().ToString("N") + ".klb");
            File.WriteAllText(scenario, System.Text.Json.JsonSerializer.Serialize(ProjectModel.CreateSample()));
            var schedule = new ScenarioSchedule { ProjectPath = scenario,
                StartLocal = DateTime.Now.AddDays(1), Repeat = "Once" };
            try
            {
                ScenarioScheduling.Register(schedule, Application.ExecutablePath);
                Console.WriteLine("Scheduled task registered: " + ScenarioScheduling.TaskName(schedule.Id));
            }
            finally
            {
                try { ScenarioScheduling.Delete(schedule.Id); }
                finally { File.Delete(scenario); }
            }
            Console.WriteLine("Scheduled task removed.");
            return;
        }
        if (args.Contains("--help-preview"))
        {
            ApplicationConfiguration.Initialize();
            UiLanguage.Configure("ru");
            Application.Run(new HelpForm("ChoiceDialog"));
            return;
        }
        if (args.Contains("--automation-preview"))
        {
            ApplicationConfiguration.Initialize();
            UiLanguage.Configure("ru");
            Application.Run(new ScenarioAutomationForm(new AppSettings()));
            return;
        }
        if (args.Contains("--support-preview"))
        {
            ApplicationConfiguration.Initialize();
            UiLanguage.Configure("ru");
            Application.Run(new SupportForm());
            return;
        }
        if (args.Contains("--note-preview"))
        {
            ApplicationConfiguration.Initialize();
            UiLanguage.Configure("ru");
            var sampleImage = Path.Combine(Environment.CurrentDirectory, "screenshots", "editor-ru.png");
            using var note = new ScreenNoteForm("Тестовый текст заметки", File.Exists(sampleImage) ? sampleImage : "");
            note.NoteId = "preview"; note.RefreshTitle();
            Application.Run(note);
            return;
        }
        if (args.Contains("--language-preview") || args.Contains("--ui-preview"))
        {
            NativeMouse.EnableDpiAwareness();
            ApplicationConfiguration.Initialize();
            UiLanguage.Configure("ru");
            if (args.Contains("--language-preview")) Application.Run(new FirstRunLanguageForm());
            else Application.Run(new MainForm(uiPreview: true));
            return;
        }
        if (args.Contains("--beep-smoke"))
        {
            AudioTools.Beep(523, 30);
            Console.WriteLine("System beep smoke passed.");
            return;
        }
        if (args.Contains("--showcase-color-smoke"))
        {
            ShowcaseColorSmoke.Run();
            return;
        }
        if (args.Contains("--showcase-paint-retry-smoke"))
        {
            ShowcasePaintRetrySmoke.Run();
            return;
        }
        if (args.Contains("--showcase-notepad-smoke"))
        {
            ShowcaseNotepadSmoke.Run();
            return;
        }
        if (args.Contains("--showcase-notepad-existing-smoke"))
        {
            ShowcaseNotepadSmoke.Run(withExistingDocument: true);
            return;
        }
        if (args.Contains("--localization-audit"))
        {
            SelfTest.AuditLocalization();
            return;
        }
        if (args.Length == 2 && args[0] == "--export-help-en")
        {
            var titles = new[] { "Общие сведения", "Панель, пауза и трей", "Запуск и остановка",
                "Автозапуск, расписание и обновления", "Выделение тонких связей",
                "Демонстрация Что я умею", "Окна и точность демонстрации", "Визуальные блоки и связи",
                "Текстовый код Kliker Blocks", "Переменные и массивы", "Журнал и запись в файл",
                "Снимки и образы", "Запись макросов", "Слежение за курсором",
                "SkyNotes — прозрачные заметки",
                "Индикатор сценария", "Профили и назначения мыши", "Перевод текста и языковые модели",
                "Установка модели Argos", "Возможности компьютера и голоса", "Коды клавиш VK (1–255)" };
            var export = new
            {
                overview = EnglishHelp.Overview,
                sections = titles.Where(title => EnglishHelp.Section(title) is not null)
                    .ToDictionary(title => title, title => EnglishHelp.Section(title)!),
                blocks = BlockCatalog.All.ToDictionary(spec => spec.Kind,
                    spec => EnglishHelp.Block(spec.Kind) ?? "")
            };
            File.WriteAllText(args[1], System.Text.Json.JsonSerializer.Serialize(export));
            return;
        }
        if (args.Length == 3 && args[0] == "--export-site-catalog")
        {
            var language = args[1];
            if (language is not ("ru" or "en")) throw new ArgumentException("Catalog locale must be ru or en.");
            UiLanguage.Configure(language);
            var catalog = BlockCatalog.All.Select(spec =>
            {
                var example = BlockExampleCatalog.For(spec.Kind);
                return new
                {
                    kind = spec.Kind,
                    category = UiLanguage.T(MainForm.CategoryFor(spec.Kind)),
                    title = UiLanguage.T(spec.Title),
                    hint = UiLanguage.T(spec.Hint),
                    help = language == "ru" ? AppHelp.For(spec.Kind) : EnglishHelp.Block(spec.Kind) ?? UiLanguage.T(spec.Hint),
                    note = language == "ru" ? example.NoteRu : example.NoteEn,
                    outputs = spec.Outputs.Select(UiLanguage.T).ToArray(),
                    fields = spec.Fields.Select(field => new { key = field.Key, label = UiLanguage.T(field.Label),
                        defaultValue = field.Default, options = field.Options?.Select(UiLanguage.T).ToArray() }).ToArray(),
                    code = example.Code
                };
            }).ToArray();
            File.WriteAllText(args[2], System.Text.Json.JsonSerializer.Serialize(catalog));
            return;
        }
        if (args.Contains("--speech-smoke"))
        {
            Console.WriteLine("Windows voices: " + string.Join(", ", WindowsSpeech.InstalledVoices()
                .Select(voice => voice.Name + " [" + voice.Language + "]")));
            var russianWave = WindowsSpeech.RenderModernWaveAsync("Привет мой друг",
                "", 0, 100, CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine("Russian wave bytes: " + russianWave.Length +
                ", header: " + Convert.ToHexString(russianWave.AsSpan(0, Math.Min(12, russianWave.Length))));
            WindowsSpeech.SpeakAsync("KLIKER speech test", "", 0, 0, CancellationToken.None)
                .GetAwaiter().GetResult();
            var longWave = WindowsSpeech.RenderModernWaveAsync(
                string.Concat(Enumerable.Repeat("KLIKER speech cancellation test. ", 12)),
                "", -5, 0, CancellationToken.None).GetAwaiter().GetResult();
            using var stop = new CancellationTokenSource();
            var longSpeech = WindowsSpeech.PlayWaveAsync(longWave, stop.Token);
            Thread.Sleep(200);
            stop.Cancel();
            try
            {
                longSpeech.GetAwaiter().GetResult();
                throw new InvalidOperationException("Speech cancellation did not stop playback.");
            }
            catch (OperationCanceledException) { }
            Console.WriteLine("Speech test passed (volume 0).");
            return;
        }
        if (args.Contains("--speech-audible-smoke"))
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            WindowsSpeech.SpeakAsync("Привет, это проверка KLIKER", "", 0, 100,
                CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine("Russian speech played for " + timer.ElapsedMilliseconds + " ms.");
            return;
        }

        NativeMouse.EnableDpiAwareness();
        ApplicationConfiguration.Initialize();
        Application.Idle += (_, _) => UiLanguage.ApplyToOpenForms();
        LanguageSession? session = null;
        var capabilitiesInitialized = false;
        var launchHandled = false;
        while (true)
        {
            var settings = AppSettings.Load();
            if (!settings.InitialLanguageChosen)
            {
                using var choice = new FirstRunLanguageForm();
                if (choice.ShowDialog() != DialogResult.OK || choice.SelectedLanguageCode is null) return;
                settings.UiLanguageCode = choice.SelectedLanguageCode;
                settings.InitialLanguageChosen = true;
                try { settings.Save(); }
                catch (Exception error)
                {
                    MessageBox.Show("Could not save the language choice / Не удалось сохранить выбор языка:\n" +
                        error.Message, choice.Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                continue; // Recreate the application UI from the saved language before showing any graph.
            }
            UiLanguage.Configure(settings.UiLanguageCode);
            var notePath = NotePathFromArguments(args);
            if (notePath is not null)
            {
                try { using var note = ScreenNoteForm.LoadFrom(notePath); Application.Run(note); }
                catch (Exception error)
                {
                    MessageBox.Show(error.Message, UiLanguage.Code == "ru" ? "Ошибка открытия заметки" : "Note open error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return;
            }
            var launch = launchHandled ? null : ScenarioScheduling.Resolve(args, settings);
            if (!launchHandled && args.Contains("--scheduled-run") && launch is null) return;
            if (!capabilitiesInitialized)
            {
                ComputerCapabilities.Initialize();
                capabilitiesInitialized = true;
            }
            var openPath = launchHandled ? null : ProjectPathFromArguments(args);
            using var form = new MainForm(session, launch: launch, openPath: openPath);
            Application.Run(form);
            launchHandled = true;
            session = form.PendingLanguageSession;
            if (session is null) break;
        }
    }
}

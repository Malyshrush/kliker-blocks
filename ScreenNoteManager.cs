namespace KlikerBlocks;

internal sealed record NoteRequest(string Action, string Id, string Path, string TextMode, string Text,
    string ImageMode, string ImagePath, int? X, int? Y, int? Width, int? Height,
    int? WindowOpacity = null, int? BackgroundOpacity = null, int? BorderOpacity = null,
    int? BorderWidth = null, string LayerMode = "Не менять", string OverlayMode = "Не менять",
    string ClickThrough = "Не менять", string PenColor = "", int? PenWidth = null,
    string TextColor = "", string FontFamily = "", int? FontSize = null,
    string ClearInk = "Нет", string MarkIcons = "Нет", int? EdgeTransparency = null,
    int? CornerTopLeft = null, int? CornerTopRight = null, int? CornerBottomRight = null,
    int? CornerBottomLeft = null,
    string BackgroundColor = "",
    string BorderColor = "",
    string TextVisible = "Не менять",
    string ImageVisible = "Не менять",
    string PreserveImageAspect = "Не менять",
    int? SplitPercent = null,
    int? ImageZoomPercent = null,
    int? ImageOffsetX = null,
    int? ImageOffsetY = null,
    string Bold = "Не менять",
    string Italic = "Не менять",
    string Underline = "Не менять",
    string Strikeout = "Не менять");

internal static class ScreenNoteManager
{
    private static readonly Dictionary<string, ScreenNoteForm> OpenNotes = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<ScreenNoteForm> OpenOrder = [];
    private static string L(string ru, string en) => UiLanguage.Code == "ru" ? ru : en;

    internal static bool IsFileOpen(string path, ScreenNoteForm? except = null)
    {
        var fullPath = Path.GetFullPath(path);
        return OpenNotes.Values.Any(note => note != except && !note.IsDisposed && note.SavedPath is not null &&
            string.Equals(Path.GetFullPath(note.SavedPath), fullPath, StringComparison.OrdinalIgnoreCase));
    }

    internal static string Show(ScreenNoteForm form, string id)
    {
        id = string.IsNullOrWhiteSpace(id) ? "note_" + Guid.NewGuid().ToString("N")[..8] : id.Trim();
        if (OpenNotes.ContainsKey(id)) { form.Dispose(); throw new InvalidOperationException(L("Заметка с таким идентификатором уже открыта.", "A note with that ID is already open.")); }
        if (form.SavedPath is not null && IsFileOpen(form.SavedPath)) { form.Dispose(); throw new InvalidOperationException(L("Этот файл заметки уже открыт.", "This note file is already open.")); }
        form.NoteId = id; form.RefreshTitle(); OpenNotes.Add(id, form); OpenOrder.Add(form);
        form.FormClosed += (_, _) => { OpenNotes.Remove(id); OpenOrder.Remove(form); };
        try { form.Show(); }
        catch { OpenNotes.Remove(id); form.Dispose(); throw; }
        return id;
    }

    internal static int CloseAllNotes()
    {
        var notes = OpenOrder.ToArray();
        var closed = 0;
        foreach (var note in notes)
        {
            if (note.IsDisposed) continue;
            if (note.AutoSaveAndClose()) closed++;
        }
        return closed;
    }

    internal static bool CloseLastOpenedNote()
    {
        var note = OpenOrder.LastOrDefault(item => !item.IsDisposed);
        return note is not null && note.AutoSaveAndClose();
    }

    private static void ApplyPresentation(ScreenNoteForm note, NoteRequest r)
    {
        note.ApplyAppearance(r.WindowOpacity, r.BackgroundOpacity, r.BorderOpacity, r.BorderWidth,
            r.BackgroundColor, r.BorderColor, r.LayerMode, r.ClickThrough, r.PenColor, r.PenWidth,
            r.EdgeTransparency, r.CornerTopLeft, r.CornerTopRight, r.CornerBottomRight, r.CornerBottomLeft);
        note.ApplySections(r);
    }

    internal static string Execute(NoteRequest request)
    {
        var id = request.Id.Trim();
        foreach (var flag in new[] { request.TextVisible, request.ImageVisible, request.PreserveImageAspect,
            request.Bold, request.Italic, request.Underline, request.Strikeout })
            if (flag is not ("Не менять" or "Да" or "Нет"))
                throw new ArgumentException(L("Проверьте переключатели SkyNotes.", "Check SkyNotes switches."));
        if (request.SplitPercent is < 10 or > 90 || request.ImageZoomPercent is < 10 or > 1000 ||
            request.ImageOffsetX is < -10000 or > 10000 || request.ImageOffsetY is < -10000 or > 10000)
            throw new ArgumentException(L("SkyNotes. Текст 10–90 %, масштаб 10–1000 %, смещения ±10000 px.",
                "SkyNotes. Text share 10–90%, zoom 10–1000%, offsets ±10000 px."));
        if (request.TextMode is not ("Не менять" or "Заменить" or "Добавить") ||
            request.ImageMode is not ("Не менять" or "Из файла" or "Убрать"))
            throw new ArgumentException(L("Неизвестное действие с содержимым заметки.", "Unknown note content action."));
        if (request.OverlayMode is not ("Не менять" or "Редактирование" or "Разметка"))
            throw new ArgumentException(L("Неизвестный режим заметки.", "Unknown note mode."));
        if (request.LayerMode is not ("Не менять" or NoteRenderer.FrontLayer or NoteRenderer.BehindLayer))
            throw new ArgumentException(L("Неизвестный слой заметки.", "Unknown note layer."));
        if (request.ClickThrough is not ("Не менять" or "Нет" or "Да"))
            throw new ArgumentException(L("Неизвестный режим сквозных щелчков.", "Unknown click-through mode."));
        if (request.ClearInk is not ("Нет" or "Да") || request.MarkIcons is not ("Нет" or "Да"))
            throw new ArgumentException(L("Неизвестное действие с рисунком заметки.", "Unknown note ink action."));
        if (request.Width is < 270 or > 3000 || request.Height is < 200 or > 3000)
            throw new ArgumentOutOfRangeException(nameof(request), L("Размер заметки: ширина 270–3000, высота 200–3000.", "Note size: width 270–3000, height 200–3000."));
        if (request.Action is "Изменить файл" or "Прочитать файл")
        {
            if (string.IsNullOrWhiteSpace(request.Path)) throw new ArgumentException(L("Укажите файл заметки.", "Specify a note file."));
            if (request.Action == "Изменить файл" && IsFileOpen(request.Path)) throw new InvalidOperationException(L("Файл уже открыт как заметка. Измените открытую заметку по её идентификатору.", "The file is already open as a note. Change the open note by its ID."));
            using var saved = ScreenNoteForm.LoadFrom(request.Path);
            if (request.Action == "Прочитать файл") return saved.GetNoteText();
            saved.SetContents(request.TextMode, request.Text, request.ImageMode, request.ImagePath,
                request.TextColor, request.FontFamily, request.FontSize, request);
            ApplyPresentation(saved, request);
            if (request.ClearInk == "Да") saved.ClearInk();
            saved.SaveTo(request.Path);
            return request.Path;
        }
        if (request.Action is "Создать" or "Открыть")
        {
            var note = request.Action == "Открыть" ? ScreenNoteForm.LoadFrom(request.Path) : new ScreenNoteForm();
            try
            {
                note.SetContents(request.TextMode, request.Text, request.ImageMode, request.ImagePath,
                    request.TextColor, request.FontFamily, request.FontSize, request);
                ApplyPresentation(note, request);
                if (request.ClearInk == "Да") note.ClearInk();
                note.SetPlacement(request.X, request.Y, request.Width, request.Height);
                var shownId = Show(note, id);
                if (request.MarkIcons == "Да") note.MarkDesktopIcons(announce: false);
                if (request.OverlayMode == "Разметка") note.EnterOverlay();
                return shownId;
            }
            catch { note.Dispose(); throw; }
        }
        if (!OpenNotes.TryGetValue(id, out var form) || form.IsDisposed)
            throw new InvalidOperationException(L("Открытая заметка с таким идентификатором не найдена: ", "No open note has this ID: ") + id);
        switch (request.Action)
        {
            case "Прочитать": return form.GetNoteText();
            case "Изменить":
                form.SetContents(request.TextMode, request.Text, request.ImageMode, request.ImagePath,
                    request.TextColor, request.FontFamily, request.FontSize, request);
                ApplyPresentation(form, request);
                if (request.ClearInk == "Да") form.ClearInk();
                form.SetPlacement(request.X, request.Y, request.Width, request.Height);
                if (request.MarkIcons == "Да") form.MarkDesktopIcons(announce: false);
                if (request.OverlayMode == "Редактирование") form.ExitOverlay();
                else if (request.OverlayMode == "Разметка")
                {
                    if (form.OverlayActive) form.RefreshPresentation();
                    else form.EnterOverlay();
                }
                else if (form.OverlayActive) form.RefreshPresentation();
                break;
            case "Сохранить":
                ApplyPresentation(form, request);
                if (request.ClearInk == "Да") form.ClearInk();
                if (request.MarkIcons == "Да") form.MarkDesktopIcons(announce: false);
                if (form.OverlayActive) form.RefreshPresentation();
                var path = string.IsNullOrWhiteSpace(request.Path) ? form.SavedPath : request.Path;
                if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException(L("Укажите путь сохранения заметки.", "Specify a note save path."));
                form.SaveTo(path);
                break;
            case "Свернуть": form.MinimizeNote(); break;
            case "Развернуть": form.RestoreNote(); break;
            case "Закрыть": form.CloseNote(); break;
            default: throw new ArgumentException(L("Неизвестное действие заметки.", "Unknown note action."));
        }
        return id;
    }
}

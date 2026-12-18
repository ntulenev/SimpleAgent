using System.Collections.Immutable;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using SimpleAgent.Abstractions;
using SimpleAgent.Logic;
using SimpleAgent.Models.Documents;
using SimpleAgent.Skills;

namespace SealBot;

/// <summary>Edits saved selections and activates a fully loaded library only after confirmation.</summary>
internal sealed class LibraryViewModel : INotifyPropertyChanged
{
    internal LibraryViewModel(ILibraryCatalog catalog, ISkillLoader skills, IAttachmentLoader attachments,
        IDesktopInputLoader inputs, string? active, Func<ChatLibrary?, bool> apply)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(attachments);
        ArgumentNullException.ThrowIfNull(inputs);
        _inputs = inputs;
        _attachments = attachments;
        _skills = skills;
        _catalog = catalog;
        _apply = apply;
        _active = active;
        New = new ChatCommand(_ => Select(null), () => Idle);
        AddFiles = new ChatCommand(_ => Try(AddDocuments), () => Idle);
        RemoveFile = new ChatCommand(path => Remove(path as string), () => Idle);
        ChooseSkill = new ChatCommand(_ => Try(PickSkill), () => Idle);
        ClearSkill = new ChatCommand(_ => SetSkill(null), () => Idle && _skill is not null);
        Activate = new ChatCommand(_ => ActivateAsync(), () => Idle && !string.IsNullOrWhiteSpace(Name)
            && (_skill is not null || Files.Length != 0) && (_skill is null || Preview is not null));
        Disable = new ChatCommand(_ => Switch(null), () => Idle && _active is not null);
        Delete = new ChatCommand(_ => DeleteEntryAsync(), () => Idle && _selected is not null);
        Try(() =>
        {
            Entries = _catalog.Read();
            Select(Entries.FirstOrDefault(entry => entry.Name == active));
        });
    }

    private void Select(LibraryEntry? entry)
    {
        _selected = entry;
        _name = entry?.Name ?? string.Empty;
        Files = entry?.Documents ?? [];
        Try(() => SetSkill(entry?.Skill));
    }

    private void SetSkill(string? path)
    {
        _skill = path;
        Preview = null;
        if (path is not null)
        {
            Preview = _skills.Preview(Path.GetDirectoryName(path)!);
        }
        Message = string.Empty;
        Refresh();
    }

    private void PickSkill()
    {
        if (SelectSkill?.Invoke() is { } path)
        {
            string name = Name.Trim().Length == 0 ? Path.GetFileName(Path.GetDirectoryName(path))! : Name;
            new LibraryEntry(name, [], path).Validate();
            _name = name;
            SetSkill(path);
        }
    }

    private void AddDocuments()
    {
        string[] paths = SelectFiles?.Invoke() ?? [];
        var merged = Files.Concat(paths).Distinct(StringComparer.OrdinalIgnoreCase).ToImmutableArray();
        if (merged.Length > KnowledgeBase.MAX_DOCUMENTS)
        {
            throw new ArgumentException($"Choose up to {KnowledgeBase.MAX_DOCUMENTS} documents.");
        }
        Files = merged;
    }

    private void Remove(string? path)
    {
        Files = [.. Files.Where(file => file != path)];
        Refresh();
    }

    private async Task ActivateAsync()
    {
        var entry = new LibraryEntry(Name.Trim(), Files, _skill);
        var previous = _selected;
        string? preview = Preview;
        if (!ConfirmSwitch())
        {
            return;
        }
        await RunAsync("Reading documents…", async token =>
        {
            var library = await Task.Run(() => _inputs.OpenAsync(entry, preview, _skills,
                _attachments, token), token);
            Entries = await _catalog.SaveAsync(entry, previous, token);
            _selected = entry;
            token.ThrowIfCancellationRequested();
            Switch(library);
        });
    }

    private async Task RunAsync(string status, Func<CancellationToken, Task> operation)
    {
        Idle = false;
        Message = status;
        Refresh();
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        try
        {
            await operation(cancel.Token);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Message = "Operation cancelled.";
        }
        catch (Exception ex) when (CanReport(ex))
        {
            Message = ex.Message;
        }
        finally
        {
            _cancel = null;
            Idle = true;
            Refresh();
        }
    }

    internal void Cancel() => _cancel?.Cancel();

    private bool ConfirmSwitch() => Confirm?.Invoke(ForTask
        ? "Change the library for this task? The current chat will stay open."
        : "Start a new chat? This clears the current chat, attachments, draft and named session pointer. "
            + "Saved libraries stay on disk.") == true;

    private void Switch(ChatLibrary? library)
    {
        if (library is null && !ConfirmSwitch())
        {
            return;
        }
        if (!_apply(library))
        {
            Message = "The active library could not be changed.";
            Refresh();
            return;
        }
        _active = library?.Entry.Name;
        CloseRequested?.Invoke();
        Refresh();
    }

    private async Task DeleteEntryAsync()
    {
        if (_selected is not { } entry)
        {
            return;
        }
        if (entry.Name == _active)
        {
            Message = "Turn off this library before removing it.";
            Refresh();
            return;
        }
        if (Confirm?.Invoke($"Remove {entry.Name} from Library? Original files will stay on disk.") == true)
        {
            await RunAsync("Removing library…", async token =>
            {
                Entries = await _catalog.DeleteAsync(entry, token);
                Select(null);
            });
        }
    }

    private void Try(Action action)
    {
        Message = string.Empty;
        try
        {
            action();
        }
        catch (Exception ex) when (CanReport(ex))
        {
            Message = ex.Message;
        }
        Refresh();
    }

    private static bool CanReport(Exception error) => error is IOException or UnauthorizedAccessException
        or ArgumentException or InvalidOperationException or InvalidDataException or JsonException or FormatException
        or NotSupportedException;

    private void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        foreach (var command in new[] { New, AddFiles, RemoveFile, ChooseSkill, ClearSkill, Activate, Disable, Delete })
        {
            command.Refresh();
        }
    }

    internal bool ForTask { get; init; }
    internal Func<string[]>? SelectFiles { get; set; }
    internal Func<string?>? SelectSkill { get; set; }
    internal Func<string, bool>? Confirm { get; set; }
    internal event Action? CloseRequested;
    public event PropertyChangedEventHandler? PropertyChanged;
    public ChatCommand New { get; }
    public ChatCommand AddFiles { get; }
    public ChatCommand RemoveFile { get; }
    public ChatCommand ChooseSkill { get; }
    public ChatCommand ClearSkill { get; }
    public ChatCommand Activate { get; }
    public ChatCommand Disable { get; }
    public ChatCommand Delete { get; }
    public bool Idle { get; private set; } = true;
    public string Message { get; private set; } = string.Empty;
    public string Status => _active is null ? "Off" : $"Active · {_active}";
    public ImmutableArray<string> Files { get; private set; } = [];
    public IEnumerable<object> Sources => Files.Select(path => new { Name = Path.GetFileName(path), Path = path });
    public string DocumentCount => $"{Files.Length} / {KnowledgeBase.MAX_DOCUMENTS}";
    public string? Preview { get; private set; }
    public string SkillLabel => _skill is null ? "No skill selected" : Path.GetFileName(Path.GetDirectoryName(_skill))!;
    public string? SkillPath => _skill;
    public int NameLimit => LibraryEntry.MAX_NAME;
    public ImmutableArray<LibraryEntry> Entries { get; private set; } = [];

    public LibraryEntry? Selected
    {
        get => _selected;
        set
        {
            if (value is not null && value != _selected && Idle)
            {
                Select(value);
            }
        }
    }

    public string Name
    {
        get => _name;
        set
        {
            _name = value;
            Activate.Refresh();
        }
    }

    private string? _active;
    private readonly IAttachmentLoader _attachments;
    private readonly IDesktopInputLoader _inputs;
    private readonly ISkillLoader _skills;
    private readonly ILibraryCatalog _catalog;
    private readonly Func<ChatLibrary?, bool> _apply;
    private LibraryEntry? _selected;
    private string _name = string.Empty;
    private string? _skill;
    private CancellationTokenSource? _cancel;
}

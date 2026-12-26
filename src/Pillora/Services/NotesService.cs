using Pillora.Core;

namespace Pillora.Services;

public sealed class NoteDocument
{
    public string FilePath { get; init; } = "";
    public string Title => Path.GetFileNameWithoutExtension(FilePath);
    public string Content { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

/// <summary>
/// Local-first Markdown notes vault (works seamlessly with Obsidian folders!).
/// Defaults to %APPDATA%\Pillora\Notes or any folder configured in Preferences.
/// </summary>
public sealed class NotesService
{
    private readonly SettingsService _settings;

    public string VaultFolder
    {
        get
        {
            var custom = _settings.Current.NotesVaultFolder;
            var dir = string.IsNullOrWhiteSpace(custom)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pillora", "Notes")
                : custom;
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public NotesService(SettingsService settings)
    {
        _settings = settings;
        EnsureSeedNote();
    }

    public List<NoteDocument> ListNotes()
    {
        var list = new List<NoteDocument>();
        try
        {
            foreach (var path in Directory.GetFiles(VaultFolder, "*.md").OrderByDescending(File.GetLastWriteTime))
            {
                list.Add(new NoteDocument
                {
                    FilePath = path,
                    Content = File.ReadAllText(path),
                    UpdatedAt = File.GetLastWriteTime(path)
                });
            }
        }
        catch { }
        return list;
    }

    public NoteDocument CreateNote(string? title = null)
    {
        var name = SanitizeFileName(string.IsNullOrWhiteSpace(title) ? $"Note {DateTime.Now:MMM dd HHmm}" : title);
        var path = Path.Combine(VaultFolder, $"{name}.md");
        int n = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(VaultFolder, $"{name} {n++}.md");
        }
        var content = $"# {Path.GetFileNameWithoutExtension(path)}\n\n";
        File.WriteAllText(path, content);
        return new NoteDocument { FilePath = path, Content = content, UpdatedAt = DateTime.Now };
    }

    public void SaveNote(NoteDocument note)
    {
        try
        {
            File.WriteAllText(note.FilePath, note.Content);
            note.UpdatedAt = DateTime.Now;
        }
        catch { }
    }

    public void DeleteNote(NoteDocument note)
    {
        try
        {
            if (File.Exists(note.FilePath)) File.Delete(note.FilePath);
        }
        catch { }
    }

    public string SavePastedImage(byte[] pngBytes)
    {
        var attDir = Path.Combine(VaultFolder, "attachments");
        Directory.CreateDirectory(attDir);
        var file = $"shot-{DateTime.Now:yyyyMMdd-HHmmss}.png";
        var full = Path.Combine(attDir, file);
        File.WriteAllBytes(full, pngBytes);
        return $"attachments/{file}";
    }

    private void EnsureSeedNote()
    {
        try
        {
            if (!Directory.GetFiles(VaultFolder, "*.md").Any())
            {
                var path = Path.Combine(VaultFolder, "Welcome to Pillora Notes.md");
                File.WriteAllText(path,
                    "# Welcome to Pillora Notes\n\n" +
                    "Everything here is plain **Markdown** saved right on your PC — point it at your Obsidian folder anytime in Preferences.\n\n" +
                    "- Press `Ctrl + Alt + N` anytime to pop this floating scratchpad\n" +
                    "- Toggle **Windows Hello** lock for private notes\n" +
                    "- Paste screenshots straight into the note\n");
            }
        }
        catch { }
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        return name.Trim();
    }
}

using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shiyi;

internal sealed record TranslationHistoryEntry(DateTimeOffset Time, string Source, string Translation, int Direction, string Engine)
{
    [JsonIgnore]
    public string DirectionLabel => TranslationDirections.All[TranslationDirections.Normalize(Direction)].Label;
}

internal sealed class TranslationHistory(string file)
{
    public const int Limit = 100;
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    readonly string file = Path.GetFullPath(file);
    List<TranslationHistoryEntry> entries = Load(file);

    static List<TranslationHistoryEntry> Load(string file)
    {
        try
        {
            return (JsonSerializer.Deserialize<List<TranslationHistoryEntry>>(File.ReadAllText(file, Encoding.UTF8)) ?? new())
                .Where(entry => entry != null && !string.IsNullOrWhiteSpace(entry.Source)
                    && !string.IsNullOrWhiteSpace(entry.Translation) && !string.IsNullOrWhiteSpace(entry.Engine))
                .OrderByDescending(entry => entry.Time).Take(Limit).ToList();
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or JsonException) { return new(); }
    }

    public IReadOnlyList<TranslationHistoryEntry> Search(string keyword = "")
    {
        keyword = keyword.Trim();
        return entries.Where(entry => entry.Source.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || entry.Translation.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || entry.Engine.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || entry.DirectionLabel.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    public void Add(TranslationHistoryEntry entry) => Save(entries.Prepend(entry).Take(Limit).ToList());

    public void Delete(TranslationHistoryEntry entry) => Save(entries.Where(item => !ReferenceEquals(item, entry)).ToList());

    public void Clear() => Save(new());

    void Save(List<TranslationHistoryEntry> updated)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(updated, JsonOptions), new UTF8Encoding(false));
            File.Move(temporary, file, true);
            entries = updated;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

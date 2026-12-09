using System.Text.Json;

namespace AVAERD;

/// <summary>The window's preferences, kept between runs in the user's settings folder (not in .erd files).</summary>
public sealed class Settings
{
    /// <summary>The colour implied (undeclared) relationships and their FK marks are drawn in.</summary>
    public string ImpliedColour { get; set; } = Diagram.Scene.LikelyLine;

    /// <summary>The colours offered for implied relationships, all distinct from declared lines and the selection's orange.</summary>
    public static readonly (string Name, string Colour)[] ImpliedColours =
    [
        ("_Green", "#0b9e75"),
        ("_Purple", "#7c3aed"),
        ("_Magenta", "#d6336c"),
        ("_Blue", "#1c7ed6"),
        ("_Red", "#e03131"),
    ];

    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AVAERD", "settings.json");

    public static Settings Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new() : new();
        }
        catch (Exception)
        {
            return new();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception)
        {
            // Preferences are a convenience; failing to save one isn't worth interrupting anybody.
        }
    }
}

namespace Reciplex.Server.Database;

/// <summary>
/// Options controlling the trash can
/// </summary>
public class TrashOptions
{
    /// <summary>
    /// Section path
    /// </summary>
    public const string SectionPath = "Reciplex:Trash";

    /// <summary>
    /// How long trashed recipes and books may be restored before permanent deletion starts
    /// </summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(30);
}

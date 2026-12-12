namespace DeskPartner.Views;

public sealed class FileListItem
{
    public string Name { get; set; } = "";
    public string SizeText { get; set; } = "";
    public bool Dir { get; set; }
    public string Path { get; set; } = "";
    public string IconGlyph { get; set; } = "";
}

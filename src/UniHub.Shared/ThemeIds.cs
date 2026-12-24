namespace UniHub.Shared;

public static class ThemeIds
{
    public const string Light = "3a3";
    public const string Dark = "3a2";

    public static string Normalize(string? value) => value == Dark ? Dark : Light;
}

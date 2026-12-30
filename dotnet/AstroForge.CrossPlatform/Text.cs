using Avalonia.Markup.Xaml;
using System.Globalization;

namespace AstroForge.CrossPlatform;

/// <summary>The interface in its two languages. Both texts sit side by side where they are used, so neither can go missing.</summary>
public static class Text
{
    public static bool English { get; private set; } = true;
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(English ? "en-GB" : "it-IT");
    public static void Use(string? language) => English = language?.StartsWith("It", StringComparison.OrdinalIgnoreCase) != true;
    public static string T(string italian, string english) => English ? english : italian;
}

/// <summary>XAML form: <c>{l:T It='Nuovo', En='New'}</c>.</summary>
public sealed class TExtension : MarkupExtension
{
    public string It { get; set; } = "";
    public string En { get; set; } = "";
    public override object ProvideValue(IServiceProvider serviceProvider) => Text.T(It, En);
}

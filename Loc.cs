using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;

namespace FuckAcer;

/// <summary>Translations. The Ukrainian text is the key; lang/&lt;code&gt;.json maps it to the other languages.
/// Anything missing falls back to Ukrainian, so a new string never shows up blank.</summary>
static class L
{
    public static readonly (string Code, string Name)[] Languages =
    [
        ("uk", "Українська"), ("en", "English"), ("de", "Deutsch"), ("fr", "Français"), ("es", "Español"), ("it", "Italiano"),
        ("pt", "Português"), ("pl", "Polski"), ("cs", "Čeština"), ("nl", "Nederlands"), ("tr", "Türkçe"), ("ja", "日本語"), ("zh", "简体中文"),
    ];

    static Dictionary<string, string> map = [];
    public static string Code { get; private set; } = "uk";

    /// <summary>The saved choice, else Windows' display language if we have it, else English.</summary>
    public static void Load()
    {
        string? saved = Prefs.Text("Language");
        string system = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        Code = saved is { Length: > 0 } && Languages.Any(l => l.Code == saved) ? saved
             : Languages.Any(l => l.Code == system) ? system : "en";
        map = [];
        if (Code == "uk") return;
        using var s = typeof(L).Assembly.GetManifestResourceStream($"lang.{Code}.json");
        if (s != null) map = JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? [];
    }

    public static string T(string uk) => map.TryGetValue(uk, out var t) && t.Length > 0 ? t : uk;

    public static string F(string uk, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(uk), args);

    /// <summary>Translates the texts a XAML tree was loaded with (they're written in Ukrainian).</summary>
    public static void Apply(DependencyObject node)
    {
        if (Code == "uk") return;
        switch (node)
        {
            case TextBlock tb when tb.Inlines.Count <= 1: tb.Text = T(tb.Text); break;
            case Run r: r.Text = T(r.Text); break;
            case HeaderedItemsControl hi when hi.Header is string his: hi.Header = T(his); break;
        }
        if (node is HeaderedContentControl h && h.Header is string hs) h.Header = T(hs);
        if (node is ContentControl c && c.Content is string cs) c.Content = T(cs);
        if (node is FrameworkElement fe)
        {
            if (fe.ToolTip is string tip) fe.ToolTip = T(tip);
            if (AutomationProperties.GetName(fe) is { Length: > 0 } name) AutomationProperties.SetName(fe, T(name));
            if (fe is Window w) w.Title = T(w.Title);
        }
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) Apply(child);
    }
}

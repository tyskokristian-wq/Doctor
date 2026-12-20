using System.Windows;

namespace PCDoctorPro.App.Services;

/// <summary>Runtime language switching between bundled ResourceDictionaries.</summary>
public sealed class LocalizationService
{
    public string CurrentLanguage { get; private set; } = "ru";

    public void Apply(string language)
    {
        var code = language is "en" ? "en" : "ru";
        CurrentLanguage = code;
        var dict = new ResourceDictionary
        {
            Source = new Uri($"Localization/Strings.{code}.xaml", UriKind.Relative)
        };
        var merged = Application.Current.Resources.MergedDictionaries;
        for (var i = merged.Count - 1; i >= 0; i--)
        {
            var src = merged[i].Source?.ToString() ?? "";
            if (src.Contains("Localization/Strings."))
                merged.RemoveAt(i);
        }
        merged.Add(dict);
    }
}

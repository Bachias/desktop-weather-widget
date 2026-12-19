using System;
using System.Windows.Media;

namespace DesktopWeather.Ui
{
    /// <summary>The widget's font choices. The alternates are bundled (SIL Open Font License) so they look the same on any PC.</summary>
    static class FontChoices
    {
        public sealed record Choice(string Key, string Name, string Blurb, string Body, string Display);

        static readonly Uri Pack = new("pack://application:,,,/");

        public static readonly Choice[] All =
        {
            new("segoe", "Standard", "Segoe UI, the Windows look", "Segoe UI Variable Text, Segoe UI", "Segoe UI Variable Display, Segoe UI"),
            new("nunito", "Rounded", "Nunito, soft and friendly", "./Assets/Fonts/#Nunito", "./Assets/Fonts/#Nunito"),
            new("outfit", "Modern", "Outfit, clean phone-app style", "./Assets/Fonts/#Outfit", "./Assets/Fonts/#Outfit"),
            new("barlow", "Station", "Barlow, crisp like a weather display", "./Assets/Fonts/#Barlow", "./Assets/Fonts/#Barlow"),
        };

        public static Choice Get(string key) => Array.Find(All, c => c.Key == key) ?? All[0];

        static FontFamily Make(string spec) => spec.StartsWith("./", StringComparison.Ordinal) ? new FontFamily(Pack, spec) : new FontFamily(spec);

        public static FontFamily Body(string key) => Make(Get(key).Body);
        public static FontFamily Display(string key) => Make(Get(key).Display);
    }
}

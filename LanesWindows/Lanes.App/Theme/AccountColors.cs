using System.Windows.Media;
using Lanes.Core;

namespace Lanes.App;

/// <summary>
/// The thirteen account colours as Lanes for Windows paints them. Badges,
/// taskbar icons and charts all read this table, so they always match. White
/// letters stay readable on every badge.
/// </summary>
static class AccountColors
{
    public readonly record struct Tones(Color Base, Color Top, Color Bottom, Color DarkChart, Color MutedLight, Color MutedDark);

    static Color C(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    static Tones T(uint @base, uint top, uint bottom, uint dark, uint mutedLight, uint mutedDark) =>
        new(C(@base), C(top), C(bottom), C(dark), C(mutedLight), C(mutedDark));

    static readonly Dictionary<ProfileColor, Tones> table = new()
    {
        [ProfileColor.Blue] = T(0x2F6BE4, 0x3F7DF3, 0x2459D2, 0x5B8DF5, 0xB9CDF6, 0x3A4B72),
        [ProfileColor.Purple] = T(0x8A55D8, 0x9A67E6, 0x7441C2, 0xA277E6, 0xD5C2F2, 0x50426D),
        [ProfileColor.Pink] = T(0xD6447F, 0xDA578C, 0xB4396B, 0xDD6696, 0xF1BFD3, 0x664055),
        [ProfileColor.Red] = T(0xD13C32, 0xD65046, 0xB0322A, 0xD95F57, 0xEFBDB9, 0x653E40),
        [ProfileColor.Orange] = T(0xD8680F, 0xE5701C, 0xC14F07, 0xE07B2A, 0xF2CBA8, 0x63462F),
        [ProfileColor.Yellow] = T(0xB78900, 0xAF8408, 0x8A6600, 0xC49E2E, 0xE7D7A8, 0x5E5332),
        [ProfileColor.Green] = T(0x1E9455, 0x2AA264, 0x167A43, 0x35A66B, 0xA9D7BD, 0x2F5642),
        [ProfileColor.Mint] = T(0x17A08E, 0x1F9A89, 0x0F7364, 0x41B1A2, 0xB0DFD9, 0x315A59),
        [ProfileColor.Teal] = T(0x1F8A9E, 0x2298A8, 0x12707F, 0x479FAF, 0xB3D7DE, 0x33545E),
        [ProfileColor.Cyan] = T(0x2C8FCB, 0x3A95CD, 0x2273A5, 0x52A3D4, 0xB7D9ED, 0x37556A),
        [ProfileColor.Indigo] = T(0x5652CC, 0x6763D1, 0x4845AB, 0x7471D5, 0xC6C4EE, 0x42446B),
        [ProfileColor.Brown] = T(0x8C6B46, 0x987A59, 0x765A3B, 0xA18667, 0xD8CDC0, 0x524B45),
        [ProfileColor.Gray] = T(0x757B87, 0x838893, 0x626771, 0x8E939D, 0xD0D2D6, 0x4B5058),
    };

    public static Tones Of(ProfileColor color) => table[color];

    static readonly Dictionary<Color, SolidColorBrush> brushes = new();
    static SolidColorBrush Frozen(Color color)
    {
        if (brushes.TryGetValue(color, out var brush)) return brush;
        brush = new SolidColorBrush(color);
        brush.Freeze();
        return brushes[color] = brush;
    }

    /// <summary>The full colour, for bars and small marks.</summary>
    public static Brush Chart(ProfileColor color) => Frozen(Theme.IsDark ? Of(color).DarkChart : Of(color).Base);

    /// <summary>The quiet colour, for the days before today.</summary>
    public static Brush Muted(ProfileColor color) => Frozen(Theme.IsDark ? Of(color).MutedDark : Of(color).MutedLight);

    /// <summary>The colour's name, for tooltips and screen readers.</summary>
    public static string Name(ProfileColor color) => color switch
    {
        ProfileColor.Blue => L.S("Mavi", "Blue"),
        ProfileColor.Purple => L.S("Mor", "Purple"),
        ProfileColor.Pink => L.S("Pembe", "Pink"),
        ProfileColor.Red => L.S("Kırmızı", "Red"),
        ProfileColor.Orange => L.S("Turuncu", "Orange"),
        ProfileColor.Yellow => L.S("Sarı", "Yellow"),
        ProfileColor.Green => L.S("Yeşil", "Green"),
        ProfileColor.Mint => L.S("Nane", "Mint"),
        ProfileColor.Teal => L.S("Çam yeşili", "Teal"),
        ProfileColor.Cyan => L.S("Camgöbeği", "Cyan"),
        ProfileColor.Indigo => L.S("Çivit", "Indigo"),
        ProfileColor.Brown => L.S("Kahverengi", "Brown"),
        _ => L.S("Gri", "Gray"),
    };
}

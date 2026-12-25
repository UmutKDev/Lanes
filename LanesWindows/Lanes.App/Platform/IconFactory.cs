using System.Windows.Media.Imaging;
using Lanes.Core;

namespace Lanes.App.Platform;

/// <summary>Writes each account's taskbar icon: the same badge as inside Lanes, in every size Windows asks for.</summary>
static class IconFactory
{
    static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 256];

    /// <summary>Writes the icon file if it is not there yet. The file name carries colour and letter, so a change makes a new file.</summary>
    public static string Ensure(Profile profile, ProfilePaths paths)
    {
        var file = paths.IconFile(profile);
        if (File.Exists(file)) return file;
        Directory.CreateDirectory(paths.IconsDirectory);
        foreach (var old in Directory.GetFiles(paths.IconsDirectory, profile.Id + "-*.ico"))
        {
            try { File.Delete(old); } catch (IOException) { /* still in use by a window; left for next time */ }
        }
        WriteIco(file, Sizes.Select(size => AccountBadge.Picture(profile.Color, profile.Monogram, size)).ToList());
        return file;
    }

    static void WriteIco(string file, List<BitmapSource> images)
    {
        var pngs = images.Select(image =>
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }).ToList();
        using var stream = File.Create(file + ".tmp");
        using (var w = new BinaryWriter(stream))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)pngs.Count);
            var offset = 6 + 16 * pngs.Count;
            for (var i = 0; i < pngs.Count; i++)
            {
                var size = Sizes[i];
                w.Write((byte)(size >= 256 ? 0 : size)); w.Write((byte)(size >= 256 ? 0 : size));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (var png in pngs) w.Write(png);
        }
        File.Move(file + ".tmp", file, overwrite: true);
    }
}

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace FuriganaReader.Core;

/// <summary>
/// The plugin's data files in Data/, shipped Brotli-compressed (.br) to keep the download small.
/// </summary>
public static class DataFiles
{
    private static string Folder =>
        Path.Combine(Plugin.PluginInterface.AssemblyLocation.Directory?.FullName ?? string.Empty, "Data");

    /// <summary>The path of a file in Data/.</summary>
    public static string PathOf(string name) => Path.Combine(Folder, name);

    /// <summary>Opens Data/<paramref name="name"/>.br as UTF-8 text.</summary>
    public static StreamReader OpenText(string name)
    {
        var file = File.OpenRead(Path.Combine(Folder, name + ".br"));
        return new StreamReader(new BrotliStream(file, CompressionMode.Decompress), Encoding.UTF8);
    }

    /// <summary>
    /// The MeCab dictionary folder. MeCab reads its dictionary from plain files, so the shipped
    /// Data/IpaDic/*.br files are unpacked once into the plugin's config folder and reused until
    /// a release ships a different dictionary (about 52 MB on disk, a second or so to unpack).
    /// </summary>
    public static string DictionaryFolder()
    {
        var source = new DirectoryInfo(Path.Combine(Folder, "IpaDic"));
        var packed = source.GetFiles("*.br").OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        if (packed.Length == 0) throw new FileNotFoundException("The dictionary files are missing.", source.FullName);

        var target = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "IpaDic");
        var stampPath = Path.Combine(target, "unpacked.txt");

        // The names and sizes of the packed files: a different dictionary changes them.
        var stamp = string.Join("\n", packed.Select(f => $"{f.Name} {f.Length}"));
        var unpacked = packed.All(f => File.Exists(Path.Combine(target, Path.GetFileNameWithoutExtension(f.Name))));
        if (unpacked && File.Exists(stampPath) && File.ReadAllText(stampPath) == stamp) return target;

        Directory.CreateDirectory(target);
        foreach (var f in packed)
        {
            var path = Path.Combine(target, Path.GetFileNameWithoutExtension(f.Name));
            var temp = path + ".tmp";
            using (var input = new BrotliStream(f.OpenRead(), CompressionMode.Decompress))
            using (var output = File.Create(temp))
                input.CopyTo(output);
            File.Move(temp, path, true);
        }
        File.WriteAllText(stampPath, stamp);
        Plugin.Log.Information("[Furigana] unpacked the dictionary to {Dir}", target);
        return target;
    }
}

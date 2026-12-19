using System.IO;

namespace AutoVPN
{
    internal static class IconBuilder
    {
        private static void Main(string[] args)
        {
            using (var icon = Artwork.Make(Artwork.Mint, null))
            using (var output = File.Create(args[0])) icon.Save(output);
        }
    }
}

using System.IO;
using System.Text.RegularExpressions;

namespace GameBoost.Services;

public static class SteamLibrary
{
    public static string? FindAppId(string exePath)
    {
        if (!TryFindInstall(exePath, out var steamApps, out var installDir))
        {
            return null;
        }

        foreach (var manifest in Directory.EnumerateFiles(steamApps, "appmanifest_*.acf"))
        {
            string text;
            try
            {
                text = File.ReadAllText(manifest);
            }
            catch
            {
                continue;
            }

            var folder = Regex.Match(text, "\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
            var appId = Regex.Match(text, "\"appid\"\\s+\"(\\d+)\"");
            if (!folder.Success || !appId.Success)
            {
                continue;
            }

            if (folder.Groups[1].Value.Equals(installDir, StringComparison.OrdinalIgnoreCase))
            {
                return appId.Groups[1].Value;
            }
        }

        return null;
    }

    private static bool TryFindInstall(string exePath, out string steamApps, out string installDir)
    {
        steamApps = "";
        installDir = "";
        var dir = new DirectoryInfo(Path.GetDirectoryName(exePath) ?? "");
        while (dir?.Parent is not null)
        {
            if (dir.Name.Equals("common", StringComparison.OrdinalIgnoreCase)
                && dir.Parent.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase))
            {
                steamApps = dir.Parent.FullName;
                var gameFolder = new DirectoryInfo(Path.GetDirectoryName(exePath)!);
                while (gameFolder.Parent is not null
                       && !gameFolder.Parent.FullName.Equals(dir.FullName, StringComparison.OrdinalIgnoreCase))
                {
                    gameFolder = gameFolder.Parent;
                }

                installDir = gameFolder.Name;
                return true;
            }

            dir = dir.Parent;
        }

        return false;
    }
}

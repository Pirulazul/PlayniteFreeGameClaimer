// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace PlayniteFreeGameClaimer
{
    internal static class UpdateCheck
    {
        // Only Playnite language dictionaries may live below the package root.
        internal static bool ValidEntry(string path) =>
            Regex.IsMatch(path, @"\ALocalization/[a-z]{2}_[A-Z]{2}\.xaml\z") ||
            (path.Length > 0 && path != "." && path != ".." && path.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);

        private const string Repository = "Pirulazul/PlayniteFreeGameClaimer";
        public const string Releases = "https://github.com/" + Repository + "/releases";
        private const string Latest = "https://api.github.com/repos/" + Repository + "/releases/latest";
        public static readonly Version Installed = typeof(UpdateCheck).Assembly.GetName().Version;

        public static string Display(Version version) =>
            version.Revision > 0 ? version.ToString() : version.ToString(3);

        internal static Version NewerRelease(JObject release, Version installed)
        {
            if ((bool?)release["draft"] == true || (bool?)release["prerelease"] == true) return null;
            var tag = ((string)release["tag_name"] ?? "").Trim();
            if (tag.StartsWith("v", StringComparison.OrdinalIgnoreCase)) tag = tag.Substring(1);
            if (!Version.TryParse(tag, out var version) || version.Build < 0)
                throw new InvalidDataException("Invalid GitHub release version.");
            // Assembly versions include a fourth component even for three-part release tags.
            Version Full(Version v) => new Version(v.Major, v.Minor, v.Build, Math.Max(0, v.Revision));
            return Full(version) > Full(installed) ? version : null;
        }

        public static Task<JObject> Find(HttpClient client, CancellationToken token) =>
            Feed.Get(client, Latest, token);

        internal static ProcessStartInfo Installer(string playniteDirectory, string package) =>
            new ProcessStartInfo(Path.Combine(playniteDirectory, "Playnite.DesktopApp.exe"),
                "--installext \"" + package + "\"") { UseShellExecute = false };

        internal static async Task<string> Download(HttpClient client, JObject release, Version installed, Guid pluginId,
            string directory, CancellationToken token)
        {
            var version = NewerRelease(release, installed) ?? throw new InvalidDataException();
            var tag = "v" + Display(version);
            var name = "FreeGamesClaimer_" + tag + ".pext";
            var url = Releases + "/download/" + tag + "/" + name;
            var asset = (release["assets"] as JArray)?.OfType<JObject>()
                .SingleOrDefault(a => (string)a["name"] == name);
            var digest = (string)asset?["digest"];
            var size = (long?)asset?["size"] ?? 0;
            if ((string)release["tag_name"] != tag || (string)asset?["browser_download_url"] != url ||
                size <= 0 || size > client.MaxResponseContentBufferSize ||
                !Regex.IsMatch(digest ?? "", @"\Asha256:[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("Invalid release asset.");

            byte[] data;
            using (var response = await client.GetAsync(url, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            using (var sha = SHA256.Create())
            {
                var actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
                if (data.LongLength != size || !actual.Equals(digest.Substring(7), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Package digest mismatch.");
            }
            using (var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read))
            {
                var paths = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToArray();
                if (paths.Any(path => !ValidEntry(path)) ||
                    paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count ||
                    zip.GetEntry("PlayniteFreeGameClaimer.dll") == null)
                    throw new InvalidDataException("Invalid package contents.");
                var entry = zip.GetEntry("extension.yaml");
                if (entry == null || entry.Length > 16384) throw new InvalidDataException("Invalid manifest.");
                using (var reader = new StreamReader(entry.Open()))
                {
                    var lines = reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd()).ToArray();
                    if (!lines.Contains("Id: " + pluginId) || !lines.Contains("Version: " + Display(version)) ||
                        !lines.Contains("Module: PlayniteFreeGameClaimer.dll"))
                        throw new InvalidDataException("Unexpected extension or version.");
                }
            }
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, name);
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                output.Write(data, 0, data.Length);
            return file;
        }
    }
}

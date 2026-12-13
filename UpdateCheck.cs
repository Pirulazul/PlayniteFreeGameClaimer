// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace PlayniteFreeGameClaimer
{
    internal static class UpdateCheck
    {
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

        public static async Task<Version> Find(HttpClient client, CancellationToken token)
        {
            var release = await Feed.Get(client, Latest, token).ConfigureAwait(false);
            return NewerRelease(release, Installed);
        }
    }
}

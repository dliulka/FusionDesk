using System;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;

namespace FusionDesk
{
    /// <summary>
    /// Asks GitHub for the latest release of FusionDesk. It runs on a background thread and shows nothing itself: the
    /// caller shows the offer. The request carries no personal data: a generic user agent and the release address only.
    /// </summary>
    static class UpdateCheck
    {
        const string Api = "https://api.github.com/repos/dliulka/FusionDesk/releases/latest";

        /// <summary>The page where the new version is downloaded.</summary>
        public const string Page = "https://github.com/dliulka/FusionDesk/releases/latest";

        /// <summary>
        /// The tag of the latest release (for example "v1.0.4") when it is newer than this program; null when it is not, or
        /// when GitHub cannot be asked (no network, or the repository is private: GitHub answers 404 then).
        /// </summary>
        public static string NewerTag()
        {
            return NewerTagFrom(Get(Api));
        }

        /// <summary>The tag in GitHub's answer for the latest release, when that release is newer than this program; null otherwise.</summary>
        public static string NewerTagFrom(string json)
        {
            if (json == null) return null;
            var m = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            if (!m.Success) return null;
            Version latest, current;
            if (!Version.TryParse(m.Groups[1].Value.TrimStart('v', 'V'), out latest)) return null;
            if (!Version.TryParse(AppInfo.Version, out current)) return null;
            return latest > current ? m.Groups[1].Value : null;
        }

        static string Get(string url)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2, which GitHub requires
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.UserAgent = "FusionDesk";
                request.Accept = "application/vnd.github+json";
                request.Timeout = 15000;
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                    return reader.ReadToEnd();
            }
            catch (Exception ex)
            {
                Program.Log("UPDATE", ex);
                return null;
            }
        }
    }
}

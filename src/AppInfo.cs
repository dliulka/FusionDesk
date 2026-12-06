namespace FusionDesk
{
    /// <summary>
    /// The version of this program. publish.ps1 refuses to publish a release whose number differs from this one, so
    /// update it before the release is made. The update check compares it with the latest release on GitHub.
    /// </summary>
    static class AppInfo
    {
        public const string Version = "1.0.4";
    }
}

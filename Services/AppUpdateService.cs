using System;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using OptiscalerClient.Helpers;
using OptiscalerClient.Models;
using Velopack;
using Velopack.Sources;

namespace OptiscalerClient.Services
{
    public class AppUpdateService
    {
        private readonly IDiagnosticSink _diagnostics = AppServices.Diagnostics;

        private HttpClient _httpClient => NetworkService.GetHttpClient();
        private readonly ComponentManagementService _componentService;

        public string? LatestVersion { get; private set; }
        public string? ReleaseNotes { get; private set; }
        public bool IsError { get; private set; }

        public AppUpdateService(ComponentManagementService componentService, IDiagnosticSink? diagnostics = null)
        {
            _componentService = componentService;
            _diagnostics = diagnostics ?? AppServices.Diagnostics;
        }

        private UpdateManager? _manager;
        private UpdateInfo? _update;
        private bool _downloaded;

        /// <summary>True when the pending update can be installed by the app itself. False on
        /// builds that were not installed with the Setup, which only get the GitHub link.</summary>
        public bool CanSelfUpdate => _manager != null && _update != null;

        /// <summary>
        /// Looks for a newer release. Installed builds ask Velopack, whose separate updater process
        /// swaps the files once this one has exited, so the running .exe is never overwritten while
        /// locked. Other builds fall back to comparing the latest GitHub release tag.
        /// </summary>
        public async Task<bool> CheckForAppUpdateAsync()
        {
            IsError = false;
            LatestVersion = null;
            _update = null;
            _downloaded = false;
            try
            {
                var repo = _componentService.Config.App;
                if (string.IsNullOrWhiteSpace(repo.RepoOwner) || string.IsNullOrWhiteSpace(repo.RepoName))
                    return false;

                var manager = new UpdateManager(new GithubSource(
                    $"https://github.com/{repo.RepoOwner}/{repo.RepoName}", accessToken: null, prerelease: false));
                if (!manager.IsInstalled)
                    return await CheckLatestReleaseTagAsync();

                _manager = manager;
                _update = await manager.CheckForUpdatesAsync();
                LatestVersion = _update?.TargetFullRelease.Version.ToString();
                _diagnostics.Log($"[AppUpdate] Velopack: current='{manager.CurrentVersion}', latest='{LatestVersion ?? "none"}'");
                return _update != null;
            }
            catch (Exception ex)
            {
                IsError = true;
                _diagnostics.Log($"[AppUpdate] Update check failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>Downloads the pending update; Velopack verifies its checksum.</summary>
        public async Task DownloadAsync(Action<int>? progress = null)
        {
            if (_manager == null || _update == null)
                throw new InvalidOperationException("No installable update is pending.");
            if (_downloaded) return;
            await _manager.DownloadUpdatesAsync(_update, progress);
            _downloaded = true;
        }

        /// <summary>
        /// Hands the downloaded update to the updater, which waits for this process to exit, swaps
        /// the files and starts the new version. The caller must shut the app down right after:
        /// the updater gives up if the process stays alive for about a minute.
        /// </summary>
        public void InstallAfterShutdown()
        {
            if (_manager == null || _update == null || !_downloaded)
                throw new InvalidOperationException("The update has not been downloaded.");
            _manager.WaitExitThenApplyUpdates(_update.TargetFullRelease, silent: false, restart: true);
        }

        private async Task<bool> CheckLatestReleaseTagAsync()
        {
            IsError = false;
            try
            {
                var repo = _componentService.Config.App;
                if (string.IsNullOrWhiteSpace(repo.RepoOwner) || string.IsNullOrWhiteSpace(repo.RepoName))
                    return false;

                var url = $"https://api.github.com/repos/{repo.RepoOwner}/{repo.RepoName}/releases/latest";
                _diagnostics.Log($"[AppUpdate] Fetching latest App version from: {url}");

                var response = await HttpRetryHelper.GetWithRetryAsync(() => _httpClient, url);
                if (!response.IsSuccessStatusCode)
                {
                    _diagnostics.Log($"[AppUpdate] API Error: {response.StatusCode} ({(int)response.StatusCode})");
                    IsError = true;
                    return false;
                }

                var json = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);

                if (doc.RootElement.TryGetProperty("tag_name", out var tagProp))
                {
                    var versionTag = tagProp.GetString() ?? string.Empty;
                    LatestVersion = AppVersionLabel.Normalize(versionTag);

                    if (doc.RootElement.TryGetProperty("body", out var bodyProp))
                        ReleaseNotes = bodyProp.GetString();

                    // More robust way to get current version
                    string currentVersionStr = AppVersionLabel.Normalize(
                        typeof(AppUpdateService).Assembly
                            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                            .InformationalVersion ?? "0.0.0.0");

                    if (string.IsNullOrEmpty(LatestVersion)) return false;

                    // Support for comparison logs
                    var logMsg = $"[AppUpdate] Normalized: Current='{currentVersionStr}', Latest='{LatestVersion}'";
                    _diagnostics.Log(logMsg);

                    // Use the app's shared comparer so prerelease tags (e.g. 1.0.9-pre) are
                    // correctly ranked below the matching stable release. A tag that cannot be
                    // compared is not an update — never report one just because strings differ.
                    var comparison = VersionComparer.Instance.Compare(LatestVersion, currentVersionStr);
                    _diagnostics.Log($"[AppUpdate] Comparison result: '{LatestVersion}' vs '{currentVersionStr}' = {comparison}");
                    if (comparison > 0)
                        return true;
                }
            }
            catch (Exception ex)
            {
                // Without this, a failed check is indistinguishable from "no update available".
                IsError = true;
                _diagnostics.Log($"[AppUpdate] Update check failed: {ex.Message}");
            }
            return false;
        }
    }
}

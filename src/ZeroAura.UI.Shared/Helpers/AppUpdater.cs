using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using ZeroAura.Core.Serialization;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// Updates the portable install from this project's GitHub releases. Nothing is contacted until the user asks.
/// The new version is downloaded, checked against SHA256SUMS.txt and unpacked beside the settings; then the new exe,
/// started from there, copies itself over the old files once the old app has closed.
/// </summary>
public static class AppUpdater
{
    public const string ExeName = "ZeroAuraPersonalization.exe";
    public const string FinishArgument = "--finish-update";
    private const string ZipName = "ZeroAura-win-x64.zip";
    private const string SumsName = "SHA256SUMS.txt";
    private const string LatestReleaseUrl = "https://api.github.com/repos/SoimulAuriu2/project-zero-aura/releases/latest";
    private const string DownloadPrefix = "https://github.com/SoimulAuriu2/project-zero-aura/releases/download/";

    private static readonly HttpClient Http = CreateClient();

    [DataContract]
    public sealed class Release
    {
        [DataMember(Name = "tag_name")] public string Tag { get; set; } = string.Empty;
        [DataMember(Name = "assets")] public List<Asset> Assets { get; set; } = new();
        public Version Version => ParseVersion(Tag);
    }

    [DataContract]
    public sealed class Asset
    {
        [DataMember(Name = "name")] public string Name { get; set; } = string.Empty;
        [DataMember(Name = "browser_download_url")] public string Url { get; set; } = string.Empty;
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ZeroAura");
        return http;
    }

    /// <summary>"v1.6" and "1.6.0.0" are the same version.</summary>
    public static Version ParseVersion(string? text)
    {
        if (!Version.TryParse((text ?? string.Empty).Trim().TrimStart('v', 'V'), out Version? v)) return new Version(0, 0, 0);
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    /// <summary>The newer release, or null when this version is the latest.</summary>
    public static async Task<Release?> CheckAsync(Version current)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using HttpResponseMessage response = await Http.GetAsync(LatestReleaseUrl, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var release = AuraJson.Deserialize<Release>(await response.Content.ReadAsStringAsync().ConfigureAwait(false))
            ?? throw new InvalidDataException("GitHub returned an unreadable answer.");
        return release.Version > current ? release : null;
    }

    /// <summary>Downloads, verifies and unpacks a release. Returns the folder holding the new version.</summary>
    public static async Task<string> DownloadAsync(Release release, string updatesDir, string installDir, IProgress<int> progress)
    {
        string probe = Path.Combine(installDir, ".zero-aura-write-test");
        File.WriteAllText(probe, string.Empty); // fail here, not halfway through replacing files
        File.Delete(probe);

        CleanUp(updatesDir);
        Directory.CreateDirectory(updatesDir);
        string zip = Path.Combine(updatesDir, ZipName);
        string sums = await Http.GetStringAsync(AssetUrl(release, SumsName)).ConfigureAwait(false);

        using (HttpResponseMessage response = await Http.GetAsync(AssetUrl(release, ZipName), HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? 0;
            using Stream input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using FileStream output = File.Create(zip);
            var buffer = new byte[128 * 1024];
            long done = 0;
            int read;
            while ((read = await ReadOrGiveUp(input, buffer, TimeSpan.FromSeconds(30)).ConfigureAwait(false)) > 0)
            {
                output.Write(buffer, 0, read);
                done += read;
                if (total > 0) progress.Report((int)(done * 100 / total));
            }
        }

        if (!HashMatches(zip, sums)) throw new InvalidDataException("The download does not match its checksum, so it was not installed.");
        string staged = Path.Combine(updatesDir, "new");
        ZipFile.ExtractToDirectory(zip, staged);
        File.Delete(zip);
        if (!File.Exists(Path.Combine(staged, ExeName))) throw new InvalidDataException("The download is not a ZERO AURA release.");
        return staged;
    }

    /// <summary>The client's own timeout ends with the headers; without this a lost connection would hang at "Downloading 40%".</summary>
    public static async Task<int> ReadOrGiveUp(Stream input, byte[] buffer, TimeSpan patience)
    {
        Task<int> read = input.ReadAsync(buffer, 0, buffer.Length);
        if (await Task.WhenAny(read, Task.Delay(patience)).ConfigureAwait(false) == read) return await read.ConfigureAwait(false);
        throw new IOException("The connection was lost during the download. Try again.");
    }

    private static string AssetUrl(Release release, string name)
    {
        string url = release.Assets.FirstOrDefault(a => a.Name == name)?.Url ?? throw new InvalidDataException($"The release has no {name}.");
        return url.StartsWith(DownloadPrefix, StringComparison.Ordinal) ? url : throw new InvalidDataException("Unexpected download address.");
    }

    public static bool HashMatches(string file, string sums)
    {
        using var sha = SHA256.Create();
        using FileStream stream = File.OpenRead(file);
        string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
        return sums.Split('\n').Select(l => l.Split(new[] { ' ', '\t', '*', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            .Any(p => p.Length == 2 && p[1] == Path.GetFileName(file) && string.Equals(p[0], actual, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Starts the new version, which replaces this one after it exits. Close the app right after.</summary>
    public static void StartFinish(string stagedDir, string installDir)
    {
        using var self = Process.GetCurrentProcess();
        Process.Start(new ProcessStartInfo(Path.Combine(stagedDir, ExeName), $"{FinishArgument} \"{installDir.TrimEnd('\\')}\" {self.Id}") { UseShellExecute = false });
    }

    /// <summary>Runs in the new version. Whatever happens, the installed app is started again.</summary>
    public static string? Finish(string installDir, int oldProcessId)
    {
        string? error = null;
        try
        {
            try
            {
                using var old = Process.GetProcessById(oldProcessId);
                if (!old.WaitForExit(30000)) throw new IOException("The old version is still running.");
            }
            catch (ArgumentException) { } // already gone
            string source = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            ReplaceFiles(source, installDir, Path.Combine(Path.GetDirectoryName(source)!, "old"));
        }
        catch (Exception ex) { error = ex.Message; }
        Process.Start(new ProcessStartInfo(Path.Combine(installDir, ExeName)) { UseShellExecute = false, WorkingDirectory = installDir });
        return error;
    }

    /// <summary>Copies every file over, putting the old ones back if any of them fails.</summary>
    public static void ReplaceFiles(string source, string target, string backup)
    {
        if (!File.Exists(Path.Combine(target, ExeName))) throw new DirectoryNotFoundException("The install folder is gone.");
        if (Directory.Exists(backup)) Directory.Delete(backup, true);
        var replaced = new List<string>();
        try
        {
            foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(source.Length + 1);
                string dest = Path.Combine(target, relative);
                string saved = Path.Combine(backup, relative);
                if (File.Exists(dest))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                    File.Copy(dest, saved);
                }
                replaced.Add(relative);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest, overwrite: true);
            }
        }
        catch
        {
            foreach (string relative in replaced)
            {
                string saved = Path.Combine(backup, relative);
                try
                {
                    if (File.Exists(saved)) File.Copy(saved, Path.Combine(target, relative), overwrite: true);
                    else File.Delete(Path.Combine(target, relative));
                }
                catch { }
            }
            throw;
        }
    }

    public static void CleanUp(string updatesDir)
    {
        try { if (Directory.Exists(updatesDir)) Directory.Delete(updatesDir, true); } catch { } // still in use: next start gets it
    }
}

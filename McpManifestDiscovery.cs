using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using McpManifest.Models;

namespace McpManifest;

/// <summary>
/// Result of manifest discovery.
/// </summary>
public sealed class McpDiscoveryResult
{
    /// <summary>The discovered manifest, or null if discovery failed.</summary>
    public McpManifestDocument? Manifest { get; init; }

    /// <summary>Description of where the manifest was found (e.g. "well-known: https://...").</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>Errors encountered during discovery attempts.</summary>
    public List<string> Errors { get; init; } = [];
}

/// <summary>
/// Discovers and resolves mcp-manifest.json files from domains, URLs, or file paths.
/// Implements the mcp-manifest.dev autodiscovery protocol.
/// </summary>
public static partial class McpManifestDiscovery
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Discover a manifest from a domain name, URL, or local file path.
    /// </summary>
    /// <remarks>
    /// Resolution order:
    /// 1. Local file path (if file exists on disk)
    /// 2. Direct URL ending in .json
    /// 3. Well-known URL: {base}/.well-known/mcp-manifest.json
    /// 4. HTML link tag: &lt;link rel="mcp-manifest" href="..."&gt;
    /// </remarks>
    /// <param name="input">A file path, URL, or domain name.</param>
    /// <param name="httpClient">Optional HttpClient instance. A default is created if not provided.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<McpDiscoveryResult> DiscoverAsync(
        string input,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);

        var errors = new List<string>();
        var disposeClient = httpClient is null;
        httpClient ??= new HttpClient { Timeout = DefaultTimeout };

        try
        {
            // Step 1: Local file
            if (File.Exists(input))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(input, cancellationToken).ConfigureAwait(false);
                    var manifest = JsonSerializer.Deserialize<McpManifestDocument>(json, JsonOptions);
                    return new McpDiscoveryResult
                    {
                        Manifest = manifest,
                        Source = $"file: {input}",
                    };
                }
                catch (Exception ex)
                {
                    return new McpDiscoveryResult
                    {
                        Source = $"file: {input}",
                        Errors = [$"Failed to parse: {ex.Message}"],
                    };
                }
            }

            // Step 2: Direct URL ending in .json
            if (input.StartsWith("http", StringComparison.OrdinalIgnoreCase) && input.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var response = await httpClient.GetAsync(input, cancellationToken).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                        var manifest = JsonSerializer.Deserialize<McpManifestDocument>(json, JsonOptions);
                        return new McpDiscoveryResult
                        {
                            Manifest = manifest,
                            Source = $"url: {input}",
                        };
                    }

                    errors.Add($"{input} returned {(int)response.StatusCode}");
                }
                catch (Exception ex)
                {
                    errors.Add($"{input}: {ex.Message}");
                }

                return new McpDiscoveryResult { Source = input, Errors = errors };
            }

            // Step 3: Normalize to base URL
            var baseUrl = input;
            if (!baseUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                baseUrl = $"https://{baseUrl}";
            baseUrl = baseUrl.TrimEnd('/');

            // Step 4: Well-known URL
            var wellKnown = $"{baseUrl}/.well-known/mcp-manifest.json";
            try
            {
                using var response = await httpClient.GetAsync(wellKnown, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    var manifest = JsonSerializer.Deserialize<McpManifestDocument>(json, JsonOptions);
                    return new McpDiscoveryResult
                    {
                        Manifest = manifest,
                        Source = $"well-known: {wellKnown}",
                    };
                }

                errors.Add($"well-known: {(int)response.StatusCode}");
            }
            catch (Exception ex)
            {
                errors.Add($"well-known: {ex.Message}");
            }

            // Step 5: HTML link tag
            try
            {
                using var response = await httpClient.GetAsync(baseUrl, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    var href = ExtractMcpManifestHref(html);

                    if (href is not null)
                    {
                        // Resolve relative URLs
                        if (href.StartsWith('/'))
                            href = $"{baseUrl}{href}";
                        else if (!href.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                            href = $"{baseUrl}/{href}";

                        try
                        {
                            using var manifestResponse = await httpClient.GetAsync(href, cancellationToken).ConfigureAwait(false);
                            if (manifestResponse.IsSuccessStatusCode)
                            {
                                var json = await manifestResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                                var manifest = JsonSerializer.Deserialize<McpManifestDocument>(json, JsonOptions);
                                return new McpDiscoveryResult
                                {
                                    Manifest = manifest,
                                    Source = $"link tag: {href}",
                                };
                            }

                            errors.Add($"link tag href {href}: {(int)manifestResponse.StatusCode}");
                        }
                        catch (Exception ex)
                        {
                            errors.Add($"link tag href {href}: {ex.Message}");
                        }
                    }
                    else
                    {
                        errors.Add("no <link rel=\"mcp-manifest\"> found in HTML");
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add($"HTML fetch: {ex.Message}");
            }

            // Step 6: Discovery failed
            return new McpDiscoveryResult { Source = baseUrl, Errors = errors };
        }
        finally
        {
            if (disposeClient)
                httpClient.Dispose();
        }
    }

    /// <summary>
    /// Check whether a command exists on the system PATH.
    /// Uses "where" on Windows and "which" on Unix-like systems.
    /// </summary>
    /// <param name="command">The command name to check.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True if the command is found on PATH.</returns>
    public static async Task<bool> CheckCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        var isWindows = OperatingSystem.IsWindows();
        var fileName = isWindows ? "where" : "which";

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = command,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
            };

            process.Start();
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Extract the href from a &lt;link rel="mcp-manifest" href="..."&gt; tag in HTML.
    /// </summary>
    internal static string? ExtractMcpManifestHref(string html)
    {
        // Match <link> with rel="mcp-manifest" and href="..." in either order
        var match = LinkRelFirstRegex().Match(html);
        if (!match.Success)
            match = LinkHrefFirstRegex().Match(html);

        return match.Success ? match.Groups[1].Value : null;
    }

    [GeneratedRegex("""<link[^>]+rel\s*=\s*["']mcp-manifest["'][^>]+href\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex LinkRelFirstRegex();

    [GeneratedRegex("""<link[^>]+href\s*=\s*["']([^"']+)["'][^>]+rel\s*=\s*["']mcp-manifest["']""", RegexOptions.IgnoreCase)]
    private static partial Regex LinkHrefFirstRegex();
}

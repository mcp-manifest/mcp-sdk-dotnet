using System.Text.Json;
using System.Text.Json.Serialization;

namespace McpManifest.Models;

/// <summary>
/// Root document for an mcp-manifest.json file.
/// Conforms to the mcp-manifest.dev spec v1.0.
/// </summary>
public sealed class McpManifestDocument
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    [JsonPropertyName("$schema")]
    public string? Schema { get; set; }

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("server")]
    public McpManifestServer Server { get; set; } = new();

    [JsonPropertyName("install")]
    public List<McpManifestInstall> Install { get; set; } = [];

    [JsonPropertyName("transport")]
    public string Transport { get; set; } = string.Empty;

    [JsonPropertyName("endpoint")]
    public string? Endpoint { get; set; }

    [JsonPropertyName("config")]
    public List<McpManifestConfig>? Config { get; set; }

    [JsonPropertyName("scopes")]
    public List<string>? Scopes { get; set; }

    [JsonPropertyName("settings_template")]
    public McpManifestSettingsTemplate? SettingsTemplate { get; set; }

    /// <summary>How clients should handle updates: auto | manual | ask. Default "manual". (T4)</summary>
    [JsonPropertyName("update_policy")]
    public string? UpdatePolicy { get; set; }

    /// <summary>URL to a human-readable changelog displayed during update prompts. (T4)</summary>
    [JsonPropertyName("changelog_url")]
    public string? ChangelogUrl { get; set; }

    /// <summary>Cryptographic publisher signature. (T1)</summary>
    [JsonPropertyName("signature")]
    public McpManifestSignature? Signature { get; set; }

    /// <summary>Vendor extensions; keys MUST start with 'x-'. (T5)</summary>
    [JsonPropertyName("extensions")]
    public Dictionary<string, JsonElement>? Extensions { get; set; }

    /// <summary>
    /// Parse a JSON string into an <see cref="McpManifestDocument"/>.
    /// </summary>
    public static McpManifestDocument Parse(string json)
    {
        return JsonSerializer.Deserialize<McpManifestDocument>(json, JsonOptions)
               ?? throw new JsonException("Deserialized manifest was null.");
    }

    /// <summary>
    /// Load and parse an mcp-manifest.json file from disk.
    /// </summary>
    public static async Task<McpManifestDocument> LoadAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var json = await File.ReadAllTextAsync(filePath, cancellationToken).ConfigureAwait(false);
        return Parse(json);
    }

    /// <summary>
    /// Serialize this document back to JSON.
    /// </summary>
    public string ToJson()
    {
        return JsonSerializer.Serialize(this, JsonOptions);
    }
}

/// <summary>
/// Server metadata block.
/// </summary>
public sealed class McpManifestServer
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("author")]
    public string? Author { get; set; }

    [JsonPropertyName("homepage")]
    public string? Homepage { get; set; }

    [JsonPropertyName("repository")]
    public string? Repository { get; set; }

    [JsonPropertyName("license")]
    public string? License { get; set; }

    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    [JsonPropertyName("keywords")]
    public List<string>? Keywords { get; set; }
}

/// <summary>
/// An installation method for the MCP server.
/// </summary>
public sealed class McpManifestInstall
{
    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;

    [JsonPropertyName("package")]
    public string Package { get; set; } = string.Empty;

    [JsonPropertyName("command")]
    public string Command { get; set; } = string.Empty;

    /// <summary>Explicit registry origin URL. RECOMMENDED for non-default registries. (T2)</summary>
    [JsonPropertyName("registry")]
    public string? Registry { get; set; }

    /// <summary>SHA-256 checksum 'sha256:HEX'. REQUIRED when method='prebuilt-binary'. (T2)</summary>
    [JsonPropertyName("checksum")]
    public string? Checksum { get; set; }

    [JsonPropertyName("priority")]
    public int? Priority { get; set; }
}

/// <summary>
/// A configuration parameter the MCP server accepts.
/// </summary>
public sealed class McpManifestConfig
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("required")]
    public bool? Required { get; set; }

    [JsonPropertyName("default")]
    public JsonElement? Default { get; set; }

    [JsonPropertyName("env_var")]
    public string? EnvVar { get; set; }

    [JsonPropertyName("arg")]
    public string? Arg { get; set; }

    [JsonPropertyName("prompt")]
    public string? Prompt { get; set; }

    [JsonPropertyName("options")]
    public List<string>? Options { get; set; }

    [JsonPropertyName("options_from")]
    public McpManifestOptionsFrom? OptionsFrom { get; set; }

    /// <summary>Intended recipient origin for secrets (e.g., 'api.openai.com'). REQUIRED when type='secret'. (T3)</summary>
    [JsonPropertyName("secret_target")]
    public string? SecretTarget { get; set; }

    /// <summary>URL pattern this secret may be sent to. (T3)</summary>
    [JsonPropertyName("secret_scope_url")]
    public string? SecretScopeUrl { get; set; }
}

/// <summary>
/// Dynamically resolve available config values from a local file.
/// </summary>
public class McpManifestOptionsFrom
{
    /// <summary>Path to a local JSON file. ~ is expanded to the user's home directory.</summary>
    [JsonPropertyName("file")]
    public string File { get; set; } = "";

    /// <summary>JSONPath expression to extract values from the file.</summary>
    [JsonPropertyName("path")]
    public string Path { get; set; } = "";
}

/// <summary>
/// Pre-built template for client MCP server configuration.
/// Variables use ${key} syntax referencing config keys.
/// </summary>
public sealed class McpManifestSettingsTemplate
{
    [JsonPropertyName("command")]
    public string? Command { get; set; }

    [JsonPropertyName("args")]
    public List<string>? Args { get; set; }
}

/// <summary>
/// Cryptographic signature over the canonicalized manifest. (T1)
///
/// The signed payload is the manifest JSON with the <c>signature</c> field removed,
/// canonicalized via RFC 8785 (JCS), then signed with Ed25519.
/// </summary>
public sealed class McpManifestSignature
{
    /// <summary>Currently only 'Ed25519' is defined.</summary>
    [JsonPropertyName("alg")]
    public string Alg { get; set; } = "Ed25519";

    /// <summary>Opaque identifier for the publisher's signing key.</summary>
    [JsonPropertyName("key_id")]
    public string KeyId { get; set; } = string.Empty;

    /// <summary>Base64url-encoded signature (no padding).</summary>
    [JsonPropertyName("value")]
    public string Value { get; set; } = string.Empty;
}

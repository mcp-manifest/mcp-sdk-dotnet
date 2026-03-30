using System.Text.Json;
using System.Text.RegularExpressions;
using McpManifest.Models;

namespace McpManifest;

/// <summary>
/// Result of manifest validation.
/// </summary>
public sealed class ValidationResult
{
    /// <summary>Whether the manifest passed all validation checks.</summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>Validation errors found.</summary>
    public List<string> Errors { get; init; } = [];
}

/// <summary>
/// Validates an <see cref="McpManifestDocument"/> for correctness beyond JSON parsing.
/// Checks required fields, transport/endpoint consistency, duplicate config keys,
/// and settings_template variable references.
/// </summary>
public static partial class McpManifestValidator
{
    private static readonly HashSet<string> ValidVersions = ["0.1"];
    private static readonly HashSet<string> ValidTransports = ["stdio", "sse", "streamable-http"];
    private static readonly HashSet<string> ValidInstallMethods = ["dotnet-tool", "npm", "pip", "cargo", "binary", "docker"];
    private static readonly HashSet<string> ValidConfigTypes = ["string", "boolean", "number", "path", "url", "secret"];
    private static readonly HashSet<string> ValidScopes = ["global", "project", "both"];

    /// <summary>
    /// Validate a manifest document for required fields, semantic consistency, and spec compliance.
    /// </summary>
    /// <param name="manifest">The manifest to validate.</param>
    /// <returns>A <see cref="ValidationResult"/> with any errors found.</returns>
    public static ValidationResult Validate(McpManifestDocument manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var errors = new List<string>();

        // Required root fields
        ValidateRequiredField(errors, manifest.Version, "version");
        ValidateRequiredField(errors, manifest.Transport, "transport");

        if (!string.IsNullOrEmpty(manifest.Version) && !ValidVersions.Contains(manifest.Version))
            errors.Add($"version: unsupported version \"{manifest.Version}\", expected one of: {string.Join(", ", ValidVersions)}");

        if (!string.IsNullOrEmpty(manifest.Transport) && !ValidTransports.Contains(manifest.Transport))
            errors.Add($"transport: unknown transport \"{manifest.Transport}\", expected one of: {string.Join(", ", ValidTransports)}");

        // Server required fields
        if (manifest.Server is null)
        {
            errors.Add("server: required");
        }
        else
        {
            ValidateRequiredField(errors, manifest.Server.Name, "server.name");
            ValidateRequiredField(errors, manifest.Server.DisplayName, "server.displayName");
            ValidateRequiredField(errors, manifest.Server.Description, "server.description");
            ValidateRequiredField(errors, manifest.Server.Version, "server.version");

            // Name pattern: ^[a-z][a-z0-9-]*$
            if (!string.IsNullOrEmpty(manifest.Server.Name) && !ServerNameRegex().IsMatch(manifest.Server.Name))
                errors.Add($"server.name: must match pattern ^[a-z][a-z0-9-]*$ (got \"{manifest.Server.Name}\")");
        }

        // Install required fields
        if (manifest.Install is null || manifest.Install.Count == 0)
        {
            errors.Add("install: at least one installation method is required");
        }
        else
        {
            for (var i = 0; i < manifest.Install.Count; i++)
            {
                var install = manifest.Install[i];
                ValidateRequiredField(errors, install.Method, $"install[{i}].method");
                ValidateRequiredField(errors, install.Package, $"install[{i}].package");
                ValidateRequiredField(errors, install.Command, $"install[{i}].command");

                if (!string.IsNullOrEmpty(install.Method) && !ValidInstallMethods.Contains(install.Method))
                    errors.Add($"install[{i}].method: unknown method \"{install.Method}\", expected one of: {string.Join(", ", ValidInstallMethods)}");
            }
        }

        // Transport requires endpoint for sse/streamable-http
        if (manifest.Transport is "sse" or "streamable-http")
        {
            if (string.IsNullOrEmpty(manifest.Endpoint))
                errors.Add($"transport \"{manifest.Transport}\" requires an \"endpoint\" URL");
        }

        // Config validation
        if (manifest.Config is { Count: > 0 })
        {
            var keys = new HashSet<string>();
            var duplicates = new HashSet<string>();

            for (var i = 0; i < manifest.Config.Count; i++)
            {
                var config = manifest.Config[i];
                ValidateRequiredField(errors, config.Key, $"config[{i}].key");
                ValidateRequiredField(errors, config.Description, $"config[{i}].description");
                ValidateRequiredField(errors, config.Type, $"config[{i}].type");

                if (!string.IsNullOrEmpty(config.Type) && !ValidConfigTypes.Contains(config.Type))
                    errors.Add($"config[{i}].type: unknown type \"{config.Type}\", expected one of: {string.Join(", ", ValidConfigTypes)}");

                if (!string.IsNullOrEmpty(config.Key))
                {
                    if (!keys.Add(config.Key))
                        duplicates.Add(config.Key);
                }
            }

            if (duplicates.Count > 0)
                errors.Add($"duplicate config keys: {string.Join(", ", duplicates)}");
        }

        // Scopes validation
        if (manifest.Scopes is { Count: > 0 })
        {
            for (var i = 0; i < manifest.Scopes.Count; i++)
            {
                if (!ValidScopes.Contains(manifest.Scopes[i]))
                    errors.Add($"scopes[{i}]: unknown scope \"{manifest.Scopes[i]}\", expected one of: {string.Join(", ", ValidScopes)}");
            }
        }

        // Settings template variable references
        if (manifest.SettingsTemplate is not null)
        {
            var templateJson = JsonSerializer.Serialize(manifest.SettingsTemplate);
            var varRefs = TemplateVariableRegex().Matches(templateJson);
            var configKeys = new HashSet<string>(
                (manifest.Config ?? []).Select(c => c.Key));

            foreach (Match varMatch in varRefs)
            {
                var varName = varMatch.Groups[1].Value;
                if (!configKeys.Contains(varName))
                    errors.Add($"settings_template references \"${{{varName}}}\" but no config entry has key \"{varName}\"");
            }
        }

        return new ValidationResult { Errors = errors };
    }

    private static void ValidateRequiredField(List<string> errors, string? value, string fieldName)
    {
        if (string.IsNullOrEmpty(value))
            errors.Add($"{fieldName}: required");
    }

    [GeneratedRegex(@"\$\{([^}]+)\}")]
    private static partial Regex TemplateVariableRegex();

    [GeneratedRegex(@"^[a-z][a-z0-9-]*$")]
    private static partial Regex ServerNameRegex();
}

using System.Text.Json;
using PersonalRAGSystem.Application.Abstractions.Security;

namespace PersonalRAGSystem.Infrastructure.Security;

/// <summary>
/// Persists custom user-defined roles under LocalApplicationData/PersonalRAGSystem/roles.json.
/// </summary>
public sealed class FileRoleCatalogService : IRoleCatalogService
{
    private readonly string _rolesFilePath;

    public FileRoleCatalogService(string? rolesFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(rolesFilePath))
        {
            _rolesFilePath = rolesFilePath;
        }
        else
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var appDir = string.IsNullOrWhiteSpace(localAppData)
                ? AppContext.BaseDirectory
                : Path.Combine(localAppData, "PersonalRAGSystem");
            _rolesFilePath = Path.Combine(appDir, "roles.json");
        }
    }

    public async Task<IReadOnlyList<string>> LoadRolesAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_rolesFilePath))
            return [];

        try
        {
            var json = await File.ReadAllTextAsync(_rolesFilePath, cancellationToken);
            var roles = JsonSerializer.Deserialize<string[]>(json) ?? [];
            return roles
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => r.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return [];
        }
    }

    public async Task SaveRolesAsync(IReadOnlyCollection<string> roles, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roles);

        var dir = Path.GetDirectoryName(_rolesFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var normalized = roles
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var json = JsonSerializer.Serialize(normalized, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(_rolesFilePath, json, cancellationToken);
    }
}

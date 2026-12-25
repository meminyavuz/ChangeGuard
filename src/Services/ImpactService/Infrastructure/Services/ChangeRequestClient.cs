using ChangeGuard.ServiceClients;

namespace ChangeGuard.ImpactService.Infrastructure.Services;

public record ColumnChange(string Name, string Kind);

/// <param name="ColumnChanges">Empty when the asset as a whole changes.</param>
public record ChangeRequestAsset(Guid Id, string Name, string Type, IReadOnlyList<ColumnChange> ColumnChanges);

public record ChangeRequest(Guid Id, IReadOnlyList<ChangeRequestAsset> Assets);

public class ChangeRequestClient(HttpClient http)
{
    /// <summary>Returns null when the change request does not exist or the user cannot see it.</summary>
    public async Task<ChangeRequest?> FindAsync(Guid id, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/change-requests/{id}");
        return await http.SendAsUserAsync<ChangeRequest>(request, accessToken, cancellationToken);
    }
}

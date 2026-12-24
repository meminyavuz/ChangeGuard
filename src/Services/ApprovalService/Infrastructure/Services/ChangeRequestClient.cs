using ChangeGuard.ServiceClients;

namespace ChangeGuard.ApprovalService.Infrastructure.Services;

public record ChangeRequestStatus(string Status)
{
    public bool IsSubmitted => Status == "Submitted";
}

public record ChangeRequest(Guid Id, string Title, Guid OwnerId, string OwnerEmail, string Status)
    : ChangeRequestStatus(Status);

public class ChangeRequestClient(HttpClient http)
{
    /// <summary>Returns null when the change request does not exist or the user cannot see it.</summary>
    public async Task<ChangeRequest?> FindAsync(Guid id, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/change-requests/{id}");
        return await http.SendAsUserAsync<ChangeRequest>(request, accessToken, cancellationToken);
    }

    /// <summary>The same for the token of a program. Returns null when the request was never submitted.</summary>
    public async Task<ChangeRequestStatus?> FindStatusAsync(Guid id, string clientToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/change-requests/{id}/status");
        return await http.SendAsUserAsync<ChangeRequestStatus>(request, clientToken, cancellationToken);
    }
}

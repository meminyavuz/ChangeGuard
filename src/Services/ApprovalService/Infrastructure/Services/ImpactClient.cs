using ChangeGuard.ApprovalService.Domain;
using ChangeGuard.ServiceClients;

namespace ChangeGuard.ApprovalService.Infrastructure.Services;

public class ImpactClient(HttpClient http)
{
    private record ImpactResponse(
        string Risk, int? Score, int AffectedAssetCount, int AffectedTeamCount,
        IReadOnlyList<AffectedAsset> AffectedAssets, IReadOnlyList<MissingAsset> MissingAssets,
        IReadOnlyList<MissingColumn>? MissingColumns, IReadOnlyList<RiskReason>? Reasons);

    /// <summary>Returns null when the change request does not exist or the user cannot see it.</summary>
    public async Task<(RiskLevel Risk, int? Score, ImpactSnapshot Impact)?> AnalyzeAsync(
        Guid changeRequestId, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/change-requests/{changeRequestId}/impact");
        var response = await http.SendAsUserAsync<ImpactResponse>(request, accessToken, cancellationToken);
        if (response is null)
        {
            return null;
        }

        // A risk level this service does not know must not be guessed.
        var risk = Enum.GetValues<RiskLevel>().Where(r => r.ToString() == response.Risk).Select(r => (RiskLevel?)r).SingleOrDefault()
            ?? throw new ServiceUnavailableException($"The Impact Service returned the unknown risk '{response.Risk}'.");

        return (risk, response.Score, new ImpactSnapshot(
            response.AffectedAssetCount, response.AffectedTeamCount, response.AffectedAssets, response.MissingAssets,
            response.MissingColumns, response.Reasons));
    }
}

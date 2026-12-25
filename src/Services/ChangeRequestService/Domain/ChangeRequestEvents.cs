namespace ChangeGuard.ChangeRequestService.Domain;

public record EventAsset(Guid Id, string Name, string Type, IReadOnlyList<ColumnChange> ColumnChanges);

/// <summary>Published as "change-request.submitted" and "change-request.cancelled".</summary>
public record ChangeRequestEvent(Guid ChangeRequestId, string Title, IReadOnlyList<EventAsset> Assets);

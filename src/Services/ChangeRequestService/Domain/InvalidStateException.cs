namespace ChangeGuard.ChangeRequestService.Domain;

/// <summary>The current state of a change request does not allow the operation.</summary>
public class InvalidStateException(string message) : Exception(message);

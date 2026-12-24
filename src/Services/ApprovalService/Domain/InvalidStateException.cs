namespace ChangeGuard.ApprovalService.Domain;

/// <summary>The current state of an approval does not allow the operation.</summary>
public class InvalidStateException(string message) : Exception(message);

namespace ChangeGuard.ImpactService.Infrastructure.Services;

/// <summary>Another service gave no usable answer.</summary>
public class ServiceUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

using System.Security.Claims;

namespace ChangeGuard.Messaging;

/// <summary>Who caused an event. Every event carries it, so that it can be audited.</summary>
/// <param name="Id">Null when the system itself acted.</param>
/// <param name="Name">The email of the user, the name of the program, or "system".</param>
public record EventActor(Guid? Id, string Name)
{
    public static readonly EventActor System = new(null, "system");
}

public static class EventActorExtensions
{
    // A program has a name instead of an email.
    public static EventActor ToEventActor(this ClaimsPrincipal user) =>
        new(Guid.Parse(user.FindFirstValue("sub")!), user.FindFirstValue("email") ?? user.FindFirstValue("name")!);
}

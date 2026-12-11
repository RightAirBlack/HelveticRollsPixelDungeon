namespace HelveticRolls.Core.Events;

public sealed record PlayerInputRequestedEvent(string ActorId, double Time) : IGameEvent;

namespace Cuvara.Netcode.GameObjects.Entities
{
    /// <summary>
    /// Which side of a game event a <see cref="NetworkEntity"/> is on. One event can reach two
    /// entities, and a handler that only wants the victim's number (a damage popup) or only the
    /// attacker's reaction (a swing flash) must be able to tell the two deliveries apart without
    /// comparing ids itself.
    /// </summary>
    public enum GameEventRole
    {
        /// <summary>The entity is the event's target: it took the damage, got the heal, died.</summary>
        Target = 1,

        /// <summary>The entity is the event's source: it caused the damage or the heal.</summary>
        Source = 2,
    }
}

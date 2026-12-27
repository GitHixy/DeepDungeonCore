namespace AutoPalace.Game;

/// <summary>The damage in one of an action's effects.</summary>
public static class ActionDamage
{
    /// <summary>Damage, blocked damage and parried damage.</summary>
    private const byte Plain = 3, Blocked = 5, Parried = 6;

    /// <summary>Set when the damage needs a third byte.</summary>
    private const byte Large = 0x40;

    /// <summary>Set when the effect lands on the attacker: what Vengeance or a counter gives back.</summary>
    private const byte OnAttacker = 0x80;

    public static uint Of(byte type, ushort value, byte high, byte flags)
        => type is not (Plain or Blocked or Parried) || (flags & OnAttacker) != 0 ? 0
            : (flags & Large) != 0 ? value + ((uint)high << 16) : value;
}

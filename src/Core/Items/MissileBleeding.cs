using System.Runtime.CompilerServices;
using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Components;

namespace HelveticRolls.Core.Items;

internal sealed class MissileBleeding : IBuffTickComponent
{
    private sealed class Severity { public float Level; }
    private static readonly ConditionalWeakTable<Buff, Severity> Levels = new();
    private readonly BleedingComponent _ordinaryBleeding = new();

    internal static float? GetLevel(Buff buff) =>
        Levels.TryGetValue(buff, out var severity) ? severity.Level : null;

    internal static void SetLevel(Buff buff, float level)
    {
        var severity = Levels.GetOrCreateValue(buff);
        severity.Level = Math.Max(severity.Level, level);
    }

    public void Tick(Character owner, Buff buff, JsonElement parameters)
    {
        if (!Levels.TryGetValue(buff, out var severity))
        {
            _ordinaryBleeding.Tick(owner, buff, parameters);
            return;
        }

        var rng = owner.Session.Random;
        severity.Level *= 0.5f + 0.25f * (rng.NextFloat() + rng.NextFloat());
        int damage = (int)MathF.Round(severity.Level, MidpointRounding.AwayFromZero);
        if (damage == 0) buff.Detach();
        else owner.Damage(damage, buff.Def.Id);
    }
}

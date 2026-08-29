using Godot;

namespace ProjectQ.Core;

public sealed class RocketConfig
{
    public float Speed { get; set; } = 34.0f;
    public float Radius { get; set; } = 5.2f;
    public int MaxDamage { get; set; } = 105;
    public float Knockback { get; set; } = 19.5f;
    public float SelfDamageScale { get; set; } = 0.38f;
    public float FireCooldown { get; set; } = 0.82f;
    public float Lifetime { get; set; } = 5.0f;
}

public static class RocketRules
{
    public static int SplashDamage(Vector3 explosionPosition, Vector3 targetPosition, string shooterId, string targetId, RocketConfig config)
    {
        var distance = explosionPosition.DistanceTo(targetPosition);
        if (distance > config.Radius)
            return 0;

        var falloff = 1.0f - distance / config.Radius;
        var damage = Mathf.RoundToInt(config.MaxDamage * falloff);
        if (shooterId == targetId)
            damage = Mathf.RoundToInt(damage * config.SelfDamageScale);

        return Mathf.Max(damage, 0);
    }

    public static Vector3 KnockbackImpulse(Vector3 explosionPosition, Vector3 targetPosition, string shooterId, string targetId, RocketConfig config)
    {
        var offset = targetPosition - explosionPosition;
        if (offset.LengthSquared() < 0.001f)
            offset = Vector3.Up;

        var distance = Mathf.Clamp(offset.Length(), 0.1f, config.Radius);
        var falloff = 1.0f - distance / config.Radius;
        var impulse = offset.Normalized() * config.Knockback * Mathf.Max(falloff, 0.15f);
        if (shooterId == targetId)
            impulse *= 1.15f;

        impulse.Y = Mathf.Max(impulse.Y, config.Knockback * 0.28f);
        return impulse;
    }
}

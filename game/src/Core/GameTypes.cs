using Godot;
using System;
using System.Collections.Generic;

namespace ProjectQ.Core;

public enum MatchMode
{
    Offline,
    Host,
    Client
}

public sealed class MatchSettings
{
    public string ServerName { get; set; } = "Project Q Arena";
    public bool IsPrivate { get; set; }
    public int MaxPlayers { get; set; } = 8;
    public int BotCount { get; set; } = 3;
    public int FragLimit { get; set; } = 25;
    public int TimeLimitSeconds { get; set; } = 8 * 60;
    public string RelayUrl { get; set; } = "ws://127.0.0.1:7777";
    public float MouseSensitivity { get; set; } = 0.08f;
    public int WindowWidth { get; set; } = 1280;
    public int WindowHeight { get; set; } = 720;
    public bool Fullscreen { get; set; }
}

public sealed class PlayerCommand
{
    public int Sequence { get; set; }
    public float MoveX { get; set; }
    public float MoveY { get; set; }
    public bool Jump { get; set; }
    public bool Fire { get; set; }
    public float Yaw { get; set; }
    public float Pitch { get; set; }

    public Vector2 MoveVector => new(MoveX, MoveY);
}

public sealed class PlayerSnapshot
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsBot { get; set; }
    public Vec3 Position { get; set; } = new();
    public Vec3 Velocity { get; set; } = new();
    public float Yaw { get; set; }
    public float Pitch { get; set; }
    public int Health { get; set; }
    public int Frags { get; set; }
    public int Deaths { get; set; }
    public bool Alive { get; set; }
}

public sealed class MatchSnapshot
{
    public int Tick { get; set; }
    public float TimeRemaining { get; set; }
    public string WinnerId { get; set; } = "";
    public List<PlayerSnapshot> Players { get; set; } = new();
}

public sealed class WireEnvelope
{
    public string Type { get; set; } = "";
    public string Room { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Payload { get; set; } = "";
}

public sealed class ServerListing
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsPrivate { get; set; }
    public int Players { get; set; }
    public int MaxPlayers { get; set; }
    public int BotCount { get; set; }
    public int FragLimit { get; set; }
    public int TimeLimitSeconds { get; set; }
    public bool CanJoinFromBrowser { get; set; }
}

public sealed class Vec3
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }

    public Vec3()
    {
    }

    public Vec3(Vector3 value)
    {
        X = value.X;
        Y = value.Y;
        Z = value.Z;
    }

    public Vector3 ToVector3() => new(X, Y, Z);
}

public static class AimMath
{
    public static Vector3 DirectionFromAngles(float yaw, float pitch)
    {
        var y = Mathf.DegToRad(yaw);
        var p = Mathf.DegToRad(pitch);
        var forward = new Vector3(
            -Mathf.Sin(y) * Mathf.Cos(p),
            Mathf.Sin(p),
            -Mathf.Cos(y) * Mathf.Cos(p));
        return forward.Normalized();
    }

    public static Vector3 WishDirection(float yaw, Vector2 move)
    {
        var y = Mathf.DegToRad(yaw);
        var forward = new Vector3(-Mathf.Sin(y), 0, -Mathf.Cos(y));
        var right = new Vector3(Mathf.Cos(y), 0, -Mathf.Sin(y));
        var wish = forward * move.Y + right * move.X;
        return wish.LengthSquared() > 0.001f ? wish.Normalized() : Vector3.Zero;
    }

    public static float YawTo(Vector3 from, Vector3 to)
    {
        var dir = to - from;
        return Mathf.RadToDeg(Mathf.Atan2(-dir.X, -dir.Z));
    }

    public static float PitchTo(Vector3 from, Vector3 to)
    {
        var dir = to - from;
        var flat = new Vector2(dir.X, dir.Z).Length();
        return Mathf.RadToDeg(Mathf.Atan2(dir.Y, flat));
    }
}

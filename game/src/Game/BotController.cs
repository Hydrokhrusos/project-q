using Godot;
using ProjectQ.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ProjectQ.Game;

public sealed class BotController
{
    private readonly string _botId;
    private readonly RandomNumberGenerator _rng = new();
    private float _nextJumpTime;
    private float _strafeSign = 1;
    private float _decisionTimer;

    public BotController(string botId)
    {
        _botId = botId;
        _rng.Randomize();
        _strafeSign = _rng.Randf() > 0.5f ? 1 : -1;
    }

    public PlayerCommand Think(ArenaPawn bot, IReadOnlyCollection<ArenaPawn> pawns, int sequence, float elapsed)
    {
        var target = pawns
            .Where(p => p.PlayerId != _botId && p.Alive)
            .OrderBy(p => p.GlobalPosition.DistanceSquaredTo(bot.GlobalPosition))
            .FirstOrDefault();

        _decisionTimer -= elapsed;
        if (_decisionTimer <= 0)
        {
            _decisionTimer = _rng.RandfRange(0.6f, 1.4f);
            _strafeSign *= _rng.Randf() > 0.35f ? 1 : -1;
        }

        var command = new PlayerCommand
        {
            Sequence = sequence,
            Yaw = bot.Yaw,
            Pitch = bot.Pitch
        };

        if (target == null)
        {
            command.MoveY = 1;
            command.MoveX = _strafeSign * 0.5f;
            command.Jump = _rng.Randf() < 0.03f;
            return command;
        }

        var aimAt = target.EyePosition;
        command.Yaw = Mathf.LerpAngle(Mathf.DegToRad(bot.Yaw), Mathf.DegToRad(AimMath.YawTo(bot.EyePosition, aimAt)), 0.18f);
        command.Yaw = Mathf.RadToDeg(command.Yaw);
        command.Pitch = Mathf.Lerp(bot.Pitch, AimMath.PitchTo(bot.EyePosition, aimAt), 0.12f);

        var distance = bot.GlobalPosition.DistanceTo(target.GlobalPosition);
        command.MoveY = distance > 8 ? 1.0f : 0.25f;
        command.MoveX = _strafeSign * (distance < 16 ? 0.9f : 0.35f);

        _nextJumpTime -= elapsed;
        if (_nextJumpTime <= 0 && (target.GlobalPosition.Y > bot.GlobalPosition.Y + 1.2f || _rng.Randf() < 0.25f))
        {
            command.Jump = true;
            _nextJumpTime = _rng.RandfRange(0.55f, 1.4f);
        }

        var aimDirection = AimMath.DirectionFromAngles(command.Yaw, command.Pitch);
        var targetDirection = (target.EyePosition - bot.EyePosition).Normalized();
        var aimDot = aimDirection.Dot(targetDirection);
        command.Fire = distance < 34 && aimDot > 0.965f && bot.CanFire;
        return command;
    }
}

using Godot;

namespace ProjectQ.Core;

public sealed class MotorConfig
{
    public float GroundSpeed { get; set; } = 14.0f;
    public float GroundAcceleration { get; set; } = 80.0f;
    public float AirAcceleration { get; set; } = 24.0f;
    public float AirWishSpeedCap { get; set; } = 1.45f;
    public float MaxHorizontalSpeed { get; set; } = 22.0f;
    public float Friction { get; set; } = 8.0f;
    public float StopSpeed { get; set; } = 2.5f;
    public float Gravity { get; set; } = 28.0f;
    public float JumpSpeed { get; set; } = 8.7f;
    public float MaxFallSpeed { get; set; } = 45.0f;
}

public static class QuakeMotor
{
    public static Vector3 Step(Vector3 velocity, Vector3 wishDirection, bool jumpPressed, bool onGround, float delta, MotorConfig config)
    {
        var horizontalWish = new Vector3(wishDirection.X, 0, wishDirection.Z);
        if (horizontalWish.LengthSquared() > 0.001f)
            horizontalWish = horizontalWish.Normalized();

        if (onGround)
        {
            if (!jumpPressed)
                velocity = ApplyFriction(velocity, delta, config);

            velocity = Accelerate(velocity, horizontalWish, config.GroundSpeed, config.GroundAcceleration, delta);

            if (jumpPressed)
                velocity.Y = config.JumpSpeed;
            else if (velocity.Y < 0)
                velocity.Y = -0.1f;
        }
        else
        {
            velocity = AirAccelerate(velocity, horizontalWish, config.GroundSpeed, config.AirWishSpeedCap, config.AirAcceleration, delta);
            velocity.Y = Mathf.Max(velocity.Y - config.Gravity * delta, -config.MaxFallSpeed);
        }

        return LimitHorizontalSpeed(velocity, config.MaxHorizontalSpeed);
    }

    public static Vector3 ApplyImpulse(Vector3 velocity, Vector3 impulse)
    {
        return velocity + impulse;
    }

    private static Vector3 LimitHorizontalSpeed(Vector3 velocity, float maxSpeed)
    {
        var lateral = new Vector2(velocity.X, velocity.Z);
        var speed = lateral.Length();
        if (speed <= maxSpeed || maxSpeed <= 0)
            return velocity;

        lateral = lateral.Normalized() * maxSpeed;
        return new Vector3(lateral.X, velocity.Y, lateral.Y);
    }

    private static Vector3 ApplyFriction(Vector3 velocity, float delta, MotorConfig config)
    {
        var lateral = new Vector3(velocity.X, 0, velocity.Z);
        var speed = lateral.Length();
        if (speed < 0.001f)
            return new Vector3(0, velocity.Y, 0);

        var control = Mathf.Max(speed, config.StopSpeed);
        var drop = control * config.Friction * delta;
        var newSpeed = Mathf.Max(speed - drop, 0);
        if (!Mathf.IsZeroApprox(newSpeed))
            newSpeed /= speed;

        velocity.X *= newSpeed;
        velocity.Z *= newSpeed;
        return velocity;
    }

    private static Vector3 Accelerate(Vector3 velocity, Vector3 wishDirection, float wishSpeed, float acceleration, float delta)
    {
        if (wishDirection == Vector3.Zero)
            return velocity;

        var currentSpeed = velocity.Dot(wishDirection);
        var addSpeed = wishSpeed - currentSpeed;
        if (addSpeed <= 0)
            return velocity;

        var accelSpeed = acceleration * delta * wishSpeed;
        if (accelSpeed > addSpeed)
            accelSpeed = addSpeed;

        return velocity + wishDirection * accelSpeed;
    }

    private static Vector3 AirAccelerate(Vector3 velocity, Vector3 wishDirection, float wishSpeed, float cap, float acceleration, float delta)
    {
        if (wishDirection == Vector3.Zero)
            return velocity;

        var cappedWishSpeed = Mathf.Min(wishSpeed, cap);
        var currentSpeed = velocity.Dot(wishDirection);
        var addSpeed = cappedWishSpeed - currentSpeed;
        if (addSpeed <= 0)
            return velocity;

        var accelSpeed = acceleration * wishSpeed * delta;
        if (accelSpeed > addSpeed)
            accelSpeed = addSpeed;

        return velocity + wishDirection * accelSpeed;
    }
}

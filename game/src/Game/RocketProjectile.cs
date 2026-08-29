using Godot;
using ProjectQ.Core;

namespace ProjectQ.Game;

public sealed partial class RocketProjectile : Node3D
{
    public string ShooterId { get; private set; } = "";

    private GameWorld? _world;
    private Vector3 _velocity;
    private float _lifeRemaining;
    private RocketConfig _config = new();

    public void Launch(GameWorld world, string shooterId, Vector3 origin, Vector3 direction, RocketConfig config)
    {
        _world = world;
        ShooterId = shooterId;
        GlobalPosition = origin;
        _velocity = direction.Normalized() * config.Speed;
        _lifeRemaining = config.Lifetime;
        _config = config;
        LookAt(origin + direction, Vector3.Up);
        BuildVisual();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_world == null)
            return;

        var dt = (float)delta;
        _lifeRemaining -= dt;
        if (_lifeRemaining <= 0.0f)
        {
            _world.ExplodeRocket(this, GlobalPosition);
            QueueFree();
            return;
        }

        var from = GlobalPosition;
        var to = from + _velocity * dt;
        var query = PhysicsRayQueryParameters3D.Create(from, to);
        query.CollideWithAreas = false;
        query.CollideWithBodies = true;
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count > 0)
        {
            var position = hit["position"].AsVector3();
            _world.ExplodeRocket(this, position);
            QueueFree();
            return;
        }

        GlobalPosition = to;
    }

    private void BuildVisual()
    {
        var body = new MeshInstance3D
        {
            Mesh = new CylinderMesh
            {
                TopRadius = 0.14f,
                BottomRadius = 0.20f,
                Height = 0.75f
            },
            RotationDegrees = new Vector3(90, 0, 0),
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.86f, 0.36f, 0.16f),
                EmissionEnabled = true,
                Emission = new Color(0.95f, 0.30f, 0.12f),
                EmissionEnergyMultiplier = 1.5f
            }
        };
        AddChild(body);

        var light = new OmniLight3D
        {
            LightColor = new Color(1.0f, 0.45f, 0.16f),
            LightEnergy = 1.8f,
            OmniRange = 3.5f
        };
        AddChild(light);
    }
}

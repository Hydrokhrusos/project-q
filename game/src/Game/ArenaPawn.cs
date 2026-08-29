using Godot;
using ProjectQ.Core;

namespace ProjectQ.Game;

public sealed partial class ArenaPawn : CharacterBody3D
{
    public string PlayerId { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public bool IsBot { get; private set; }
    public bool IsLocal { get; private set; }
    public bool Alive { get; private set; } = true;
    public int Health { get; private set; } = 100;
    public int Frags { get; set; }
    public int Deaths { get; set; }
    public float Yaw { get; private set; }
    public float Pitch { get; private set; }
    public float FireCooldown { get; set; }
    public float RespawnTimer { get; private set; }

    private readonly MotorConfig _motorConfig = new();
    private CollisionShape3D? _collision;
    private MeshInstance3D? _bodyMesh;
    private Camera3D? _camera;
    private Node3D? _viewModel;
    private Label3D? _nameLabel;
    private Label3D? _healthLabel;
    private readonly Vector3 _viewModelBasePosition = new(0.34f, -0.28f, -0.72f);
    private float _weaponKick;

    public void Configure(string id, string displayName, bool isBot, bool isLocal, Color color)
    {
        PlayerId = id;
        DisplayName = displayName;
        IsBot = isBot;
        IsLocal = isLocal;
        Name = $"Pawn_{id}";

        _collision = new CollisionShape3D
        {
            Shape = new CapsuleShape3D
            {
                Radius = 0.42f,
                Height = 1.7f
            }
        };
        AddChild(_collision);

        _bodyMesh = new MeshInstance3D
        {
            Mesh = new CapsuleMesh
            {
                Radius = 0.42f,
                Height = 1.7f
            },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = color,
                Roughness = 0.75f
            },
            Visible = !isLocal
        };
        AddChild(_bodyMesh);

        _nameLabel = new Label3D
        {
            Text = displayName,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Position = new Vector3(0, 1.25f, 0),
            Modulate = color,
            Visible = !isLocal
        };
        AddChild(_nameLabel);

        _healthLabel = new Label3D
        {
            Text = "100 HP",
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Position = new Vector3(0, 0.95f, 0),
            Modulate = new Color(0.8f, 1.0f, 0.68f),
            Visible = !isLocal
        };
        AddChild(_healthLabel);

        if (isLocal)
        {
            _camera = new Camera3D
            {
                Current = true,
                Position = new Vector3(0, 0.55f, 0),
                Fov = 92
            };
            AddChild(_camera);

            _viewModel = BuildViewModel();
            _camera.AddChild(_viewModel);
        }
    }

    public override void _Process(double delta)
    {
        if (_viewModel == null)
            return;

        _weaponKick = Mathf.MoveToward(_weaponKick, 0.0f, (float)delta * 8.0f);
        _viewModel.Position = _viewModelBasePosition + new Vector3(0, -0.03f * _weaponKick, 0.10f * _weaponKick);
        _viewModel.RotationDegrees = new Vector3(-2.0f * _weaponKick, -7.0f, 1.5f * _weaponKick);
    }

    public void TeleportTo(Vector3 position)
    {
        Position = position;
        Velocity = Vector3.Zero;
    }

    public void TickTimers(float delta)
    {
        FireCooldown = Mathf.Max(0, FireCooldown - delta);
        if (!Alive)
        {
            RespawnTimer -= delta;
        }
    }

    public void ApplyCommand(PlayerCommand command, float delta)
    {
        if (!Alive)
            return;

        Yaw = command.Yaw;
        Pitch = Mathf.Clamp(command.Pitch, -86.0f, 86.0f);
        RotationDegrees = new Vector3(0, Yaw, 0);
        if (_camera != null)
            _camera.RotationDegrees = new Vector3(Pitch, 0, 0);

        var wishDirection = AimMath.WishDirection(Yaw, command.MoveVector);
        Velocity = QuakeMotor.Step(Velocity, wishDirection, command.Jump, IsOnFloor(), delta, _motorConfig);
        MoveAndSlide();
    }

    public void ApplyImpulse(Vector3 impulse)
    {
        Velocity = QuakeMotor.ApplyImpulse(Velocity, impulse);
    }

    public void TriggerWeaponKick()
    {
        if (IsLocal)
            _weaponKick = 1.0f;
    }

    public bool CanFire => Alive && FireCooldown <= 0.0f;

    public Vector3 EyePosition => GlobalPosition + new Vector3(0, 0.55f, 0);

    public Vector3 AimDirection => AimMath.DirectionFromAngles(Yaw, Pitch);

    public void Damage(int amount, Vector3 impulse)
    {
        if (!Alive || amount <= 0)
            return;

        Health -= amount;
        RefreshLabels();
        ApplyImpulse(impulse);
        if (Health <= 0)
            Kill();
    }

    public void Kill()
    {
        if (!Alive)
            return;

        Alive = false;
        Health = 0;
        Deaths++;
        RespawnTimer = 2.25f;
        Velocity = Vector3.Zero;
        Visible = false;
        CollisionLayer = 0;
        CollisionMask = 0;
        RefreshLabels();
    }

    public bool ReadyToRespawn => !Alive && RespawnTimer <= 0.0f;

    public void Respawn(Vector3 position)
    {
        Alive = true;
        Health = 100;
        Visible = true;
        CollisionLayer = 1;
        CollisionMask = 1;
        TeleportTo(position);
        RefreshLabels();
    }

    public PlayerSnapshot Snapshot()
    {
        return new PlayerSnapshot
        {
            Id = PlayerId,
            Name = DisplayName,
            IsBot = IsBot,
            Position = new Vec3(GlobalPosition),
            Velocity = new Vec3(Velocity),
            Yaw = Yaw,
            Pitch = Pitch,
            Health = Health,
            Frags = Frags,
            Deaths = Deaths,
            Alive = Alive
        };
    }

    public void ApplySnapshot(PlayerSnapshot snapshot)
    {
        DisplayName = snapshot.Name;
        IsBot = snapshot.IsBot;
        GlobalPosition = snapshot.Position.ToVector3();
        Velocity = snapshot.Velocity.ToVector3();
        Yaw = snapshot.Yaw;
        Pitch = snapshot.Pitch;
        Health = snapshot.Health;
        Frags = snapshot.Frags;
        Deaths = snapshot.Deaths;
        Alive = snapshot.Alive;
        RotationDegrees = new Vector3(0, Yaw, 0);
        Visible = Alive || IsLocal;
        RefreshLabels();
    }

    private void RefreshLabels()
    {
        if (_nameLabel != null)
        {
            _nameLabel.Text = DisplayName;
            _nameLabel.Visible = Alive && !IsLocal;
        }

        if (_healthLabel != null)
        {
            _healthLabel.Text = $"{Health} HP";
            _healthLabel.Modulate = Health > 60 ? new Color(0.8f, 1.0f, 0.68f) : Health > 25 ? new Color(1.0f, 0.77f, 0.25f) : new Color(1.0f, 0.24f, 0.18f);
            _healthLabel.Visible = Alive && !IsLocal;
        }
    }

    private Node3D BuildViewModel()
    {
        var root = new Node3D
        {
            Name = "RocketLauncherViewmodel",
            Position = _viewModelBasePosition,
            RotationDegrees = new Vector3(0, -7.0f, 0)
        };

        var bodyMat = CreateViewModelMaterial(new Color(0.17f, 0.18f, 0.19f));
        var metalMat = CreateViewModelMaterial(new Color(0.50f, 0.53f, 0.55f));
        var accentMat = CreateViewModelMaterial(new Color(0.88f, 0.42f, 0.16f));
        var gripMat = CreateViewModelMaterial(new Color(0.08f, 0.09f, 0.10f));

        root.AddChild(ViewModelPart(new BoxMesh { Size = new Vector3(0.34f, 0.22f, 0.56f) }, new Vector3(0, 0, 0), Vector3.Zero, bodyMat));
        root.AddChild(ViewModelPart(new BoxMesh { Size = new Vector3(0.20f, 0.30f, 0.18f) }, new Vector3(0.04f, -0.22f, 0.17f), new Vector3(-10, 0, 0), gripMat));
        root.AddChild(ViewModelPart(new BoxMesh { Size = new Vector3(0.15f, 0.14f, 0.38f) }, new Vector3(-0.17f, 0.02f, -0.08f), Vector3.Zero, metalMat));
        root.AddChild(ViewModelPart(new CylinderMesh { TopRadius = 0.075f, BottomRadius = 0.075f, Height = 0.62f }, new Vector3(0.0f, 0.04f, -0.44f), new Vector3(90, 0, 0), metalMat));
        root.AddChild(ViewModelPart(new CylinderMesh { TopRadius = 0.105f, BottomRadius = 0.105f, Height = 0.10f }, new Vector3(0.0f, 0.04f, -0.79f), new Vector3(90, 0, 0), accentMat));
        root.AddChild(ViewModelPart(new BoxMesh { Size = new Vector3(0.22f, 0.055f, 0.08f) }, new Vector3(0.0f, 0.15f, 0.03f), Vector3.Zero, accentMat));

        root.AddChild(new OmniLight3D
        {
            Name = "ViewmodelLight",
            Position = new Vector3(0.0f, 0.25f, 0.25f),
            LightEnergy = 0.7f,
            OmniRange = 1.8f,
            ShadowEnabled = false
        });

        return root;
    }

    private static MeshInstance3D ViewModelPart(Mesh mesh, Vector3 position, Vector3 rotationDegrees, Material material)
    {
        return new MeshInstance3D
        {
            Mesh = mesh,
            Position = position,
            RotationDegrees = rotationDegrees,
            MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
    }

    private static StandardMaterial3D CreateViewModelMaterial(Color color)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = color,
            Roughness = 0.68f,
            Metallic = 0.05f
        };
    }
}

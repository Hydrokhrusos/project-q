using Godot;
using System.Collections.Generic;

namespace ProjectQ.Map;

public static class ArenaBuilder
{
    public static readonly Vector3 Bounds = new(28.5f, 64.0f, 28.5f);
    public const float BoundsMinY = -12.0f;
    public const float BoundsMaxY = 64.0f;

    public static readonly Vector3[] SpawnPoints =
    {
        new(-18, 3, -18),
        new(18, 3, -18),
        new(-18, 3, 18),
        new(18, 3, 18),
        new(0, 8, -22),
        new(0, 8, 22),
        new(-24, 7, 0),
        new(24, 7, 0)
    };

    public static void Build(Node3D root)
    {
        var floorMat = Material(new Color(0.30f, 0.31f, 0.33f));
        var wallMat = Material(new Color(0.18f, 0.19f, 0.21f));
        var trimMat = Material(new Color(0.72f, 0.42f, 0.24f));
        var jumpMat = Material(new Color(0.36f, 0.50f, 0.62f));

        AddBlock(root, "Floor", new Vector3(58, 2, 58), new Vector3(0, -1, 0), Vector3.Zero, floorMat);
        AddBlock(root, "NorthWall", new Vector3(58, 40, 2), new Vector3(0, 19, -29), Vector3.Zero, wallMat, false);
        AddBlock(root, "SouthWall", new Vector3(58, 40, 2), new Vector3(0, 19, 29), Vector3.Zero, wallMat, false);
        AddBlock(root, "WestWall", new Vector3(2, 40, 58), new Vector3(-29, 19, 0), Vector3.Zero, wallMat, false);
        AddBlock(root, "EastWall", new Vector3(2, 40, 58), new Vector3(29, 19, 0), Vector3.Zero, wallMat, false);

        AddBlock(root, "CenterPlatform", new Vector3(17, 2, 17), new Vector3(0, 4, 0), Vector3.Zero, trimMat);
        AddBlock(root, "UpperNorth", new Vector3(22, 2, 9), new Vector3(0, 7.5f, -20), Vector3.Zero, jumpMat);
        AddBlock(root, "UpperSouth", new Vector3(22, 2, 9), new Vector3(0, 7.5f, 20), Vector3.Zero, jumpMat);
        AddBlock(root, "UpperWest", new Vector3(9, 2, 22), new Vector3(-20, 6.5f, 0), Vector3.Zero, jumpMat);
        AddBlock(root, "UpperEast", new Vector3(9, 2, 22), new Vector3(20, 6.5f, 0), Vector3.Zero, jumpMat);

        AddBlock(root, "RampNorth", new Vector3(10, 1.2f, 18), new Vector3(0, 3.2f, -10), new Vector3(-18, 0, 0), trimMat);
        AddBlock(root, "RampSouth", new Vector3(10, 1.2f, 18), new Vector3(0, 3.2f, 10), new Vector3(18, 0, 0), trimMat);
        AddBlock(root, "RampWest", new Vector3(18, 1.2f, 10), new Vector3(-10, 3.0f, 0), new Vector3(0, 0, 18), trimMat);
        AddBlock(root, "RampEast", new Vector3(18, 1.2f, 10), new Vector3(10, 3.0f, 0), new Vector3(0, 0, -18), trimMat);

        foreach (var x in new[] { -14f, 14f })
        {
            foreach (var z in new[] { -14f, 14f })
                AddBlock(root, "Pillar", new Vector3(3, 9, 3), new Vector3(x, 3.5f, z), Vector3.Zero, wallMat);
        }

        AddBlock(root, "RocketJumpTargetA", new Vector3(8, 1.5f, 8), new Vector3(-22, 11.5f, -22), Vector3.Zero, trimMat);
        AddBlock(root, "RocketJumpTargetB", new Vector3(8, 1.5f, 8), new Vector3(22, 11.5f, 22), Vector3.Zero, trimMat);

        var worldEnv = new WorldEnvironment
        {
            Environment = new Environment
            {
                BackgroundMode = Environment.BGMode.Color,
                BackgroundColor = new Color(0.06f, 0.07f, 0.08f),
                AmbientLightSource = Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.50f, 0.53f, 0.58f),
                AmbientLightEnergy = 1.1f
            }
        };
        root.AddChild(worldEnv);

        var sun = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-72, 35, 0),
            LightEnergy = 3.1f,
            ShadowEnabled = true
        };
        root.AddChild(sun);

        var fill = new OmniLight3D
        {
            Name = "ArenaFillLight",
            Position = new Vector3(0, 24, 0),
            LightColor = new Color(0.72f, 0.78f, 0.88f),
            LightEnergy = 1.9f,
            OmniRange = 62.0f,
            ShadowEnabled = false
        };
        root.AddChild(fill);

        for (var i = 0; i < SpawnPoints.Length; i++)
        {
            AddSpawnMarker(root, SpawnPoints[i], i);
        }
    }

    private static StandardMaterial3D Material(Color color)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = color,
            Roughness = 0.82f,
            Metallic = 0.0f
        };
    }

    private static void AddBlock(Node3D root, string name, Vector3 size, Vector3 position, Vector3 rotationDegrees, Material material, bool castShadow = true)
    {
        var body = new StaticBody3D
        {
            Name = name,
            Position = position,
            RotationDegrees = rotationDegrees
        };

        var shape = new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = size }
        };
        body.AddChild(shape);

        var mesh = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = size },
            MaterialOverride = material,
            CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
        };
        body.AddChild(mesh);
        root.AddChild(body);
    }

    private static void AddSpawnMarker(Node3D root, Vector3 position, int index)
    {
        var marker = new MeshInstance3D
        {
            Name = $"SpawnMarker{index}",
            Position = position + Vector3.Down * 1.35f,
            Mesh = new CylinderMesh
            {
                TopRadius = 0.9f,
                BottomRadius = 0.9f,
                Height = 0.12f
            },
            MaterialOverride = Material(new Color(0.8f, 0.55f, 0.24f))
        };
        root.AddChild(marker);
    }
}

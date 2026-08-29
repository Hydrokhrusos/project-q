using Godot;
using ProjectQ.Core;
using ProjectQ.Map;
using ProjectQ.Net;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace ProjectQ.Game;

public sealed partial class GameWorld : Node3D
{
    public event Action? ExitRequested;
    public event Action<MatchSettings>? SettingsChanged;

    private readonly Dictionary<string, ArenaPawn> _pawns = new();
    private readonly Dictionary<string, BotController> _bots = new();
    private readonly Dictionary<string, PlayerCommand> _remoteCommands = new();
    private readonly RandomNumberGenerator _rng = new();
    private readonly RocketConfig _rocketConfig = new();
    private static readonly Color[] PlayerPalette =
    {
        new(0.18f, 0.68f, 1.0f),
        new(1.0f, 0.42f, 0.20f),
        new(0.48f, 0.92f, 0.36f),
        new(1.0f, 0.86f, 0.22f),
        new(0.86f, 0.42f, 1.0f),
        new(0.22f, 0.95f, 0.78f),
        new(1.0f, 0.28f, 0.42f),
        new(0.62f, 0.70f, 1.0f)
    };

    private Node3D _pawnRoot = new();
    private Node3D _rocketRoot = new();
    private Label _hud = new();
    private Label _score = new();
    private Label _hp = new();
    private Label _speed = new();
    private Label _leader = new();
    private Label _scoreboard = new();
    private PanelContainer _scoreboardPanel = new();
    private PanelContainer _pausePanel = new();
    private PanelContainer _matchEndPanel = new();
    private Label _matchEndLabel = new();
    private SpinBox _pauseSensitivity = new();
    private OptionButton _pauseResolution = new();
    private CheckButton _pauseFullscreen = new();
    private Label _hitMarker = new();
    private ColorRect _damageFlash = new();
    private AudioStreamPlayer _fireAudio = new();
    private AudioStreamPlayer _explosionAudio = new();
    private AudioStreamPlayer _hitAudio = new();
    private AudioStreamPlayer _deathAudio = new();
    private IGameTransport? _transport;
    private MatchSettings _settings = new();
    private MatchMode _mode = MatchMode.Offline;
    private string _localId = "local";
    private float _localYaw;
    private float _localPitch;
    private int _sequence;
    private int _tick;
    private float _timeRemaining;
    private float _snapshotAccumulator;
    private float _hitMarkerTimer;
    private float _damageFlashTimer;
    private float _clientFireCooldown;
    private string _winnerId = "";
    private bool _started;
    private bool _paused;
    private bool _matchEnded;

    public override void _Ready()
    {
        _rng.Randomize();
    }

    public void StartOffline(MatchSettings settings)
    {
        StartBase(settings, MatchMode.Offline, null, "local");
        AddPlayer("local", "You", false, true);
        AddBots(settings.BotCount);
    }

    public void StartHost(MatchSettings settings, IGameTransport transport)
    {
        StartBase(settings, MatchMode.Host, transport, transport.PeerId);
        AddPlayer(transport.PeerId, "Host", false, true);
        AddBots(settings.BotCount);
        transport.PeerJoined += OnPeerJoined;
        transport.PeerLeft += OnPeerLeft;
        transport.MessageReceived += OnTransportMessage;
    }

    public void StartClient(MatchSettings settings, IGameTransport transport)
    {
        StartBase(settings, MatchMode.Client, transport, transport.PeerId);
        AddPlayer(transport.PeerId, "You", false, true);
        transport.MessageReceived += OnTransportMessage;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!_started)
            return;

        if (@event is InputEventKey key && key.Pressed && key.Keycode == Key.Escape)
        {
            TogglePauseMenu();
            return;
        }

        if (!_paused && !_matchEnded && @event is InputEventMouseMotion motion && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            _localYaw -= motion.ScreenRelative.X * _settings.MouseSensitivity;
            _localPitch -= motion.ScreenRelative.Y * _settings.MouseSensitivity;
            _localPitch = Mathf.Clamp(_localPitch, -86.0f, 86.0f);
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!_started)
            return;

        var dt = (float)delta;
        _transport?.Poll();
        _clientFireCooldown = Mathf.Max(0, _clientFireCooldown - dt);
        TickFeedback(dt);

        if (_matchEnded)
        {
            UpdateHud();
            return;
        }

        if (_paused && _mode == MatchMode.Offline)
        {
            UpdateHud();
            return;
        }

        if (_mode == MatchMode.Client)
        {
            SendClientInput();
            UpdateHud();
            return;
        }

        _tick++;
        _timeRemaining = Mathf.Max(0, _timeRemaining - dt);

        TickPawns(dt);
        RecoverOutOfBoundsPlayers();
        CheckMatchEnd();
        SendSnapshots(dt);
        UpdateHud();
    }

    public void ExplodeRocket(RocketProjectile rocket, Vector3 position)
    {
        FlashExplosion(position);
        PlaySound(_explosionAudio);

        foreach (var pawn in _pawns.Values)
        {
            if (!pawn.Alive)
                continue;

            var damage = RocketRules.SplashDamage(position, pawn.GlobalPosition, rocket.ShooterId, pawn.PlayerId, _rocketConfig);
            if (damage <= 0)
                continue;

            var wasAlive = pawn.Alive;
            var impulse = RocketRules.KnockbackImpulse(position, pawn.GlobalPosition, rocket.ShooterId, pawn.PlayerId, _rocketConfig);
            pawn.Damage(damage, impulse);
            if (pawn.PlayerId == _localId)
                ShowDamageFlash();

            if (rocket.ShooterId == _localId && pawn.PlayerId != _localId)
                ShowHitMarker();
            else if (_mode == MatchMode.Host && pawn.PlayerId != rocket.ShooterId)
                _transport?.Send(rocket.ShooterId, "hit", damage.ToString());

            if (wasAlive && !pawn.Alive)
            {
                if (pawn.PlayerId == _localId || rocket.ShooterId == _localId)
                    PlaySound(_deathAudio);
                AwardFrag(rocket.ShooterId, pawn.PlayerId);
            }
        }
    }

    private void StartBase(MatchSettings settings, MatchMode mode, IGameTransport? transport, string localId)
    {
        _settings = settings;
        _mode = mode;
        _transport = transport;
        _localId = string.IsNullOrWhiteSpace(localId) ? "local" : localId;
        _timeRemaining = settings.TimeLimitSeconds;
        _winnerId = "";
        _matchEnded = false;
        _paused = false;
        _started = true;
        Input.MouseMode = Input.MouseModeEnum.Captured;

        ArenaBuilder.Build(this);
        _pawnRoot = new Node3D { Name = "Pawns" };
        _rocketRoot = new Node3D { Name = "Rockets" };
        AddChild(_pawnRoot);
        AddChild(_rocketRoot);
        BuildHud();
        BuildAudio();
    }

    private void BuildHud()
    {
        var layer = new CanvasLayer { Name = "Hud" };
        AddChild(layer);

        _hud = new Label
        {
            Position = new Vector2(16, 12),
            Text = ""
        };
        layer.AddChild(_hud);

        _leader = new Label
        {
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            OffsetLeft = -210,
            OffsetRight = 210,
            OffsetTop = 12,
            OffsetBottom = 44,
            HorizontalAlignment = HorizontalAlignment.Center,
            Text = ""
        };
        layer.AddChild(_leader);

        _hp = new Label
        {
            AnchorTop = 1,
            AnchorBottom = 1,
            OffsetLeft = 28,
            OffsetRight = 280,
            OffsetTop = -86,
            OffsetBottom = -22,
            Text = "100 HP"
        };
        _hp.AddThemeFontSizeOverride("font_size", 38);
        layer.AddChild(_hp);

        _speed = new Label
        {
            AnchorTop = 1,
            AnchorBottom = 1,
            OffsetLeft = 30,
            OffsetRight = 250,
            OffsetTop = -118,
            OffsetBottom = -88,
            Text = ""
        };
        layer.AddChild(_speed);

        _score = new Label
        {
            AnchorLeft = 1,
            AnchorRight = 1,
            OffsetLeft = -300,
            OffsetRight = -24,
            OffsetTop = 18,
            OffsetBottom = 180,
            HorizontalAlignment = HorizontalAlignment.Right,
            Text = ""
        };
        layer.AddChild(_score);

        var crosshair = new Label
        {
            Text = "+",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -8,
            OffsetRight = 8,
            OffsetTop = -10,
            OffsetBottom = 10
        };
        layer.AddChild(crosshair);

        _hitMarker = new Label
        {
            Text = "X",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -16,
            OffsetRight = 16,
            OffsetTop = -18,
            OffsetBottom = 18,
            Modulate = new Color(1, 1, 1, 0)
        };
        _hitMarker.AddThemeFontSizeOverride("font_size", 30);
        layer.AddChild(_hitMarker);

        _damageFlash = new ColorRect
        {
            AnchorRight = 1,
            AnchorBottom = 1,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Color = new Color(0.9f, 0.05f, 0.03f, 0)
        };
        layer.AddChild(_damageFlash);
        _damageFlash.MoveToFront();
        crosshair.MoveToFront();
        _hitMarker.MoveToFront();

        _scoreboardPanel = new PanelContainer
        {
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -250,
            OffsetRight = 250,
            OffsetTop = -210,
            OffsetBottom = 210,
            Visible = false
        };
        layer.AddChild(_scoreboardPanel);

        _scoreboard = new Label
        {
            Text = "",
            VerticalAlignment = VerticalAlignment.Top
        };
        _scoreboard.AddThemeFontSizeOverride("font_size", 18);
        _scoreboardPanel.AddChild(_scoreboard);
        BuildPauseMenu(layer);
        BuildMatchEnd(layer);
    }

    private void BuildPauseMenu(CanvasLayer layer)
    {
        _pausePanel = new PanelContainer
        {
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -230,
            OffsetRight = 230,
            OffsetTop = -230,
            OffsetBottom = 230,
            Visible = false
        };
        layer.AddChild(_pausePanel);

        var box = new VBoxContainer();
        _pausePanel.AddChild(box);
        box.AddChild(new Label { Text = "PAUSED" });

        box.AddChild(new Label { Text = "Mouse sensitivity" });
        _pauseSensitivity = new SpinBox
        {
            MinValue = 0.001,
            MaxValue = 1.0,
            Step = 0.001,
            Value = _settings.MouseSensitivity
        };
        _pauseSensitivity.ValueChanged += value =>
        {
            _settings.MouseSensitivity = (float)value;
            SettingsStore.Save(_settings);
            SettingsChanged?.Invoke(_settings);
        };
        box.AddChild(_pauseSensitivity);

        box.AddChild(new Label { Text = "Resolution" });
        _pauseResolution = new OptionButton();
        foreach (var res in new[] { "1280x720", "1600x900", "1920x1080", "2560x1440" })
            _pauseResolution.AddItem(res);
        _pauseResolution.Selected = ResolutionIndex(_settings.WindowWidth, _settings.WindowHeight);
        _pauseResolution.ItemSelected += _ =>
        {
            var res = SelectedPauseResolution();
            _settings.WindowWidth = res.X;
            _settings.WindowHeight = res.Y;
            SettingsStore.Save(_settings);
            SettingsChanged?.Invoke(_settings);
        };
        box.AddChild(_pauseResolution);

        _pauseFullscreen = new CheckButton
        {
            Text = "Fullscreen",
            ButtonPressed = _settings.Fullscreen
        };
        _pauseFullscreen.Toggled += pressed =>
        {
            _settings.Fullscreen = pressed;
            SettingsStore.Save(_settings);
            SettingsChanged?.Invoke(_settings);
        };
        box.AddChild(_pauseFullscreen);

        var resume = new Button { Text = "Resume" };
        resume.Pressed += TogglePauseMenu;
        box.AddChild(resume);

        var leave = new Button { Text = _mode == MatchMode.Host ? "Close Server And Leave" : "Leave Match" };
        leave.Pressed += () =>
        {
            Input.MouseMode = Input.MouseModeEnum.Visible;
            ExitRequested?.Invoke();
        };
        box.AddChild(leave);

        var quit = new Button { Text = "Quit" };
        quit.Pressed += QuitGame;
        box.AddChild(quit);
    }

    private void BuildMatchEnd(CanvasLayer layer)
    {
        _matchEndPanel = new PanelContainer
        {
            AnchorLeft = 0.5f,
            AnchorRight = 0.5f,
            AnchorTop = 0.5f,
            AnchorBottom = 0.5f,
            OffsetLeft = -260,
            OffsetRight = 260,
            OffsetTop = -170,
            OffsetBottom = 170,
            Visible = false
        };
        layer.AddChild(_matchEndPanel);

        var box = new VBoxContainer();
        _matchEndPanel.AddChild(box);
        _matchEndLabel = new Label
        {
            Text = "",
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _matchEndLabel.AddThemeFontSizeOverride("font_size", 24);
        box.AddChild(_matchEndLabel);

        var leave = new Button { Text = "Return To Main Menu" };
        leave.Pressed += () =>
        {
            Input.MouseMode = Input.MouseModeEnum.Visible;
            ExitRequested?.Invoke();
        };
        box.AddChild(leave);

        var quit = new Button { Text = "Quit" };
        quit.Pressed += QuitGame;
        box.AddChild(quit);
    }

    private void QuitGame()
    {
        _transport?.Close();
        Input.MouseMode = Input.MouseModeEnum.Visible;
        GetTree().Quit();
    }

    private void BuildAudio()
    {
        _fireAudio = AddAudioPlayer(LoadAudio("res://assets/audio/rocket_fire.ogg", Sfx.Fire()), -4);
        _explosionAudio = AddAudioPlayer(LoadAudio("res://assets/audio/rocket_explosion.ogg", Sfx.Explosion()), -9);
        _hitAudio = AddAudioPlayer(LoadAudio("res://assets/audio/hitmarker.ogg", Sfx.Hit()), -7);
        _deathAudio = AddAudioPlayer(LoadAudio("res://assets/audio/death.ogg", Sfx.Death()), -5);
    }

    private AudioStreamPlayer AddAudioPlayer(AudioStream stream, float volumeDb)
    {
        var player = new AudioStreamPlayer
        {
            Stream = stream,
            VolumeDb = volumeDb
        };
        AddChild(player);
        return player;
    }

    private static AudioStream LoadAudio(string path, AudioStream fallback)
    {
        return ResourceLoader.Exists(path) ? ResourceLoader.Load<AudioStream>(path) ?? fallback : fallback;
    }

    private ArenaPawn AddPlayer(string id, string name, bool isBot, bool isLocal)
    {
        if (_pawns.TryGetValue(id, out var existing))
            return existing;

        var visibleSlot = _pawns.Values.Count(p => !p.IsLocal);
        var color = isLocal ? new Color(0.2f, 0.65f, 1.0f) : PlayerPalette[visibleSlot % PlayerPalette.Length];
        var pawn = new ArenaPawn();
        pawn.Configure(id, name, isBot, isLocal, color);
        _pawnRoot.AddChild(pawn);
        pawn.TeleportTo(PickSpawn());
        _pawns[id] = pawn;
        return pawn;
    }

    private void AddBots(int count)
    {
        for (var i = 0; i < count; i++)
        {
            var id = $"bot_{i + 1}";
            AddPlayer(id, $"Bot {i + 1}", true, false);
            _bots[id] = new BotController(id);
        }
    }

    private Vector3 PickSpawn()
    {
        return ArenaBuilder.SpawnPoints[_rng.RandiRange(0, ArenaBuilder.SpawnPoints.Length - 1)];
    }

    private void TickPawns(float dt)
    {
        foreach (var pawn in _pawns.Values)
        {
            pawn.TickTimers(dt);
            if (pawn.ReadyToRespawn)
                pawn.Respawn(PickSpawn());
        }

        if (_pawns.TryGetValue(_localId, out var localPawn))
        {
            var command = _paused ? IdleLocalCommand() : ReadLocalCommand();
            localPawn.ApplyCommand(command, dt);
            TryFire(localPawn, command.Fire);
        }

        foreach (var (id, bot) in _bots)
        {
            if (!_pawns.TryGetValue(id, out var pawn))
                continue;

            var command = bot.Think(pawn, _pawns.Values, ++_sequence, dt);
            pawn.ApplyCommand(command, dt);
            TryFire(pawn, command.Fire);
        }

        foreach (var (id, command) in _remoteCommands.ToArray())
        {
            if (!_pawns.TryGetValue(id, out var pawn))
                continue;

            pawn.ApplyCommand(command, dt);
            TryFire(pawn, command.Fire);
        }
    }

    private void RecoverOutOfBoundsPlayers()
    {
        foreach (var pawn in _pawns.Values)
        {
            if (!pawn.Alive)
                continue;

            var pos = pawn.GlobalPosition;
            if (Mathf.Abs(pos.X) <= ArenaBuilder.Bounds.X &&
                Mathf.Abs(pos.Z) <= ArenaBuilder.Bounds.Z &&
                pos.Y >= ArenaBuilder.BoundsMinY &&
                pos.Y <= ArenaBuilder.BoundsMaxY)
                continue;

            pawn.TeleportTo(PickSpawn());
            if (pawn.PlayerId == _localId)
                ShowDamageFlash();
        }
    }

    private PlayerCommand ReadLocalCommand()
    {
        var move = Vector2.Zero;
        move.Y += Input.GetActionStrength("move_forward");
        move.Y -= Input.GetActionStrength("move_back");
        move.X += Input.GetActionStrength("move_right");
        move.X -= Input.GetActionStrength("move_left");
        if (move.LengthSquared() > 1)
            move = move.Normalized();

        return new PlayerCommand
        {
            Sequence = ++_sequence,
            MoveX = move.X,
            MoveY = move.Y,
            Jump = Input.IsActionPressed("jump"),
            Fire = Input.IsActionPressed("fire"),
            Yaw = _localYaw,
            Pitch = _localPitch
        };
    }

    private PlayerCommand IdleLocalCommand()
    {
        return new PlayerCommand
        {
            Sequence = ++_sequence,
            MoveX = 0,
            MoveY = 0,
            Jump = false,
            Fire = false,
            Yaw = _localYaw,
            Pitch = _localPitch
        };
    }

    private void TryFire(ArenaPawn pawn, bool wantsFire)
    {
        if (!wantsFire || !pawn.CanFire)
            return;

        pawn.FireCooldown = _rocketConfig.FireCooldown;
        if (pawn.PlayerId == _localId)
        {
            PlaySound(_fireAudio);
            pawn.TriggerWeaponKick();
        }
        var rocket = new RocketProjectile();
        _rocketRoot.AddChild(rocket);
        rocket.Launch(this, pawn.PlayerId, pawn.EyePosition + pawn.AimDirection * 0.85f, pawn.AimDirection, _rocketConfig);
    }

    private void AwardFrag(string shooterId, string victimId)
    {
        if (!_pawns.TryGetValue(shooterId, out var shooter))
            return;

        if (shooterId == victimId)
            shooter.Frags = Mathf.Max(0, shooter.Frags - 1);
        else
            shooter.Frags++;
    }

    private void CheckMatchEnd()
    {
        if (!string.IsNullOrEmpty(_winnerId))
            return;

        var winner = _pawns.Values.FirstOrDefault(p => p.Frags >= _settings.FragLimit);
        if (winner != null)
            _winnerId = winner.PlayerId;
        else if (_settings.TimeLimitSeconds > 0 && _timeRemaining <= 0)
            _winnerId = _pawns.Values.OrderByDescending(p => p.Frags).FirstOrDefault()?.PlayerId ?? "";

        if (!string.IsNullOrEmpty(_winnerId))
        {
            EndMatch();
            _transport?.Broadcast("snapshot", JsonSerializer.Serialize(CreateSnapshot()));
        }
    }

    private void SendClientInput()
    {
        if (_transport == null)
            return;

        var command = _paused ? IdleLocalCommand() : ReadLocalCommand();
        if (command.Fire && _clientFireCooldown <= 0)
        {
            _clientFireCooldown = _rocketConfig.FireCooldown;
            PlaySound(_fireAudio);
            if (_pawns.TryGetValue(_localId, out var localPawn))
                localPawn.TriggerWeaponKick();
        }

        var payload = JsonSerializer.Serialize(command);
        _transport.Send(_transport.HostPeerId, "input", payload);
    }

    private void SendSnapshots(float dt)
    {
        if (_transport == null || _mode != MatchMode.Host)
            return;

        _snapshotAccumulator += dt;
        if (_snapshotAccumulator < 0.05f)
            return;

        _snapshotAccumulator = 0;
        var snapshot = CreateSnapshot();
        _transport.Broadcast("snapshot", JsonSerializer.Serialize(snapshot));
    }

    private MatchSnapshot CreateSnapshot()
    {
        return new MatchSnapshot
        {
            Tick = _tick,
            TimeRemaining = _timeRemaining,
            WinnerId = _winnerId,
            Players = _pawns.Values.Select(p => p.Snapshot()).ToList()
        };
    }

    private void OnPeerJoined(string peerId)
    {
        if (_mode != MatchMode.Host || string.IsNullOrWhiteSpace(peerId))
            return;

        AddPlayer(peerId, $"Player {peerId[..Mathf.Min(4, peerId.Length)]}", false, false);
        _transport?.Send(peerId, "snapshot", JsonSerializer.Serialize(CreateSnapshot()));
    }

    private void OnPeerLeft(string peerId)
    {
        if (!_pawns.TryGetValue(peerId, out var pawn))
            return;

        _pawns.Remove(peerId);
        pawn.QueueFree();
    }

    private void OnTransportMessage(string from, string gameType, string payload)
    {
        if (_mode == MatchMode.Host && gameType == "input")
        {
            if (!_pawns.ContainsKey(from))
                AddPlayer(from, $"Player {from[..Mathf.Min(4, from.Length)]}", false, false);

            var command = JsonSerializer.Deserialize<PlayerCommand>(payload);
            if (command != null)
                _remoteCommands[from] = command;
        }
        else if (_mode == MatchMode.Client && gameType == "snapshot")
        {
            var snapshot = JsonSerializer.Deserialize<MatchSnapshot>(payload);
            if (snapshot != null)
                ApplySnapshot(snapshot);
        }
        else if (_mode == MatchMode.Client && gameType == "hit")
        {
            ShowHitMarker();
        }
    }

    private void ApplySnapshot(MatchSnapshot snapshot)
    {
        _tick = snapshot.Tick;
        _timeRemaining = snapshot.TimeRemaining;
        _winnerId = snapshot.WinnerId;

        foreach (var player in snapshot.Players)
        {
            if (!_pawns.TryGetValue(player.Id, out var pawn))
                pawn = AddPlayer(player.Id, player.Name, player.IsBot, player.Id == _localId);

            pawn.ApplySnapshot(player);
        }

        foreach (var id in _pawns.Keys.ToArray())
        {
            if (snapshot.Players.All(p => p.Id != id))
            {
                _pawns[id].QueueFree();
                _pawns.Remove(id);
            }
        }

        if (!string.IsNullOrEmpty(_winnerId))
            EndMatch();
    }

    private void UpdateHud()
    {
        var local = _pawns.TryGetValue(_localId, out var pawn) ? pawn : null;
        var time = TimeSpan.FromSeconds(Mathf.Max(_timeRemaining, 0));
        var room = _transport?.RoomCode ?? "offline";
        var health = local?.Health ?? 0;
        var localFrags = local?.Frags ?? 0;
        var localDeaths = local?.Deaths ?? 0;
        var localSpeed = local == null ? 0 : new Vector2(local.Velocity.X, local.Velocity.Z).Length();

        _hud.Text = $"Room {room}   Time {time.Minutes:00}:{time.Seconds:00}";
        _hp.Text = $"{health} HP";
        _hp.Modulate = health > 60 ? new Color(0.82f, 1.0f, 0.72f) : health > 25 ? new Color(1.0f, 0.78f, 0.34f) : new Color(1.0f, 0.25f, 0.18f);
        _speed.Text = $"{Mathf.RoundToInt(localSpeed)} ups";
        _leader.Text = $"Frags {localFrags}/{_settings.FragLimit}   Deaths {localDeaths}";

        if (!string.IsNullOrEmpty(_winnerId) && _pawns.TryGetValue(_winnerId, out var winner))
            _leader.Text = $"Winner: {winner.DisplayName}";

        var leaders = _pawns.Values
            .OrderByDescending(p => p.Frags)
            .ThenBy(p => p.Deaths)
            .ToList();

        _score.Text = "LEADERS\n" + string.Join("\n", leaders.Take(4).Select(p => $"{p.DisplayName}  {p.Frags}/{p.Deaths}  {p.Health}hp"));
        _scoreboardPanel.Visible = Input.IsActionPressed("scoreboard");
        _scoreboard.Text = "SCOREBOARD\n\nNAME                 FRAGS   DEATHS   HP\n" + string.Join("\n", leaders.Select(p => $"{p.DisplayName,-20} {p.Frags,5} {p.Deaths,7} {p.Health,5}"));
    }

    private void TogglePauseMenu()
    {
        if (_matchEnded)
            return;

        _paused = !_paused;
        _pausePanel.Visible = _paused;
        Input.MouseMode = _paused ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
        _pauseSensitivity.Value = _settings.MouseSensitivity;
        _pauseFullscreen.ButtonPressed = _settings.Fullscreen;
        _pauseResolution.Selected = ResolutionIndex(_settings.WindowWidth, _settings.WindowHeight);
    }

    private void EndMatch()
    {
        if (_matchEnded)
            return;

        _matchEnded = true;
        _paused = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        var winnerName = _pawns.TryGetValue(_winnerId, out var winner) ? winner.DisplayName : "Unknown";
        _matchEndLabel.Text = $"{winnerName} wins\n\n" + string.Join("\n", _pawns.Values
            .OrderByDescending(p => p.Frags)
            .ThenBy(p => p.Deaths)
            .Select(p => $"{p.DisplayName}: {p.Frags} frags / {p.Deaths} deaths"));
        _matchEndPanel.Visible = true;
    }

    private Vector2I SelectedPauseResolution()
    {
        var text = _pauseResolution.GetItemText(_pauseResolution.Selected);
        var parts = text.Split('x');
        if (parts.Length != 2)
            return new Vector2I(1280, 720);

        var width = int.TryParse(parts[0], out var w) ? w : 1280;
        var height = int.TryParse(parts[1], out var h) ? h : 720;
        return new Vector2I(width, height);
    }

    private static int ResolutionIndex(int width, int height)
    {
        return $"{width}x{height}" switch
        {
            "1600x900" => 1,
            "1920x1080" => 2,
            "2560x1440" => 3,
            _ => 0
        };
    }

    private void TickFeedback(float dt)
    {
        if (_hitMarkerTimer > 0)
        {
            _hitMarkerTimer = Mathf.Max(0, _hitMarkerTimer - dt);
            _hitMarker.Modulate = new Color(1, 1, 1, Mathf.Min(_hitMarkerTimer / 0.16f, 1));
        }
        else
        {
            _hitMarker.Modulate = new Color(1, 1, 1, 0);
        }

        if (_damageFlashTimer > 0)
        {
            _damageFlashTimer = Mathf.Max(0, _damageFlashTimer - dt);
            _damageFlash.Color = new Color(0.9f, 0.05f, 0.03f, 0.28f * Mathf.Min(_damageFlashTimer / 0.18f, 1));
        }
        else
        {
            _damageFlash.Color = new Color(0.9f, 0.05f, 0.03f, 0);
        }
    }

    private void ShowHitMarker()
    {
        _hitMarkerTimer = 0.18f;
        _hitMarker.Modulate = Colors.White;
        PlaySound(_hitAudio);
    }

    private void ShowDamageFlash()
    {
        _damageFlashTimer = 0.22f;
    }

    private static void PlaySound(AudioStreamPlayer player)
    {
        var voice = new AudioStreamPlayer
        {
            Stream = player.Stream,
            VolumeDb = player.VolumeDb,
            PitchScale = player.PitchScale
        };
        player.GetParent().AddChild(voice);
        voice.Finished += () => voice.QueueFree();
        voice.Play();
    }

    private void FlashExplosion(Vector3 position)
    {
        var flash = new OmniLight3D
        {
            GlobalPosition = position,
            LightColor = new Color(1.0f, 0.45f, 0.18f),
            LightEnergy = 8.0f,
            OmniRange = 7.0f
        };
        AddChild(flash);
        GetTree().CreateTimer(0.12).Timeout += flash.QueueFree;
    }
}

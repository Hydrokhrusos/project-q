using Godot;
using ProjectQ.Core;
using ProjectQ.Game;
using ProjectQ.Net;
using System.Collections.Generic;
using System.Globalization;

namespace ProjectQ;

public sealed partial class Main : Node
{
    private Control? _menu;
    private GameWorld? _world;
    private LineEdit _serverName = new();
    private LineEdit _relayUrl = new();
    private LineEdit _joinCode = new();
    private CheckButton _privateToggle = new();
    private SpinBox _maxPlayers = new();
    private SpinBox _botCount = new();
    private SpinBox _fragLimit = new();
    private SpinBox _timeLimit = new();
    private SpinBox _sensitivity = new();
    private OptionButton _resolution = new();
    private CheckButton _fullscreen = new();
    private VBoxContainer _serverList = new();
    private Label _status = new();
    private IGameTransport? _browserTransport;
    private MatchSettings _savedSettings = new();

    public override void _Ready()
    {
        EnsureInputMap();
        _savedSettings = SettingsStore.Load();
        ApplyDisplaySettings(_savedSettings);
        ShowMenu("Ready");
    }

    public override void _Process(double delta)
    {
        _browserTransport?.Poll();
    }

    private void ShowMenu(string status)
    {
        Input.MouseMode = Input.MouseModeEnum.Visible;
        _world?.QueueFree();
        _world = null;
        _menu?.QueueFree();

        _menu = new Control
        {
            Name = "MainMenu",
            AnchorRight = 1,
            AnchorBottom = 1
        };
        AddChild(_menu);

        var scroll = new ScrollContainer
        {
            AnchorRight = 1,
            AnchorBottom = 1,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _menu.AddChild(scroll);

        var margin = new MarginContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            OffsetLeft = 36,
            OffsetTop = 28,
            OffsetRight = -36,
            OffsetBottom = -28
        };
        scroll.AddChild(margin);

        var columns = new GridContainer
        {
            Columns = 2,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        margin.AddChild(columns);

        var left = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(360, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        columns.AddChild(left);

        var title = new Label
        {
            Text = "Project Q",
            ThemeTypeVariation = "HeaderLarge"
        };
        left.AddChild(title);

        left.AddChild(new Label { Text = "Oldschool rocket arena prototype" });
        left.AddChild(Spacer(12));

        _serverName = AddLine(left, "Server name", _savedSettings.ServerName);
        _relayUrl = AddLine(left, "Relay URL", _savedSettings.RelayUrl);
        _joinCode = AddLine(left, "Join code", "");

        _privateToggle = new CheckButton { Text = "Listed private server", ButtonPressed = _savedSettings.IsPrivate };
        left.AddChild(_privateToggle);

        _maxPlayers = AddSpin(left, "Max players", 2, 16, _savedSettings.MaxPlayers);
        _botCount = AddSpin(left, "Bots", 0, 7, _savedSettings.BotCount);
        _fragLimit = AddSpin(left, "Frag limit", 5, 100, _savedSettings.FragLimit);
        _timeLimit = AddSpin(left, "Time limit minutes", 0, 60, _savedSettings.TimeLimitSeconds / 60);
        _sensitivity = AddSpin(left, "Mouse sensitivity", 0.001, 1.0, _savedSettings.MouseSensitivity, 0.001);
        _resolution = AddResolutionPicker(left);
        _resolution.Selected = ResolutionIndex(_savedSettings.WindowWidth, _savedSettings.WindowHeight);
        _fullscreen = new CheckButton { Text = "Fullscreen", ButtonPressed = _savedSettings.Fullscreen };
        _fullscreen.Toggled += _ => ApplyDisplaySettings(ReadSettings());
        left.AddChild(_fullscreen);

        left.AddChild(Spacer(10));

        var quick = new Button { Text = "Quick Offline" };
        quick.Pressed += () => StartOffline(ReadSettings());
        left.AddChild(quick);

        var host = new Button { Text = "Host Server" };
        host.Pressed += HostServer;
        left.AddChild(host);

        var join = new Button { Text = "Join Code" };
        join.Pressed += () => JoinServer(_joinCode.Text);
        left.AddChild(join);

        var refresh = new Button { Text = "Refresh Server Browser" };
        refresh.Pressed += RefreshBrowser;
        left.AddChild(refresh);

        var quit = new Button { Text = "Quit" };
        quit.Pressed += () => GetTree().Quit();
        left.AddChild(quit);

        _status = new Label
        {
            Text = status,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        left.AddChild(_status);

        var right = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(360, 360),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        columns.AddChild(right);
        right.AddChild(new Label { Text = "Server Browser" });

        var browserScroll = new ScrollContainer
        {
            Name = "BrowserScroll",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        right.AddChild(browserScroll);
        _serverList = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        browserScroll.AddChild(_serverList);
        AddBrowserPlaceholder("Press refresh to query the relay service.");
    }

    private void StartOffline(MatchSettings settings)
    {
        SaveSettings(settings);
        ApplyDisplaySettings(settings);
        _menu?.QueueFree();
        _menu = null;
        _world = new GameWorld();
        AddChild(_world);
        _world.ExitRequested += () => ShowMenu("Returned from match");
        _world.SettingsChanged += ApplyAndSaveSettings;
        _world.StartOffline(settings);
    }

    private void HostServer()
    {
        var settings = ReadSettings();
        SaveSettings(settings);
        ApplyDisplaySettings(settings);
        _status.Text = "Creating server...";
        var transport = new WebRtcTransport(settings.RelayUrl);
        AddChild((Node)transport);
        transport.StatusChanged += text => _status.Text = text;
        transport.RoomHosted += code =>
        {
            _status.Text = $"Hosted server code {code}";
            _menu?.QueueFree();
            _menu = null;
            _world = new GameWorld();
            AddChild(_world);
            _world.ExitRequested += () =>
            {
                transport.Close();
                ((Node)transport).QueueFree();
                ShowMenu("Server closed");
            };
            _world.SettingsChanged += ApplyAndSaveSettings;
            _world.StartHost(settings, transport);
        };
        transport.HostRoom(settings);
    }

    private void JoinServer(string code)
    {
        code = code.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code))
        {
            _status.Text = "Enter a server code first.";
            return;
        }

        var settings = ReadSettings();
        SaveSettings(settings);
        ApplyDisplaySettings(settings);
        _status.Text = $"Joining {code}...";
        var transport = new WebRtcTransport(settings.RelayUrl);
        AddChild((Node)transport);
        transport.StatusChanged += text => _status.Text = text;
        transport.RoomJoined += joinedCode =>
        {
            _status.Text = $"Joined {joinedCode}";
            _menu?.QueueFree();
            _menu = null;
            _world = new GameWorld();
            AddChild(_world);
            _world.ExitRequested += () =>
            {
                transport.Close();
                ((Node)transport).QueueFree();
                ShowMenu("Disconnected");
            };
            _world.SettingsChanged += ApplyAndSaveSettings;
            _world.StartClient(settings, transport);
        };
        transport.JoinRoom(code);
    }

    private void RefreshBrowser()
    {
        _serverList.QueueFree();
        _serverList = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        if (_menu != null)
        {
            var scroll = _menu.FindChild("BrowserScroll", true, false) as ScrollContainer;
            scroll?.AddChild(_serverList);
        }

        AddBrowserPlaceholder("Loading...");
        var settings = ReadSettings();
        var transport = new WebRtcTransport(settings.RelayUrl);
        AddChild((Node)transport);
        _browserTransport?.Close();
        if (_browserTransport is Node oldBrowserNode)
            oldBrowserNode.QueueFree();
        _browserTransport = transport;
        transport.StatusChanged += text => _status.Text = text;
        transport.ServerListReceived += DrawServerList;
        transport.RequestServerList();
    }

    private void DrawServerList(IReadOnlyList<ServerListing> rooms)
    {
        ClearServerList();
        if (rooms.Count == 0)
        {
            AddBrowserPlaceholder("No servers are registered.");
            return;
        }

        foreach (var room in rooms)
        {
            var row = new HBoxContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            _serverList.AddChild(row);
            var privacy = room.IsPrivate ? "private" : "public";
            var code = room.CanJoinFromBrowser ? room.Code : "code required";
            row.AddChild(new Label
            {
                Text = $"{room.Name}  [{privacy}]  {room.Players}/{room.MaxPlayers}  bots {room.BotCount}  frag {room.FragLimit}  {code}",
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            });

            var join = new Button { Text = room.CanJoinFromBrowser ? "Join" : "Locked" };
            join.Disabled = !room.CanJoinFromBrowser;
            if (room.CanJoinFromBrowser)
            {
                var codeCopy = room.Code;
                join.Pressed += () => JoinServer(codeCopy);
            }
            row.AddChild(join);
        }
    }

    private void ClearServerList()
    {
        foreach (var child in _serverList.GetChildren())
            child.QueueFree();
    }

    private void AddBrowserPlaceholder(string text)
    {
        ClearServerList();
        _serverList.AddChild(new Label { Text = text });
    }

    private MatchSettings ReadSettings()
    {
        return new MatchSettings
        {
            ServerName = string.IsNullOrWhiteSpace(_serverName.Text) ? "Project Q Arena" : _serverName.Text,
            RelayUrl = string.IsNullOrWhiteSpace(_relayUrl.Text) ? "ws://127.0.0.1:7777" : _relayUrl.Text,
            IsPrivate = _privateToggle.ButtonPressed,
            MaxPlayers = (int)_maxPlayers.Value,
            BotCount = (int)_botCount.Value,
            FragLimit = (int)_fragLimit.Value,
            TimeLimitSeconds = (int)_timeLimit.Value * 60,
            MouseSensitivity = (float)_sensitivity.Value,
            WindowWidth = SelectedResolution().X,
            WindowHeight = SelectedResolution().Y,
            Fullscreen = _fullscreen.ButtonPressed
        };
    }

    private void ApplyAndSaveSettings(MatchSettings settings)
    {
        ApplyDisplaySettings(settings);
        SaveSettings(settings);
    }

    private void SaveSettings(MatchSettings settings)
    {
        _savedSettings = SettingsStore.Clone(settings);
        SettingsStore.Save(_savedSettings);
    }

    private static Control Spacer(float height)
    {
        return new Control { CustomMinimumSize = new Vector2(1, height) };
    }

    private static LineEdit AddLine(VBoxContainer parent, string label, string value)
    {
        parent.AddChild(new Label { Text = label });
        var line = new LineEdit { Text = value };
        parent.AddChild(line);
        return line;
    }

    private static SpinBox AddSpin(VBoxContainer parent, string label, double min, double max, double value, double step = 1)
    {
        parent.AddChild(new Label { Text = label });
        var spin = new SpinBox
        {
            MinValue = min,
            MaxValue = max,
            Value = value,
            Step = step
        };
        parent.AddChild(spin);
        return spin;
    }

    private OptionButton AddResolutionPicker(VBoxContainer parent)
    {
        parent.AddChild(new Label { Text = "Resolution" });
        var picker = new OptionButton();
        foreach (var res in new[] { "1280x720", "1600x900", "1920x1080", "2560x1440" })
            picker.AddItem(res);
        picker.Selected = 0;
        picker.ItemSelected += _ => ApplyDisplaySettings(ReadSettings());
        parent.AddChild(picker);
        return picker;
    }

    private Vector2I SelectedResolution()
    {
        var text = _resolution.GetItemText(_resolution.Selected);
        var parts = text.Split('x');
        if (parts.Length != 2)
            return new Vector2I(1280, 720);

        var width = int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) ? w : 1280;
        var height = int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) ? h : 720;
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

    private static void ApplyDisplaySettings(MatchSettings settings)
    {
        DisplayServer.WindowSetMode(settings.Fullscreen ? DisplayServer.WindowMode.Fullscreen : DisplayServer.WindowMode.Windowed);
        if (!settings.Fullscreen)
        {
            DisplayServer.WindowSetSize(new Vector2I(settings.WindowWidth, settings.WindowHeight));
            var screen = DisplayServer.ScreenGetUsableRect();
            DisplayServer.WindowSetPosition(screen.Position + (screen.Size - new Vector2I(settings.WindowWidth, settings.WindowHeight)) / 2);
        }
    }

    private static void EnsureInputMap()
    {
        EnsureAction("move_forward", Key.W);
        EnsureAction("move_back", Key.S);
        EnsureAction("move_left", Key.A);
        EnsureAction("move_right", Key.D);
        EnsureAction("jump", Key.Space);
        EnsureAction("scoreboard", Key.Tab);
        if (!InputMap.HasAction("fire"))
        {
            InputMap.AddAction("fire");
            var mouse = new InputEventMouseButton { ButtonIndex = MouseButton.Left };
            InputMap.ActionAddEvent("fire", mouse);
        }
    }

    private static void EnsureAction(string action, Key key)
    {
        if (!InputMap.HasAction(action))
            InputMap.AddAction(action);

        var ev = new InputEventKey { Keycode = key };
        InputMap.ActionAddEvent(action, ev);
    }
}

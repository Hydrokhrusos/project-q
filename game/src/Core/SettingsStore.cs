using Godot;

namespace ProjectQ.Core;

public static class SettingsStore
{
    private const string Path = "user://settings.cfg";

    public static MatchSettings Load()
    {
        var settings = new MatchSettings();
        var config = new ConfigFile();
        if (config.Load(Path) != Error.Ok)
            return settings;

        settings.ServerName = GetString(config, "match", "server_name", settings.ServerName);
        settings.IsPrivate = GetBool(config, "match", "private", settings.IsPrivate);
        settings.MaxPlayers = GetInt(config, "match", "max_players", settings.MaxPlayers);
        settings.BotCount = GetInt(config, "match", "bot_count", settings.BotCount);
        settings.FragLimit = GetInt(config, "match", "frag_limit", settings.FragLimit);
        settings.TimeLimitSeconds = GetInt(config, "match", "time_limit_seconds", settings.TimeLimitSeconds);
        settings.RelayUrl = GetString(config, "network", "relay_url", settings.RelayUrl);
        settings.MouseSensitivity = GetFloat(config, "video_input", "mouse_sensitivity", settings.MouseSensitivity);
        settings.WindowWidth = GetInt(config, "video_input", "window_width", settings.WindowWidth);
        settings.WindowHeight = GetInt(config, "video_input", "window_height", settings.WindowHeight);
        settings.Fullscreen = GetBool(config, "video_input", "fullscreen", settings.Fullscreen);
        return Clamp(settings);
    }

    public static void Save(MatchSettings settings)
    {
        settings = Clamp(settings);
        var config = new ConfigFile();
        config.SetValue("match", "server_name", settings.ServerName);
        config.SetValue("match", "private", settings.IsPrivate);
        config.SetValue("match", "max_players", settings.MaxPlayers);
        config.SetValue("match", "bot_count", settings.BotCount);
        config.SetValue("match", "frag_limit", settings.FragLimit);
        config.SetValue("match", "time_limit_seconds", settings.TimeLimitSeconds);
        config.SetValue("network", "relay_url", settings.RelayUrl);
        config.SetValue("video_input", "mouse_sensitivity", settings.MouseSensitivity);
        config.SetValue("video_input", "window_width", settings.WindowWidth);
        config.SetValue("video_input", "window_height", settings.WindowHeight);
        config.SetValue("video_input", "fullscreen", settings.Fullscreen);
        config.Save(Path);
    }

    public static MatchSettings Clone(MatchSettings settings)
    {
        return new MatchSettings
        {
            ServerName = settings.ServerName,
            IsPrivate = settings.IsPrivate,
            MaxPlayers = settings.MaxPlayers,
            BotCount = settings.BotCount,
            FragLimit = settings.FragLimit,
            TimeLimitSeconds = settings.TimeLimitSeconds,
            RelayUrl = settings.RelayUrl,
            MouseSensitivity = settings.MouseSensitivity,
            WindowWidth = settings.WindowWidth,
            WindowHeight = settings.WindowHeight,
            Fullscreen = settings.Fullscreen
        };
    }

    private static MatchSettings Clamp(MatchSettings settings)
    {
        settings.MaxPlayers = Mathf.Clamp(settings.MaxPlayers, 2, 16);
        settings.BotCount = Mathf.Clamp(settings.BotCount, 0, 15);
        settings.FragLimit = Mathf.Clamp(settings.FragLimit, 1, 999);
        settings.TimeLimitSeconds = Mathf.Clamp(settings.TimeLimitSeconds, 0, 7200);
        settings.MouseSensitivity = Mathf.Clamp(settings.MouseSensitivity, 0.001f, 1.0f);
        settings.WindowWidth = Mathf.Clamp(settings.WindowWidth, 640, 7680);
        settings.WindowHeight = Mathf.Clamp(settings.WindowHeight, 360, 4320);
        if (string.IsNullOrWhiteSpace(settings.ServerName))
            settings.ServerName = "Project Q Arena";
        if (string.IsNullOrWhiteSpace(settings.RelayUrl))
            settings.RelayUrl = "ws://127.0.0.1:7777";
        return settings;
    }

    private static string GetString(ConfigFile config, string section, string key, string fallback)
    {
        return config.GetValue(section, key, fallback).AsString();
    }

    private static int GetInt(ConfigFile config, string section, string key, int fallback)
    {
        return (int)config.GetValue(section, key, fallback).AsInt64();
    }

    private static float GetFloat(ConfigFile config, string section, string key, float fallback)
    {
        return (float)config.GetValue(section, key, fallback).AsDouble();
    }

    private static bool GetBool(ConfigFile config, string section, string key, bool fallback)
    {
        return config.GetValue(section, key, fallback).AsBool();
    }
}

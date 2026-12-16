using System.Text.Json;
using GoodPixel.Formats;
using GoodPixel.Formats.Json;

namespace GoodPixel.Storage.Settings;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>User preferences. Defaults follow docs/01-product.md. No device permissions or publisher config here.</summary>
public sealed record AppSettings
{
    public const long Megabyte = 1024L * 1024;

    public static readonly IReadOnlyList<long?> QuotaChoices = [100 * Megabyte, 250 * Megabyte, 500 * Megabyte, 1024 * Megabyte, 2048 * Megabyte, null];

    public AppTheme Theme { get; init; } = AppTheme.System;

    public bool SoundEnabled { get; init; } = true;

    public bool HapticsEnabled { get; init; } = true;

    public bool SmartFill { get; init; }

    public bool AutomaticDownloads { get; init; } = true;

    public bool CellularDownloads { get; init; }

    /// <summary>Downloaded-puzzle quota in bytes; null = unlimited.</summary>
    public long? DownloadQuotaBytes { get; init; } = 500 * Megabyte;

    public bool HighContrastGrid { get; init; }
}

public static class SettingsCodec
{
    public static byte[] Write(AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("formatVersion", "1.0");
            w.WriteString("theme", s.Theme.ToString().ToLowerInvariant());
            w.WriteBoolean("sound", s.SoundEnabled);
            w.WriteBoolean("haptics", s.HapticsEnabled);
            w.WriteBoolean("smartFill", s.SmartFill);
            w.WriteBoolean("automaticDownloads", s.AutomaticDownloads);
            w.WriteBoolean("cellularDownloads", s.CellularDownloads);
            if (s.DownloadQuotaBytes is { } q)
            {
                w.WriteNumber("downloadQuotaBytes", q);
            }
            else
            {
                w.WriteNull("downloadQuotaBytes");
            }

            w.WriteBoolean("highContrastGrid", s.HighContrastGrid);
            w.WriteEndObject();
        }

        return ms.ToArray();
    }

    /// <summary>Tolerant reader: unknown or invalid individual values fall back to defaults; malformed JSON throws.</summary>
    public static AppSettings Read(byte[] json)
    {
        using var doc = StrictJson.Parse(json, 64 * 1024);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object)
        {
            throw new FormatValidationException(FormatError.JsonFieldInvalid, "Settings must be an object.");
        }

        var d = new AppSettings();
        bool Bool(string name, bool fallback) =>
            r.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

        var theme = d.Theme;
        if (r.TryGetProperty("theme", out var t) && t.ValueKind == JsonValueKind.String)
        {
            theme = t.GetString() switch
            {
                "light" => AppTheme.Light,
                "dark" => AppTheme.Dark,
                _ => AppTheme.System,
            };
        }

        var quota = d.DownloadQuotaBytes;
        if (r.TryGetProperty("downloadQuotaBytes", out var q))
        {
            if (q.ValueKind == JsonValueKind.Null)
            {
                quota = null;
            }
            else if (q.ValueKind == JsonValueKind.Number && q.TryGetInt64(out var qv) && AppSettings.QuotaChoices.Contains(qv))
            {
                quota = qv;
            }
        }

        return new AppSettings
        {
            Theme = theme,
            SoundEnabled = Bool("sound", d.SoundEnabled),
            HapticsEnabled = Bool("haptics", d.HapticsEnabled),
            SmartFill = Bool("smartFill", d.SmartFill),
            AutomaticDownloads = Bool("automaticDownloads", d.AutomaticDownloads),
            CellularDownloads = Bool("cellularDownloads", d.CellularDownloads),
            DownloadQuotaBytes = quota,
            HighContrastGrid = Bool("highContrastGrid", d.HighContrastGrid),
        };
    }
}

/// <summary>Single shared settings service (Quick Settings and main Settings write through the same instance).</summary>
public sealed class SettingsStore
{
    private readonly string _path;
    private readonly Lock _gate = new();
    private AppSettings _current;

    public SettingsStore(StoragePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = paths.SettingsFile;
        _current = Load(_path);
    }

    public event EventHandler<AppSettings>? Changed;

    public AppSettings Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        AppSettings next;
        lock (_gate)
        {
            next = change(_current);
            if (next == _current)
            {
                return;
            }

            AtomicFile.WriteAllBytes(_path, SettingsCodec.Write(next));
            _current = next;
        }

        Changed?.Invoke(this, next);
    }

    private static AppSettings Load(string path)
    {
        try
        {
            return File.Exists(path) ? SettingsCodec.Read(File.ReadAllBytes(path)) : new AppSettings();
        }
        catch (FormatValidationException)
        {
            return new AppSettings();
        }
        catch (IOException)
        {
            return new AppSettings();
        }
    }
}

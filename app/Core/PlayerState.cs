using System.Diagnostics;
using System.Text.Json;

namespace HtpcPlayer.Core;

public sealed record TrackInfo(
    string Url, string Title, string Artist, string Album, string AlbumArtist,
    string Year, string Genre, string Rating, string TrackNo, bool Favorite, bool Banned = false);

/// <summary>Estado do player, atualizado pelas mensagens do plugin. A posição é interpolada localmente.</summary>
public sealed class PlayerState
{
    public string PlayStateName { get; private set; } = "stopped";
    public double DurationMs { get; private set; }
    public double Volume { get; set; }
    public bool Mute { get; set; }
    public bool Shuffle { get; set; }
    public string Repeat { get; set; } = "none";
    public TrackInfo? Track { get; set; }

    public bool IsPlaying => PlayStateName == "playing";

    private double positionAtStamp;
    private long stamp = Stopwatch.GetTimestamp();

    public double PositionMs
    {
        get
        {
            if (!IsPlaying) return positionAtStamp;
            double elapsed = (Stopwatch.GetTimestamp() - stamp) * 1000.0 / Stopwatch.Frequency;
            double p = positionAtStamp + elapsed;
            return DurationMs > 0 ? Math.Min(p, DurationMs) : p;
        }
    }

    /// <summary>Muda o estado de reprodução na hora (o servidor confirma em seguida), sem perder o ponto da música.</summary>
    public void SetPlayState(string name)
    {
        SetPosition(PositionMs);
        PlayStateName = name;
    }

    public void SetPosition(double ms)
    {
        positionAtStamp = ms;
        stamp = Stopwatch.GetTimestamp();
    }

    public void ApplyState(JsonElement m)
    {
        // A posição é fixada ANTES de mudar o estado de reprodução, para a interpolação partir do ponto certo.
        SetPosition(m.Num("position"));
        PlayStateName = m.Str("play_state") ?? "stopped";
        DurationMs = m.Num("duration");
        Volume = m.Num("volume");
        Mute = m.Bool("mute");
        Shuffle = m.Bool("shuffle");
        Repeat = m.Str("repeat") ?? "none";

        JsonElement? t = m.Obj("track");
        Track = t is JsonElement te
            ? new TrackInfo(
                te.Str("url") ?? "", te.Str("title") ?? "", te.Str("artist") ?? "", te.Str("album") ?? "",
                te.Str("album_artist") ?? "", te.Str("year") ?? "", te.Str("genre") ?? "",
                te.Str("rating") ?? "", te.Str("track_no") ?? "", te.Bool("favorite"), te.Bool("banned"))
            : null;
    }

    public void ApplyPosition(JsonElement m)
    {
        SetPosition(m.Num("position"));
        DurationMs = m.Num("duration", DurationMs);
    }
}

using System.Windows.Media;

namespace HtpcPlayer.Core;

/// <summary>Cor dos corações (favoritos): a cor do tema, a cor do álbum (destaque) ou branco.</summary>
public static class HeartStyle
{
    public static readonly Color Pink = Color.FromRgb(255, 107, 139);

    public static Color Resolve(AppConfig config, Color themeFavorite, Color albumAccent) => config.HeartColor switch
    {
        "album" => albumAccent,
        "white" => Colors.White,
        _ => themeFavorite,
    };

    /// <summary>Coração cheio ou vazio para os menus.</summary>
    public static string Glyph(bool on) => on ? "♥" : "♡";
}

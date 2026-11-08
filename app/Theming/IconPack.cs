using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shapes = System.Windows.Shapes;

namespace HtpcPlayer.Theming;

/// <summary>
/// Um ícone pode ser: vetor (path SVG/WPF em caixa 24x24 — dá para colar o "d" de qualquer conjunto
/// de ícones), glifo de uma fonte de ícones, ou imagem PNG ao lado do icons.json.
/// </summary>
public sealed class IconDef
{
    public string? Path { get; set; }
    public bool? Fill { get; set; }          // padrão: true, ou false quando Stroke = true
    public bool Stroke { get; set; }
    public double StrokeWidth { get; set; } = 2;

    public string? Glyph { get; set; }
    public string? Font { get; set; }

    public string? Image { get; set; }
    public double Scale { get; set; } = 1.0;
}

public sealed class IconPackFile
{
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string License { get; set; } = "";
    public Dictionary<string, IconDef> Icons { get; set; } = new();
}

public sealed class IconPack
{
    public string Folder { get; }
    public IconPackFile File { get; }
    public Dictionary<string, IconDef> Icons { get; }

    private IconPack(string folder, IconPackFile file)
    {
        Folder = folder;
        File = file;
        Icons = new Dictionary<string, IconDef>(file.Icons, StringComparer.OrdinalIgnoreCase);
    }

    public static IconPack? Load(string folder)
    {
        string path = System.IO.Path.Combine(folder, "icons.json");
        if (!System.IO.File.Exists(path)) return null;
        try
        {
            IconPackFile? data = JsonSerializer.Deserialize<IconPackFile>(
                System.IO.File.ReadAllText(path), ThemeService.JsonOptions);
            return data == null ? null : new IconPack(folder, data);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>Procura o ícone em cada pacote, na ordem de prioridade; o que faltar vem do próximo.</summary>
public sealed class IconResolver
{
    private readonly List<IconPack> packs;

    public IconResolver(IEnumerable<IconPack> packs)
    {
        this.packs = packs.ToList();
    }

    public FrameworkElement? Create(string name, double size, Control owner)
    {
        foreach (IconPack pack in packs)
        {
            if (!pack.Icons.TryGetValue(name, out IconDef? def)) continue;
            FrameworkElement? element = Build(pack, def, size, owner);
            if (element != null) return element;
        }
        return null;
    }

    private static FrameworkElement? Build(IconPack pack, IconDef def, double size, Control owner)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(def.Path))
            {
                // "F1" = regra de preenchimento nonzero, como no SVG (o padrão do WPF é even-odd).
                Geometry geometry = Geometry.Parse("F1 " + def.Path);
                Shapes.Path path = new()
                {
                    Data = geometry,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                };

                bool fill = def.Fill ?? !def.Stroke;
                if (fill)
                    BindingOperations.SetBinding(path, Shapes.Shape.FillProperty, new Binding(nameof(Control.Foreground)) { Source = owner });
                if (def.Stroke)
                {
                    BindingOperations.SetBinding(path, Shapes.Shape.StrokeProperty, new Binding(nameof(Control.Foreground)) { Source = owner });
                    path.StrokeThickness = def.StrokeWidth;
                }

                Canvas canvas = new() { Width = 24, Height = 24 };
                canvas.Children.Add(path);
                return new Viewbox { Width = size, Height = size, Child = canvas };
            }

            if (!string.IsNullOrEmpty(def.Glyph))
            {
                return new TextBlock
                {
                    Text = def.Glyph,
                    FontFamily = new FontFamily(def.Font ?? "Segoe MDL2 Assets"),
                    FontSize = size * def.Scale,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
            }

            if (!string.IsNullOrEmpty(def.Image))
            {
                string file = System.IO.Path.Combine(pack.Folder, def.Image);
                if (!System.IO.File.Exists(file)) return null;

                BitmapImage bitmap = new();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(file);
                bitmap.EndInit();
                bitmap.Freeze();
                return new Image { Source = bitmap, Width = size, Height = size };
            }
        }
        catch
        {
            // path inválido ou imagem ilegível: cai para o próximo pacote
        }
        return null;
    }
}

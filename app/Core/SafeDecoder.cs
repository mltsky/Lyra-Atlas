using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace HtpcPlayer.Core;

/// <summary>
/// Decodificação SEGURA de imagens que vêm de fora (fotos de artistas, capas): a leitura é feita por um decodificador GERENCIADO
/// (ImageSharp), então um arquivo defeituoso vira uma exceção comum em vez de derrubar o programa inteiro.
///
/// Antes, os bytes originais iam direto para o decodificador nativo do Windows (WIC), que podia morrer sem aviso com certos JPEGs
/// (principalmente no caminho de redução com DecodePixelWidth). Agora o WIC só enxerga um PNG limpo, de 8 bits e sem perfil de cor,
/// gerado por aqui, na largura final.
/// </summary>
public static class SafeDecoder
{
    /// <summary>Converte qualquer imagem (JPEG, PNG, WebP, GIF, BMP, TIFF...) em um PNG limpo com no máximo <paramref name="maxWidth"/> px de largura.</summary>
    public static byte[] ToCleanPng(byte[] bytes, int maxWidth)
    {
        using Image<Rgba32> image = Image.Load<Rgba32>(bytes);

        // Cabeçalho corrompido costuma virar uma faixa de 1 pixel ou uma imagem sem proporção: recusa
        if (image.Width < 8 || image.Height < 8 || image.Width > 16 * image.Height || image.Height > 16 * image.Width)
            throw new InvalidDataException($"imagem com tamanho inválido ({image.Width}x{image.Height})");

        if (maxWidth > 0 && image.Width > maxWidth)
        {
            int height = Math.Max(1, (int)Math.Round(image.Height * (double)maxWidth / image.Width));
            image.Mutate(context => context.Resize(maxWidth, height));
        }

        // Sem perfis embutidos (cor/EXIF): é o que o gerenciador de cores nativo não precisa interpretar
        image.Metadata.IccProfile = null;
        image.Metadata.ExifProfile = null;
        image.Metadata.XmpProfile = null;

        using MemoryStream output = new();
        image.Save(output, new PngEncoder
        {
            CompressionLevel = PngCompressionLevel.BestSpeed,
            ColorType = PngColorType.RgbWithAlpha,
            BitDepth = PngBitDepth.Bit8,
        });
        return output.ToArray();
    }
}

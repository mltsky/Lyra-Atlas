using System.Globalization;
using System.Text;

namespace HtpcPlayer.Core;

/// <summary>
/// Busca por texto: sem diferença entre maiúsculas e minúsculas, sem acentos e com formas de largura total/meia largura
/// unificadas (ａｂｃ = abc). Todas as palavras digitadas precisam aparecer (em qualquer ordem). Funciona com kanji, hangul, etc.
/// </summary>
public static class SearchText
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        try
        {
            string decomposed = text.Normalize(NormalizationForm.FormKD);
            StringBuilder sb = new(decomposed.Length);
            foreach (char c in decomposed)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;   // tira os acentos
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }
        catch (ArgumentException)
        {
            return text.ToLowerInvariant();   // texto com caracteres inválidos: compara como está
        }
    }

    public static string[] Tokens(string? query) =>
        Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool Matches(string key, string[] tokens)
    {
        foreach (string token in tokens)
            if (!key.Contains(token, StringComparison.Ordinal)) return false;
        return true;
    }
}

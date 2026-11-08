namespace HtpcPlayer.Controls;

/// <summary>Menus com subcategorias (fila, nota, tags, faixa, álbum, artista): o primeiro nível lista as categorias.</summary>
public static class MenuGroups
{
    /// <summary>
    /// Mostra as categorias que têm itens. Com uma só categoria, mostra os itens direto. Cada categoria abre o seu menu,
    /// que termina com "‹ Voltar" para retornar à lista de categorias.
    /// </summary>
    public static void Show(Action<string, IReadOnlyList<PopupItem>> show, string title, IEnumerable<(string Label, List<PopupItem> Items)> groups, string backLabel, bool flattenSingles = true, string kindTitle = "", string headerMode = "item")
    {
        // cabeçalho: o nome do item, só o tipo/categoria, ou nenhum
        string TopTitle() => headerMode == "off" ? "" : headerMode == "kind" ? kindTitle : title;
        string SubTitle(string label) => headerMode == "off" ? "" : headerMode == "kind" ? label : label + "  ·  " + title;

        List<(string Label, List<PopupItem> Items)> filled = groups.Where(g => g.Items.Count > 0).ToList();
        if (filled.Count == 0) return;
        if (filled.Count == 1)
        {
            show(TopTitle(), filled[0].Items);
            return;
        }

        // Categorias com um só item: o item vem direto (sem submenu), DEPOIS das categorias
        List<PopupItem> singles = new();
        if (flattenSingles)
        {
            foreach ((string _, List<PopupItem> groupItems) in filled.Where(g => g.Items.Count == 1)) singles.Add(groupItems[0]);
            filled = filled.Where(g => g.Items.Count > 1).ToList();
            if (filled.Count == 0)
            {
                show(TopTitle(), singles);
                return;
            }
        }

        List<PopupItem> top = new();
        void ShowTop() => show(TopTitle(), top);
        foreach ((string label, List<PopupItem> groupItems) in filled)
        {
            string groupLabel = label;
            List<PopupItem> source = groupItems;
            top.Add(new PopupItem
            {
                Label = groupLabel,
                Value = () => "›",
                IsGroup = true,
                Activate = () =>
                {
                    List<PopupItem> sub = new(source)
                    {
                        new PopupItem { Label = "‹  " + backLabel, Activate = ShowTop, IsBack = true },
                    };
                    show(SubTitle(groupLabel), sub);
                },
            });
        }
        top.AddRange(singles);
        ShowTop();
    }
}

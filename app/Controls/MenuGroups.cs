namespace HtpcPlayer.Controls;

/// <summary>Menus com subcategorias (fila, nota, tags, faixa, álbum, artista): o primeiro nível lista as categorias.</summary>
public static class MenuGroups
{
    /// <summary>
    /// Mostra as categorias que têm itens. Com uma só categoria, mostra os itens direto. Cada categoria abre o seu menu,
    /// que termina com "‹ Voltar" para retornar à lista de categorias.
    /// </summary>
    /// <param name="leading">Items shown first on the top level, outside every category.</param>
    /// <param name="trailing">Items shown last on the top level, outside every category (e.g. "Watch linked Music Video").</param>
    public static void Show(Action<string, IReadOnlyList<PopupItem>> show, string title, IEnumerable<(string Label, List<PopupItem> Items)> groups, string backLabel, bool flattenSingles = true, string kindTitle = "", string headerMode = "item", IReadOnlyList<PopupItem>? leading = null, IReadOnlyList<PopupItem>? trailing = null, string? open = null)
    {
        // cabeçalho: o nome do item, só o tipo/categoria, ou nenhum
        string TopTitle() => headerMode == "off" ? "" : headerMode == "kind" ? kindTitle : title;
        string SubTitle(string label) => headerMode == "off" ? "" : headerMode == "kind" ? label : label + "  ·  " + title;
        List<PopupItem> first = leading?.ToList() ?? new();
        List<PopupItem> last = trailing?.ToList() ?? new();
        List<PopupItem> WithLeading(IEnumerable<PopupItem> rest) => first.Concat(rest).Concat(last).ToList();

        List<(string Label, List<PopupItem> Items)> filled = groups.Where(g => g.Items.Count > 0).ToList();
        if (filled.Count == 0)
        {
            if (first.Count + last.Count > 0) show(TopTitle(), WithLeading(Array.Empty<PopupItem>()));
            return;
        }
        if (filled.Count == 1)
        {
            show(TopTitle(), WithLeading(filled[0].Items));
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
                show(TopTitle(), WithLeading(singles));
                return;
            }
        }

        List<PopupItem> top = new(first);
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
        top.AddRange(last);
        // coming back from one of a category's menus: that category opens again (its "‹ Back" still leads here)
        if (open != null && top.FirstOrDefault(i => i.IsGroup && i.Label == open) is PopupItem again && again.Activate != null) again.Activate();
        else ShowTop();
    }
}

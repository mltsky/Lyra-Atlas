using System;
using System.Collections.Generic;
using System.Globalization;

namespace MusicBeePlugin
{
    // Campos extras: DISCNAME ("Disc"), RELEASETYPE ("Release Type") e LABEL ("Label").
    //
    // A API de plugins do MusicBee não grava uma tag por nome. Ela só enxerga os campos que o
    // MusicBee conhece, incluindo os 16 campos personalizados (Custom1..Custom16). O mapeamento
    // "campo personalizado -> nome da tag em cada formato" (TXXX:DISCNAME no ID3, discname em
    // Vorbis etc.) é feito nas configurações do próprio MusicBee. O plugin só precisa descobrir
    // QUAL slot personalizado corresponde a cada campo.
    public partial class Plugin
    {
        private static readonly string[] ExtraFieldNames = { "disc_name", "release_type", "media_type", "label" };

        // Rótulos (normalizados: minúsculas, sem espaços) que o plugin reconhece automaticamente.
        private static readonly Dictionary<string, string[]> ExtraFieldAliases = new Dictionary<string, string[]>
        {
            { "disc_name", new[] { "disc", "discname", "discsubtitle", "setsubtitle", "discnametag" } },
            { "release_type", new[] { "releasetype", "albumtype", "type", "releasetypetag" } },
            { "media_type", new[] { "mediatype", "media", "mediaformat", "albumformat", "format", "mediatypetag" } },
            { "label", new[] { "label", "recordlabel", "labelname", "labeltag" } }
        };

        private static readonly MetaDataType[] CustomFieldSlots =
        {
            MetaDataType.Custom1, MetaDataType.Custom2, MetaDataType.Custom3, MetaDataType.Custom4,
            MetaDataType.Custom5, MetaDataType.Custom6, MetaDataType.Custom7, MetaDataType.Custom8,
            MetaDataType.Custom9, MetaDataType.Custom10, MetaDataType.Custom11, MetaDataType.Custom12,
            MetaDataType.Custom13, MetaDataType.Custom14, MetaDataType.Custom15, MetaDataType.Custom16
        };

        private readonly Dictionary<string, MetaDataType> extraFields = new Dictionary<string, MetaDataType>();
        private bool extraResolved;

        private static string SlotName(MetaDataType slot)
        {
            return "Custom" + (Array.IndexOf(CustomFieldSlots, slot) + 1);
        }

        private static bool TryParseSlot(string text, out MetaDataType slot)
        {
            slot = MetaDataType.Custom1;
            if (string.IsNullOrEmpty(text)) return false;

            string digits = text.Trim();
            if (digits.StartsWith("custom", StringComparison.OrdinalIgnoreCase)) digits = digits.Substring(6);

            int n;
            if (!int.TryParse(digits.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return false;
            if (n < 1 || n > CustomFieldSlots.Length) return false;

            slot = CustomFieldSlots[n - 1];
            return true;
        }

        private static string Normalize(string s)
        {
            if (s == null) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        private void ResolveExtraFields()
        {
            extraFields.Clear();

            foreach (string name in ExtraFieldNames)
            {
                // 1) mapeamento manual salvo em settings.txt (map.label=Custom5)
                string manual;
                MetaDataType slot;
                if (settings.Mappings.TryGetValue(name, out manual) && TryParseSlot(manual, out slot))
                {
                    extraFields[name] = slot;
                    continue;
                }

                // 2) descoberta automática pelo rótulo do campo personalizado
                foreach (MetaDataType candidate in CustomFieldSlots)
                {
                    string label = null;
                    try { label = mbApiInterface.Setting_GetFieldName(candidate); } catch { }

                    string normalized = Normalize(label);
                    if (normalized.Length > 0 && Array.IndexOf(ExtraFieldAliases[name], normalized) >= 0)
                    {
                        extraFields[name] = candidate;
                        break;
                    }
                }
            }

            extraResolved = true;
            trackFieldsCache = null;
            foreach (string name in ExtraFieldNames)
            {
                MetaDataType found;
                Log("Campo '" + name + "': " + (extraFields.TryGetValue(name, out found) ? SlotName(found) : "NÃO configurado"));
            }
        }

        private IEnumerable<KeyValuePair<string, MetaDataType>> AllEditableFields()
        {
            foreach (KeyValuePair<string, MetaDataType> kv in EditableFields) yield return kv;

            if (!extraResolved) ResolveExtraFields();
            foreach (KeyValuePair<string, MetaDataType> kv in extraFields) yield return kv;
        }

        private bool TryGetField(string name, out MetaDataType field)
        {
            if (EditableFields.TryGetValue(name, out field)) return true;

            if (!extraResolved) ResolveExtraFields();
            return extraFields.TryGetValue(name, out field);
        }

        private MetaDataType FieldOf(string name)
        {
            MetaDataType field;
            if (!TryGetField(name, out field)) throw new Exception(FieldError(name));
            return field;
        }

        private string FieldError(string name)
        {
            return ExtraFieldAliases.ContainsKey(name) ? "field_not_configured:" + name : "unknown_field:" + name;
        }

        private List<string> UnmappedExtraFields()
        {
            if (!extraResolved) ResolveExtraFields();

            List<string> list = new List<string>();
            foreach (string name in ExtraFieldNames)
            {
                if (!extraFields.ContainsKey(name)) list.Add(name);
            }
            return list;
        }

        // ------------------------------------------------------------------
        // Comandos: get_fields e set_field_mapping
        // ------------------------------------------------------------------

        private bool TryHandleFieldCommand(ClientConnection client, Dictionary<string, object> msg, string cmd,
            out bool ok, out string error)
        {
            ok = true;
            error = null;

            switch (cmd)
            {
                case "get_fields":
                    if (GetBool(msg, "refresh") || !extraResolved) ResolveExtraFields();
                    SendFields(client);
                    return true;

                case "set_field_mapping":
                    {
                        string field = GetString(msg, "field");
                        if (field == null || !ExtraFieldAliases.ContainsKey(field)) { ok = false; error = "unknown_field"; return true; }

                        string slotText = GetString(msg, "slot");
                        if (string.IsNullOrEmpty(slotText))
                        {
                            settings.Mappings.Remove(field);
                        }
                        else
                        {
                            MetaDataType slot;
                            if (!TryParseSlot(slotText, out slot)) { ok = false; error = "invalid_slot"; return true; }
                            settings.Mappings[field] = SlotName(slot);
                        }

                        settings.Save();
                        ResolveExtraFields();
                        SendFields(client);
                        return true;
                    }

                default:
                    return false;
            }
        }

        /// <summary>
        /// Os 16 campos personalizados do MusicBee com rótulo e valor atual da faixa. Serve para o app mostrar
        /// o que existe de verdade (e deixar o usuário mapear Disc / Release Type / Label) mesmo quando a
        /// descoberta automática pelo rótulo não encontra nada.
        /// </summary>
        private List<Dictionary<string, object>> BuildCustomSlots(string url)
        {
            if (!extraResolved) ResolveExtraFields();

            List<Dictionary<string, object>> slots = new List<Dictionary<string, object>>();
            foreach (MetaDataType candidate in CustomFieldSlots)
            {
                string label = null;
                string value = null;
                try { label = mbApiInterface.Setting_GetFieldName(candidate); } catch { }
                if (!string.IsNullOrEmpty(url))
                {
                    try { value = mbApiInterface.Library_GetFileTag(url, candidate); } catch { }
                }

                string mappedAs = null;
                foreach (KeyValuePair<string, MetaDataType> kv in extraFields)
                {
                    if (kv.Value == candidate) mappedAs = kv.Key;
                }

                Dictionary<string, object> s = new Dictionary<string, object>();
                s["slot"] = SlotName(candidate);
                s["label"] = label;
                s["value"] = value;
                s["mapped_as"] = mappedAs;
                slots.Add(s);
            }
            return slots;
        }

        private void SendFields(ClientConnection client)
        {
            List<Dictionary<string, object>> fields = new List<Dictionary<string, object>>();

            foreach (string name in EditableFields.Keys)
            {
                Dictionary<string, object> f = new Dictionary<string, object>();
                f["name"] = name;
                f["kind"] = "builtin";
                f["mapped"] = true;
                fields.Add(f);
            }

            foreach (string name in ExtraFieldNames)
            {
                MetaDataType slot;
                bool mapped = extraFields.TryGetValue(name, out slot);

                Dictionary<string, object> f = new Dictionary<string, object>();
                f["name"] = name;
                f["kind"] = "custom";
                f["mapped"] = mapped;
                f["slot"] = mapped ? SlotName(slot) : null;
                fields.Add(f);
            }

            // Lista dos slots personalizados com o nome atual, para o app oferecer um mapeamento manual.
            List<Dictionary<string, object>> slots = new List<Dictionary<string, object>>();
            foreach (MetaDataType candidate in CustomFieldSlots)
            {
                string label = null;
                try { label = mbApiInterface.Setting_GetFieldName(candidate); } catch { }

                Dictionary<string, object> s = new Dictionary<string, object>();
                s["slot"] = SlotName(candidate);
                s["label"] = label;
                slots.Add(s);
            }

            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "fields";
            m["fields"] = fields;
            m["custom_slots"] = slots;
            SendTo(client, m);
        }
    }
}

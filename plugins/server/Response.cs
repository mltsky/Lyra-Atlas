using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace LyraServer;

/// <summary>
/// One element of an answer: its values (attributes in XML), its children (a Node, or a list of them, under a name) and
/// "value" (an element's text in XML). Written as Subsonic's XML or JSON.
/// </summary>
public sealed class Node : Dictionary<string, object?>
{
    /// <summary>Sets a value, leaving out the empty ones (no text, a zero, no date).</summary>
    public Node Put(string key, object? value)
    {
        switch (value)
        {
            case null:
            case string s when s.Length == 0:
            case int i when i == 0:
            case long l when l == 0:
            case double d when d == 0:
                return this;
            case DateTime t when t == DateTime.MinValue:
                return this;
        }
        this[key] = value;
        return this;
    }
}

public static class Response
{
    public const string ApiVersion = "1.16.1";

    public static Node Root(bool ok = true) => new()
    {
        ["status"] = ok ? "ok" : "failed",
        ["version"] = ApiVersion,
        ["type"] = "lyra",
        ["serverVersion"] = "1.0.0",
        ["openSubsonic"] = true,
    };

    public static async Task WriteAsync(HttpContext context, Node root, string format, string callback)
    {
        if (format is "json" or "jsonp")
        {
            using MemoryStream buffer = new();
            using (Utf8JsonWriter w = new(buffer))
            {
                w.WriteStartObject();
                w.WritePropertyName("subsonic-response");
                WriteJson(w, root);
                w.WriteEndObject();
            }
            string json = Encoding.UTF8.GetString(buffer.ToArray());
            if (format == "jsonp" && callback.Length > 0)
            {
                context.Response.ContentType = "text/javascript; charset=utf-8";
                await context.Response.WriteAsync(callback + "(" + json + ");");
                return;
            }
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(json);
            return;
        }
        StringBuilder text = new();
        using (XmlWriter x = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = false, Encoding = Encoding.UTF8 }))
        {
            x.WriteStartElement("subsonic-response", "http://subsonic.org/restapi");
            WriteXml(x, root);
            x.WriteEndElement();
        }
        context.Response.ContentType = "text/xml; charset=utf-8";
        await context.Response.WriteAsync(text.ToString().Replace("encoding=\"utf-16\"", "encoding=\"UTF-8\""));
    }

    private static void WriteJson(Utf8JsonWriter w, Node node)
    {
        w.WriteStartObject();
        foreach ((string key, object? value) in node)
        {
            w.WritePropertyName(key);
            WriteJsonValue(w, value);
        }
        w.WriteEndObject();
    }

    private static void WriteJsonValue(Utf8JsonWriter w, object? value)
    {
        switch (value)
        {
            case null: w.WriteNullValue(); break;
            case Node n: WriteJson(w, n); break;
            case IEnumerable<Node> list:
                w.WriteStartArray();
                foreach (Node n in list) WriteJson(w, n);
                w.WriteEndArray();
                break;
            case int[] numbers:
                w.WriteStartArray();
                foreach (int n in numbers) w.WriteNumberValue(n);
                w.WriteEndArray();
                break;
            case bool b: w.WriteBooleanValue(b); break;
            case int i: w.WriteNumberValue(i); break;
            case long l: w.WriteNumberValue(l); break;
            case double d: w.WriteNumberValue(d); break;
            case DateTime t: w.WriteStringValue(Iso(t)); break;
            default: w.WriteStringValue(value.ToString()); break;
        }
    }

    private static void WriteXml(XmlWriter x, Node node)
    {
        // attributes first (the plain values), then the children, then the text ("value")
        foreach ((string key, object? value) in node)
        {
            if (value is null or Node or IEnumerable<Node> || key == "value") continue;
            if (value is int[]) continue;
            x.WriteAttributeString(key, Scalar(value));
        }
        foreach ((string key, object? value) in node)
        {
            switch (value)
            {
                case Node n:
                    x.WriteStartElement(key);
                    WriteXml(x, n);
                    x.WriteEndElement();
                    break;
                case IEnumerable<Node> list:
                    foreach (Node n in list)
                    {
                        x.WriteStartElement(key);
                        WriteXml(x, n);
                        x.WriteEndElement();
                    }
                    break;
                case int[] numbers:
                    foreach (int n in numbers) x.WriteElementString(key, n.ToString(CultureInfo.InvariantCulture));
                    break;
            }
        }
        if (node.TryGetValue("value", out object? text) && text != null) x.WriteString(Scalar(text));
    }

    private static string Scalar(object value) => value switch
    {
        bool b => b ? "true" : "false",
        double d => d.ToString(CultureInfo.InvariantCulture),
        DateTime t => Iso(t),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    public static string Iso(DateTime t) => t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}

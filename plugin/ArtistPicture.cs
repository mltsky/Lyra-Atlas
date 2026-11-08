using System;
using System.Collections.Generic;
using System.Reflection;

namespace MusicBeePlugin
{
    // Foto de artista que o MusicBee já tem (a mesma que ele mostra), para o app usar quando não achar uma na internet.
    // A assinatura exata de Library_GetArtistPictureUrls muda entre cópias do SDK; por isso a chamada é feita por reflexão
    // e se adapta aos parâmetros (texto = artista, bool = só locais, string[] = resultado).
    public partial class Plugin
    {
        private string[] FindArtistPictureUrls(string artist)
        {
            if (string.IsNullOrEmpty(artist)) return new string[0];
            try
            {
                FieldInfo field = mbApiInterface.GetType().GetField("Library_GetArtistPictureUrls");
                if (field == null) { Log("Library_GetArtistPictureUrls não existe nesta versão da API."); return new string[0]; }

                Delegate callback = field.GetValue(mbApiInterface) as Delegate;
                if (callback == null) return new string[0];

                ParameterInfo[] parameters = callback.GetType().GetMethod("Invoke").GetParameters();
                object[] args = new object[parameters.Length];
                for (int i = 0; i < parameters.Length; i++)
                {
                    Type type = parameters[i].ParameterType;
                    if (type.IsByRef) type = type.GetElementType();

                    if (type == typeof(string)) args[i] = artist;
                    else if (type == typeof(bool)) args[i] = true;            // só imagens locais (não baixa nada)
                    else if (type == typeof(string[])) args[i] = null;
                    else args[i] = type.IsValueType ? Activator.CreateInstance(type) : null;
                }

                callback.DynamicInvoke(args);

                List<string> found = new List<string>();
                foreach (object arg in args)
                {
                    string[] list = arg as string[];
                    if (list == null) continue;
                    foreach (string item in list)
                    {
                        if (!string.IsNullOrEmpty(item)) found.Add(item);
                    }
                }
                Log("Fotos do MusicBee para '" + artist + "': " + found.Count);
                return found.ToArray();
            }
            catch (Exception ex)
            {
                Log("Foto de artista do MusicBee falhou: " + ex.Message);
                return new string[0];
            }
        }
    }
}

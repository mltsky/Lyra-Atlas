using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace MusicBeePlugin
{
    // Item de menu no MusicBee (Ferramentas > "HTPC Bridge: abrir página de teste") que abre a página HTML de teste
    // já conectada a este plugin (porta e token preenchidos).
    public partial class Plugin
    {
        private void RegisterMenu()
        {
            try
            {
                mbApiInterface.MB_AddMenuItem("mnuTools/HTPC Bridge: abrir página de teste", "HTPC Bridge - página de teste", OnOpenTestPage);
                mbApiInterface.MB_AddMenuItem("mnuTools/HTPC Bridge: abrir pasta do log", "HTPC Bridge - pasta do log", (s, e) => OpenLogFolder());
            }
            catch (Exception ex)
            {
                Log("Não foi possível criar o item de menu: " + ex.Message);
            }
        }

        // O log (log.txt) fica na pasta de dados do plugin, que depende da instalação do MusicBee
        // (normal: %AppData%\MusicBee\HtpcBridge; portátil: dentro da pasta do MusicBee). Este atalho abre a pasta certa.
        private void OpenLogFolder()
        {
            try
            {
                Directory.CreateDirectory(dataDir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + dataDir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Pasta do log: " + dataDir + "\n\n" + ex.Message, "HTPC Bridge");
            }
        }

        /// <summary>Lê a página de teste embutida e preenche porta e token. Devolve null se ela não está na DLL.</summary>
        private string BuildTestPageHtml()
        {
            Assembly assembly = typeof(Plugin).Assembly;
            string resource = null;
            foreach (string name in assembly.GetManifestResourceNames())
            {
                if (name.EndsWith("test-client.html", StringComparison.OrdinalIgnoreCase)) { resource = name; break; }
            }
            if (resource == null) return null;

            string html;
            using (Stream stream = assembly.GetManifestResourceStream(resource))
            using (StreamReader reader = new StreamReader(stream, System.Text.Encoding.UTF8))
            {
                html = reader.ReadToEnd();
            }

            string preset = "<script>window.HTPC_PRESET={port:" + settings.Port + ",token:" + json.Serialize(settings.Token) + "};</script>";
            return html.Replace("<!--HTPC_PRESET-->", preset);
        }

        /// <summary>Grava a página já com o token ao lado do bridge.json: abrir o arquivo direto também conecta sozinho.</summary>
        private void WriteTestPageCopy(string folder)
        {
            try
            {
                string html = BuildTestPageHtml();
                if (html == null) return;
                File.WriteAllText(Path.Combine(folder, "test-client.html"), html, new System.Text.UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log("Não consegui gravar a página de teste: " + ex.Message);
            }
        }

        private void OnOpenTestPage(object sender, EventArgs e)
        {
            try
            {
                Assembly assembly = typeof(Plugin).Assembly;
                string resource = null;
                foreach (string name in assembly.GetManifestResourceNames())
                {
                    if (name.EndsWith("test-client.html", StringComparison.OrdinalIgnoreCase)) { resource = name; break; }
                }
                if (resource == null)
                {
                    MessageBox.Show("A página de teste não está embutida nesta versão do plugin.", "HTPC Bridge");
                    return;
                }

                string html;
                using (Stream stream = assembly.GetManifestResourceStream(resource))
                using (StreamReader reader = new StreamReader(stream, System.Text.Encoding.UTF8))
                {
                    html = reader.ReadToEnd();
                }

                // Preenche porta e token: a página conecta sozinha. (O arquivo fica só neste computador.)
                string preset = "<script>window.HTPC_PRESET={port:" + settings.Port + ",token:" + json.Serialize(settings.Token) + "};</script>";
                html = html.Replace("<!--HTPC_PRESET-->", preset);

                Directory.CreateDirectory(dataDir);
                string path = Path.Combine(dataDir, "test-client.html");
                File.WriteAllText(path, html, new System.Text.UTF8Encoding(false));

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(new Uri(path).AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log("Falha ao abrir a página de teste: " + ex);
                MessageBox.Show("Não foi possível abrir a página de teste:\n" + ex.Message, "HTPC Bridge");
            }
        }
    }
}

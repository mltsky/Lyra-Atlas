using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using HtpcPlayer.Core;

namespace HtpcPlayer;

public partial class App : Application
{
    private static Mutex? instanceMutex;

    /// <summary>
    /// Uma execução por vez: se o player já está aberto, os argumentos desta execução (ex.: <c>--toggle-mini</c>) são entregues a ele e esta termina.
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        // opened again by the app itself (after "Restore a backup"): first the old one closes
        foreach (string arg in e.Args)
            if (arg.StartsWith("--wait-pid=", StringComparison.OrdinalIgnoreCase) && int.TryParse(arg[11..], out int pid))
            {
                try { using System.Diagnostics.Process old = System.Diagnostics.Process.GetProcessById(pid); old.WaitForExit(30000); }
                catch { /* already closed */ }
            }
        instanceMutex = new Mutex(true, AppMode.Id + ".SingleInstance", out bool first);
        if (!first)
        {
            // (Explorer opening several songs starts one Lyra per song, all at once: the first is still starting and not
            // listening yet, so the others keep trying a while before giving up)
            bool sent = false;
            for (int attempt = 0; attempt < 10 && !sent; attempt++) sent = SingleInstance.Send(e.Args, 1500);
            if (sent)
            {
                Shutdown(0);
                return;
            }
        }
        // a restore asked for: done now, before the settings and the library are read
        if (!AppMode.Movies) LibraryBackup.ApplyPending();
        base.OnStartup(e);
    }

    public App()
    {
        // Erros na interface: registra, avisa e deixa o programa continuar (em vez de fechar de repente)
        DispatcherUnhandledException += (_, e) =>
        {
            CrashLog.Write("interface", e.Exception);
            e.Handled = true;
            CrashLog.NotifyOnce(e.Exception);
        };

        // Erros fora da interface: o .NET vai encerrar o programa, mas antes o motivo fica gravado
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write("fatal", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write("tarefa", e.Exception);
            e.SetObserved();
        };

        // Renderização por software (Configurações → Avançado): precisa valer ANTES da primeira janela, por isso lê só esse campo do
        // config.json aqui (sem criar o arquivo nem mexer nas outras configurações).
        try
        {
            if (File.Exists(AppConfig.ConfigPath))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(AppConfig.ConfigPath));
                foreach (JsonProperty property in doc.RootElement.EnumerateObject())
                {
                    if (property.Name.Equals("softwareRendering", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.True)
                    {
                        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                        CrashLog.Mark("renderização por software ligada");
                    }
                }
            }
        }
        catch
        {
            // config ilegível: segue com o modo automático
        }

        // Uma única vez: solta as fotos que o antigo sistema de quarentena bloqueou por engano (os travamentos daquela época eram um laço
        // infinito no fundo do artista, não imagens ruins) e apaga os registros "não achou" feitos enquanto o download estava bloqueado.
        try
        {
            string flag = Path.Combine(AppConfig.DataDir, "quarantine_released.flag");
            if (!File.Exists(flag))
            {
                ImageGuard.ReleaseQuarantine();
                ArtistService.RepairNegativeCache();
                Directory.CreateDirectory(AppConfig.DataDir);
                File.WriteAllText(flag, DateTime.Now.ToString("O"));
                CrashLog.Mark("quarentena liberada (limpeza única)");
            }
        }
        catch
        {
            // sem permissão de escrita: tenta de novo na próxima abertura
        }
        // (which build this is: the version, and when its program was made — to tell builds of one version apart)
        string built = "";
        try { built = File.GetLastWriteTime(Environment.ProcessPath ?? typeof(App).Assembly.Location).ToString("yyyy-MM-dd HH:mm"); } catch { /* unknown */ }
        // (the name spelled out: inside App, "MainWindow" is the window property; and "::" can't go inside {} in $"…")
        string version = global::HtpcPlayer.MainWindow.BuildId;
        CrashLog.Mark($"início · {version} · build {built}");
    }
}

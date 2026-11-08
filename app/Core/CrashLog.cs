using System.IO;
using System.Windows;

namespace HtpcPlayer.Core;

/// <summary>
/// Registra erros inesperados em %AppData%\HtpcPlayer\crash.log (com a pilha de chamadas completa) em vez de o programa
/// simplesmente sumir. A pasta abre em Configurações → Avançado → "Abrir a pasta de dados".
/// </summary>
public static class CrashLog
{
    private static readonly object Gate = new();
    private static bool notified;

    public static string Path_ => System.IO.Path.Combine(AppConfig.DataDir, "crash.log");

    /// <summary>Rastro (migalhas de pão) de por onde o programa passou: se ele morrer sem deixar erro, a última linha mostra onde.</summary>
    public static string TracePath => System.IO.Path.Combine(AppConfig.DataDir, "trace.log");

    public static void Mark(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppConfig.DataDir);
                if (File.Exists(TracePath) && new FileInfo(TracePath).Length > 200_000) File.Delete(TracePath);
                File.AppendAllText(TracePath, $"{DateTime.Now:HH:mm:ss.fff} {text}{Environment.NewLine}");
            }
        }
        catch
        {
            // o rastro nunca pode causar um erro
        }
    }

    public static void Write(string where, Exception? exception)
    {
        if (exception == null) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppConfig.DataDir);
                if (File.Exists(Path_) && new FileInfo(Path_).Length > 500_000) File.Delete(Path_);
                File.AppendAllText(Path_,
                    $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] ===={Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
            }
        }
        catch
        {
            // não há mais nada a fazer se nem o log funciona
        }
    }

    /// <summary>Avisa uma vez por sessão (para não encher a tela se o mesmo erro se repetir).</summary>
    public static void NotifyOnce(Exception exception)
    {
        if (notified) return;
        notified = true;
        try
        {
            MessageBox.Show(
                "Ocorreu um erro inesperado, mas o programa continua aberto.\n\n" + exception.GetType().Name + ": " + exception.Message +
                "\n\nOs detalhes foram gravados em:\n" + Path_ + "\n\nEnvie esse arquivo para o suporte.",
                "HTPC Player", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch
        {
            // sem janela disponível
        }
    }
}

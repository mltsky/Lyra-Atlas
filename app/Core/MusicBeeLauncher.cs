using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HtpcPlayer.Core;

/// <summary>Localiza e abre o MusicBee (minimizado ou escondido) quando ele ainda não está rodando.</summary>
public static class MusicBeeLauncher
{
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    private const int SwHide = 0;
    private const int SwShowMinNoActive = 7;

    public static bool IsRunning()
    {
        try { return Process.GetProcessesByName("MusicBee").Length > 0; }
        catch { return false; }
    }

    /// <summary>Caminho configurado, ou os locais de instalação padrão. Null se não achar.</summary>
    public static string? FindExecutable(string configured)
    {
        List<string> candidates = new();
        if (!string.IsNullOrWhiteSpace(configured)) candidates.Add(configured);

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        candidates.Add(Path.Combine(programFilesX86, "MusicBee", "MusicBee.exe"));
        candidates.Add(Path.Combine(programFiles, "MusicBee", "MusicBee.exe"));
        candidates.Add(Path.Combine(local, "Programs", "MusicBee", "MusicBee.exe"));
        candidates.Add(Path.Combine(local, "MusicBee", "MusicBee.exe"));

        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>mode: minimized (padrão), hidden (esconde a janela) ou normal.</summary>
    public static async Task LaunchAsync(string exePath, string mode)
    {
        try
        {
            ProcessStartInfo info = new(exePath)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
                WindowStyle = mode == "normal" ? ProcessWindowStyle.Normal : ProcessWindowStyle.Minimized,
            };

            using Process? process = Process.Start(info);
            if (process == null || mode == "normal") return;

            // O MusicBee mostra uma tela de abertura e só depois a janela principal, e pode reabrir a janela
            // ao terminar de carregar. Por isso insistimos por alguns segundos.
            IntPtr last = IntPtr.Zero;
            int enforced = 0;
            for (int i = 0; i < 150 && enforced < 12; i++)
            {
                await Task.Delay(300);
                process.Refresh();
                if (process.HasExited) return;

                IntPtr handle = process.MainWindowHandle;
                if (handle != IntPtr.Zero) last = handle;

                if (last != IntPtr.Zero && IsWindowVisible(last))
                {
                    ShowWindow(last, mode == "hidden" ? SwHide : SwShowMinNoActive);
                    enforced++;
                }
            }
        }
        catch
        {
            // não conseguiu abrir: o app segue tentando conectar
        }
    }
}

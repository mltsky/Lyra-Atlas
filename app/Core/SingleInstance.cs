using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace HtpcPlayer.Core;

/// <summary>
/// Uma única janela do player por vez. Abrir o programa de novo (ex.: <c>HtpcPlayer.exe --toggle-mini</c>, de um atalho, do Game Bar ou de um script)
/// entrega os argumentos ao que já está aberto, por um canal local (named pipe), e termina.
/// </summary>
public static class SingleInstance
{
    private const string PipeName = "HtpcPlayer.Commands";
    private const char Separator = '\u001f';   // separa os argumentos na mensagem (um argumento pode ter espaços)

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Envia os argumentos ao programa que já está aberto. false se ele não respondeu.</summary>
    public static bool Send(string[] args, int timeoutMs = 2000)
    {
        try
        {
            AllowSetForegroundWindow(-1);   // deixa o programa que já está aberto vir para a frente (o Windows só permite a quem recebeu o último clique/tecla)
            using NamedPipeClientStream client = new(".", PipeName, PipeDirection.Out);
            client.Connect(timeoutMs);
            using StreamWriter writer = new(client, new UTF8Encoding(false)) { AutoFlush = true };
            writer.WriteLine(string.Join(Separator, args));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Passa a escutar comandos de outras execuções. <paramref name="onCommand"/> roda em outra thread.</summary>
    public static void StartServer(Action<string[]> onCommand)
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using NamedPipeServerStream server = new(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync().ConfigureAwait(false);
                    using StreamReader reader = new(server, Encoding.UTF8);
                    string? line = await reader.ReadLineAsync().ConfigureAwait(false);
                    if (line != null) onCommand(line.Split(Separator, StringSplitOptions.RemoveEmptyEntries));
                }
                catch (Exception ex)
                {
                    CrashLog.Mark("comandos externos: " + ex.GetType().Name);
                    await Task.Delay(500).ConfigureAwait(false);
                }
            }
        });
    }
}

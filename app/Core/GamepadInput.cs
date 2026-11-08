using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace HtpcPlayer.Core;

/// <summary>
/// Lê controles XInput (Xbox e compatíveis) numa thread própria e avisa quais BOTÕES foram apertados, por nome.
/// Quem decide o que cada botão faz é o InputMap (atalhos personalizáveis).
///
/// Por que thread própria: XInputGetState em um slot SEM controle é lento (pode levar milissegundos por chamada).
/// Lido 60x por segundo na thread da interface, isso deixava tudo (teclado, mouse, animações) com resposta lenta.
/// Agora só os controles realmente conectados são lidos, e os slots vazios são reverificados a cada poucos segundos.
///
/// Nomes: A B X Y LB RB LT RT Start Back LS RS (clique dos analógicos), DPadUp/Down/Left/Right,
///        LSUp/Down/Left/Right e RSUp/Down/Left/Right (analógicos).
///
/// Controles que NÃO são XInput (PlayStation DualShock 4 / DualSense ligados direto, Switch Pro, genéricos "DirectInput") são lidos
/// pela API de joystick do Windows (winmm) e traduzidos para os mesmos nomes: Cruz = A, Círculo = B, Quadrado = X, Triângulo = Y,
/// L1/R1 = LB/RB, L2/R2 = LT/RT, Share/Create = Back, Options = Start, L3/R3 = LS/RS. Assim todos os atalhos e os guias de
/// botão (inclusive o estilo PlayStation) funcionam igual. O modo é escolhido em Configurações → Controles.
/// </summary>
public sealed class GamepadInput
{
    /// <summary>Disparado na thread da interface.</summary>
    /// <summary>Botões extras que repetem enquanto seguram (ex.: mover o cursor do texto) — decidido por quem usa.</summary>
    public Func<string, bool>? ExtraRepeat;

    public event Action<string>? ButtonPressed;
    public event Action<string>? ButtonReleased;

    /// <summary>A janela liga/desliga isto: o controle só age com o player em primeiro plano (não "rouba" o controle de um jogo).</summary>
    public volatile bool WindowActive;

    private Dispatcher? dispatcher;
    private volatile bool running;
    private volatile bool unavailable;

    /// <summary>auto (XInput se houver; senão DirectInput) | xinput | directinput</summary>
    public volatile string Mode = "auto";

    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfoEx
    {
        public uint Size;
        public uint Flags;
        public uint X, Y, Z, R, U, V;
        public uint Buttons;
        public uint ButtonNumber;
        public uint Pov;
        public uint Reserved1, Reserved2;
    }

    [DllImport("winmm.dll")]
    private static extern uint joyGetPosEx(uint joyId, ref JoyInfoEx info);

    private const uint JoyReturnAll = 0xFF;

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint userIndex, out XInputState state);

    public void Start()
    {
        dispatcher = Dispatcher.CurrentDispatcher;
        running = true;
        Thread thread = new(Loop) { IsBackground = true, Name = "GamepadPoll" };
        thread.Start();
    }

    public void Stop()
    {
        running = false;
    }

    /// <summary>(espera até a 1ª repetição, intervalo) em ms, ou null se o botão não repete.</summary>
    private static (int first, int interval)? RepeatRule(string name)
    {
        if (name.StartsWith("DPad") || (name.StartsWith("LS") && name.Length > 2)) return (400, 110);
        if (name.StartsWith("RS") && name.Length > 2) return (0, 55);   // rolagem contínua da letra
        if (name is "LT" or "RT") return (400, 250);
        return null;
    }

    private static bool TryRead(uint index, out XInputGamepad pad)
    {
        uint result = XInputGetState(index, out XInputState state);
        pad = state.Gamepad;
        return result == 0;
    }

    private void Loop()
    {
        bool[] present = new bool[4];
        bool[] joyPresent = new bool[4];
        Dictionary<string, long> held = new();
        HashSet<string> active = new();
        long nextScan = 0;

        try
        {
            while (running)
            {
                long now = Environment.TickCount64;
                string mode = Mode;
                bool useXInput = mode != "directinput";
                bool anyPresent = present[0] || present[1] || present[2] || present[3];

                // Procura controles novos de vez em quando (a leitura de slot vazio é a parte lenta)
                if (now >= nextScan)
                {
                    if (useXInput)
                    {
                        for (uint i = 0; i < 4; i++)
                        {
                            if (!present[i]) present[i] = TryRead(i, out _);
                        }
                    }
                    anyPresent = present[0] || present[1] || present[2] || present[3];

                    // DirectInput (PlayStation etc.): só quando pedido, ou no automático se não há nenhum controle XInput
                    bool wantJoy = mode == "directinput" || (mode == "auto" && !anyPresent);
                    if (wantJoy)
                    {
                        for (uint i = 0; i < 4; i++)
                        {
                            if (!joyPresent[i]) joyPresent[i] = TryReadJoy(i, out _);
                        }
                    }
                    else
                    {
                        Array.Clear(joyPresent);
                    }

                    bool anyJoy = joyPresent[0] || joyPresent[1] || joyPresent[2] || joyPresent[3];
                    nextScan = now + (anyPresent || anyJoy ? 3000 : 1500);
                }

                bool joyActive = joyPresent[0] || joyPresent[1] || joyPresent[2] || joyPresent[3];

                active.Clear();
                if (WindowActive)
                {
                    if (useXInput)
                    {
                        for (uint i = 0; i < 4; i++)
                        {
                            if (!present[i]) continue;
                            if (!TryRead(i, out XInputGamepad pad)) { present[i] = false; continue; }
                            Collect(pad, active);
                        }
                    }

                    for (uint i = 0; i < 4; i++)
                    {
                        if (!joyPresent[i]) continue;
                        if (!TryReadJoy(i, out JoyInfoEx joy)) { joyPresent[i] = false; continue; }
                        CollectJoy(joy, active);
                    }
                }
                anyPresent |= joyActive;

                foreach (string name in active)
                {
                    (int first, int interval)? rule = RepeatRule(name) ?? (ExtraRepeat?.Invoke(name) == true ? (400, 80) : null);

                    if (!held.TryGetValue(name, out long due))
                    {
                        held[name] = rule is { } r ? now + r.first : long.MaxValue;
                        Raise(name);
                    }
                    else if (rule is { } r2 && now >= due)
                    {
                        held[name] = now + r2.interval;
                        Raise(name);
                    }
                }

                foreach (string name in held.Keys.ToList())
                {
                    if (active.Contains(name)) continue;
                    held.Remove(name);
                    RaiseReleased(name);
                }

                Thread.Sleep(anyPresent ? 8 : 250);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            unavailable = true; // sem XInput neste Windows: o app segue só com teclado e mouse
        }
    }

    private static bool TryReadJoy(uint index, out JoyInfoEx info)
    {
        info = new JoyInfoEx { Size = (uint)Marshal.SizeOf<JoyInfoEx>(), Flags = JoyReturnAll };
        try
        {
            return joyGetPosEx(index, ref info) == 0;   // 0 = conectado
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Traduz um controle DirectInput (PlayStation, Switch Pro, genéricos) para os nomes do XInput.</summary>
    private static void CollectJoy(JoyInfoEx j, HashSet<string> set)
    {
        const int center = 32767;
        const int stick = 19000;         // ~60% do curso (eixos vão de 0 a 65535)
        const int rightStick = 12000;

        // Botões (a ordem é a do DualShock 4/DualSense e a dos pads genéricos "Xbox em DirectInput")
        string?[] map = { "X", "A", "B", "Y", "LB", "RB", "LT", "RT", "Back", "Start", "LS", "RS" };
        for (int i = 0; i < map.Length; i++)
            if ((j.Buttons & (1u << i)) != 0 && map[i] is string name) set.Add(name);

        // Direcional (POV, em centésimos de grau; 0xFFFF = solto)
        if ((j.Pov & 0xFFFF) != 0xFFFF)
        {
            uint pov = j.Pov & 0xFFFF;
            if (pov >= 31500 || pov <= 4500) set.Add("DPadUp");
            if (pov is >= 4500 and <= 13500) set.Add("DPadRight");
            if (pov is >= 13500 and <= 22500) set.Add("DPadDown");
            if (pov is >= 22500 and <= 31500) set.Add("DPadLeft");
        }

        // Analógicos: esquerdo em X/Y, direito em Z/R
        if (j.Y < center - stick) set.Add("LSUp");
        if (j.Y > center + stick) set.Add("LSDown");
        if (j.X < center - stick) set.Add("LSLeft");
        if (j.X > center + stick) set.Add("LSRight");
        if (j.R < center - rightStick) set.Add("RSUp");
        if (j.R > center + rightStick) set.Add("RSDown");
        if (j.Z < center - rightStick) set.Add("RSLeft");
        if (j.Z > center + rightStick) set.Add("RSRight");
    }

    private void RaiseReleased(string name)
    {
        dispatcher?.BeginInvoke(DispatcherPriority.Input, new Action(() => ButtonReleased?.Invoke(name)));
    }

    private void Raise(string name)
    {
        dispatcher?.BeginInvoke(DispatcherPriority.Input, new Action(() => ButtonPressed?.Invoke(name)));
    }

    private static void Collect(XInputGamepad g, HashSet<string> set)
    {
        const short stick = 19660; // ~60% do curso
        const short rightStick = 12000;
        ushort b = g.Buttons;

        if ((b & 0x0001) != 0) set.Add("DPadUp");
        if ((b & 0x0002) != 0) set.Add("DPadDown");
        if ((b & 0x0004) != 0) set.Add("DPadLeft");
        if ((b & 0x0008) != 0) set.Add("DPadRight");
        if ((b & 0x0010) != 0) set.Add("Start");
        if ((b & 0x0020) != 0) set.Add("Back");
        if ((b & 0x0040) != 0) set.Add("LS");
        if ((b & 0x0080) != 0) set.Add("RS");
        if ((b & 0x0100) != 0) set.Add("LB");
        if ((b & 0x0200) != 0) set.Add("RB");
        if ((b & 0x1000) != 0) set.Add("A");
        if ((b & 0x2000) != 0) set.Add("B");
        if ((b & 0x4000) != 0) set.Add("X");
        if ((b & 0x8000) != 0) set.Add("Y");

        if (g.LeftTrigger > 120) set.Add("LT");
        if (g.RightTrigger > 120) set.Add("RT");

        if (g.ThumbLY > stick) set.Add("LSUp");
        if (g.ThumbLY < -stick) set.Add("LSDown");
        if (g.ThumbLX < -stick) set.Add("LSLeft");
        if (g.ThumbLX > stick) set.Add("LSRight");

        if (g.ThumbRY > rightStick) set.Add("RSUp");
        if (g.ThumbRY < -rightStick) set.Add("RSDown");
        if (g.ThumbRX < -rightStick) set.Add("RSLeft");
        if (g.ThumbRX > rightStick) set.Add("RSRight");
    }
}

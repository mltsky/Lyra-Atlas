using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace MusicBeePlugin
{
    public partial class Plugin
    {
        private const int ProtocolVersion = 1;

        private MusicBeeApiInterface mbApiInterface;
        private PluginInfo about = new PluginInfo();

        private BridgeSettings settings;
        private BridgeServer server;
        private Control uiControl;                       // janela principal do MusicBee (resolvida sob demanda)
        private readonly object logLock = new object();
        private System.Threading.Timer positionTimer;
        private string serverStatus = "";
        private string dataDir = "";
        private NumericUpDown portInput;

        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        // ------------------------------------------------------------------
        // Ciclo de vida do plugin
        // ------------------------------------------------------------------

        public PluginInfo Initialise(IntPtr apiInterfacePtr)
        {
            mbApiInterface = new MusicBeeApiInterface();
            mbApiInterface.Initialise(apiInterfacePtr);

            about.PluginInfoVersion = PluginInfoVersion;
            about.Name = "HTPC Bridge";
            about.Description = "Ponte WebSocket para controlar o MusicBee a partir de um app HTPC.";
            about.Author = "HTPC Bridge";
            about.TargetApplication = "";
            about.Type = PluginType.General;
            about.VersionMajor = 1;
            about.VersionMinor = 0;
            about.Revision = 0;
            about.MinInterfaceVersion = MinInterfaceVersion;
            about.MinApiRevision = MinApiRevision;
            about.ReceiveNotifications = ReceiveNotificationFlags.PlayerEvents | ReceiveNotificationFlags.TagEvents | ReceiveNotificationFlags.DownloadEvents;
            about.ConfigurationPanelHeight = 150;

            dataDir = Path.Combine(mbApiInterface.Setting_GetPersistentStoragePath(), "HtpcBridge");
            settings = BridgeSettings.Load(dataDir);

            Log("Initialise na thread " + System.Threading.Thread.CurrentThread.ManagedThreadId);

            StartServer();
            RegisterMenu();
            positionTimer = new System.Threading.Timer(OnPositionTick, null, 1000, 1000);

            return about;
        }

        public bool Configure(IntPtr panelHandle)
        {
            if (panelHandle == IntPtr.Zero) return false;

            Panel panel = (Panel)Control.FromHandle(panelHandle);

            Label lblPort = new Label { AutoSize = true, Location = new Point(0, 4), Text = "Porta:" };
            portInput = new NumericUpDown
            {
                Minimum = 1024,
                Maximum = 65535,
                Value = settings.Port,
                Location = new Point(60, 0),
                Width = 80
            };

            Label lblToken = new Label { AutoSize = true, Location = new Point(0, 34), Text = "Token:" };
            TextBox tokenBox = new TextBox { ReadOnly = true, Text = settings.Token, Location = new Point(60, 30), Width = 260 };
            Button copy = new Button { Text = "Copiar", AutoSize = true, Location = new Point(330, 29) };
            copy.Click += (s, e) =>
            {
                try { Clipboard.SetText(settings.Token); } catch { }
            };

            Label status = new Label { AutoSize = true, Location = new Point(0, 64), Text = serverStatus };

            Label lblLog = new Label { AutoSize = true, Location = new Point(0, 94), Text = "Log:" };
            TextBox logBox = new TextBox { ReadOnly = true, Text = Path.Combine(dataDir ?? "", "log.txt"), Location = new Point(60, 90), Width = 330 };
            Button openLog = new Button { Text = "Abrir pasta", AutoSize = true, Location = new Point(400, 89) };
            openLog.Click += (s, e) => OpenLogFolder();

            panel.Controls.AddRange(new Control[] { lblPort, portInput, lblToken, tokenBox, copy, status, lblLog, logBox, openLog });
            return false;
        }

        public void SaveSettings()
        {
            try
            {
                if (portInput != null && !portInput.IsDisposed)
                {
                    int port = (int)portInput.Value;
                    if (port != settings.Port)
                    {
                        settings.Port = port;
                        settings.Save();
                        StartServer();
                    }
                }
            }
            catch (Exception ex)
            {
                Log("SaveSettings: " + ex);
            }
        }

        public void Close(PluginCloseReason reason)
        {
            try { if (positionTimer != null) positionTimer.Dispose(); } catch { }
            StopServer();
            uiControl = null; // é a janela do MusicBee: nunca dar Dispose nela
        }

        public void Uninstall()
        {
            try { if (Directory.Exists(dataDir)) Directory.Delete(dataDir, true); } catch { }
        }

        // ------------------------------------------------------------------
        // Notificações do MusicBee (chamadas na thread de UI)
        // ------------------------------------------------------------------

        public void ReceiveNotification(string sourceFileUrl, NotificationType type)
        {
            try
            {
                switch (type)
                {
                    case NotificationType.TrackChanged:
                        Broadcast(BuildState());
                        Broadcast(BuildArtwork());
                        break;

                    case NotificationType.NowPlayingArtworkReady:
                        Broadcast(BuildArtwork());
                        break;

                    case NotificationType.NowPlayingLyricsReady:
                        Broadcast(BuildEvent("lyrics_ready", null));
                        break;

                    case NotificationType.PlayStateChanged:
                    case NotificationType.VolumeLevelChanged:
                    case NotificationType.VolumeMuteChanged:
                    case NotificationType.PlayerRepeatChanged:
                    case NotificationType.PlayerShuffleChanged:
                    case NotificationType.PlayerEqualiserOnOffChanged:
                    case NotificationType.PlayerScrobbleChanged:
                    case NotificationType.RatingChanged:
                        Broadcast(BuildState());
                        break;

                    case NotificationType.TagsChanged:
                        Broadcast(BuildEvent("tags_changed", sourceFileUrl));
                        Broadcast(BuildState());
                        break;

                    case NotificationType.PlayingTracksChanged:
                    case NotificationType.PlayingTracksQueueChanged:
                        Broadcast(BuildEvent("queue_changed", null));
                        break;

                    case NotificationType.FileAddedToLibrary:
                    case NotificationType.FileDeleted:
                    case NotificationType.LibrarySwitched:
                        libraryFiles = null; // será recarregada no próximo get_tracks
                        Broadcast(BuildEvent("library_changed", sourceFileUrl));
                        break;

                    case NotificationType.PlaylistCreated:
                    case NotificationType.PlaylistUpdated:
                    case NotificationType.PlaylistDeleted:
                        Broadcast(BuildEvent("playlists_changed", sourceFileUrl));
                        break;
                }
            }
            catch (Exception ex)
            {
                Log("ReceiveNotification(" + type + "): " + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // Servidor
        // ------------------------------------------------------------------

        private void StartServer()
        {
            StopServer();
            try
            {
                server = new BridgeServer(settings.Port, settings.Token, OnClientMessage, OnClientConnected, Log);
                server.Start();
                serverStatus = "Ativo em ws://127.0.0.1:" + settings.Port + "/";
                Log(serverStatus);
                WriteBridgeFile();
            }
            catch (Exception ex)
            {
                serverStatus = "Erro ao iniciar: " + ex.Message;
                Log(serverStatus);
                server = null;
            }
        }

        // Entrega porta e token ao app HTPC: %AppData%\HtpcPlayer\bridge.json (o app lê sozinho).
        private void WriteBridgeFile()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HtpcPlayer");
                Directory.CreateDirectory(dir);

                Dictionary<string, object> info = new Dictionary<string, object>();
                info["host"] = "127.0.0.1";
                info["port"] = settings.Port;
                info["token"] = settings.Token;
                info["plugin_version"] = "2.36.0";
                info["log_dir"] = dataDir;
                info["written_at"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

                File.WriteAllText(Path.Combine(dir, "bridge.json"), json.Serialize(info));
                WriteTestPageCopy(dir);
                Log("bridge.json gravado em " + dir);
            }
            catch (Exception ex)
            {
                Log("Não consegui gravar bridge.json: " + ex.Message);
            }
        }

        private void StopServer()
        {
            if (server != null)
            {
                server.Stop();
                server = null;
            }
        }

        // Escreve no trace do MusicBee e em log.txt (pasta de dados do plugin).
        private void Log(string message)
        {
            try { mbApiInterface.MB_Trace("[HtpcBridge] " + message); } catch { }

            if (string.IsNullOrEmpty(dataDir)) return;
            try
            {
                lock (logLock)
                {
                    string path = Path.Combine(dataDir, "log.txt");
                    if (File.Exists(path) && new FileInfo(path).Length > 200000) File.Delete(path);
                    File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine);
                }
            }
            catch { }
        }

        // Janela principal do MusicBee: roda na thread de UI de verdade.
        private Control GetUiControl()
        {
            if (uiControl != null && !uiControl.IsDisposed) return uiControl;
            try
            {
                Control c = Control.FromHandle(mbApiInterface.MB_GetWindowHandle());
                if (c != null)
                {
                    uiControl = c;
                    Log("Janela principal do MusicBee encontrada para agendar chamadas.");
                }
            }
            catch (Exception ex)
            {
                Log("GetUiControl: " + ex.Message);
            }
            return uiControl;
        }

        private void RunSafe(Action action)
        {
            try { action(); }
            catch (Exception ex) { Log("Erro ao executar na UI: " + ex); }
        }

        // Chamadas pelo servidor em threads de fundo: a API do MusicBee é usada na thread de UI.
        // Se a janela principal não puder ser usada, executa direto na thread atual (e registra no log).
        private void PostToUi(Action action)
        {
            Control c = GetUiControl();
            try
            {
                if (c != null && c.IsHandleCreated && !c.IsDisposed)
                {
                    c.BeginInvoke((Action)(() => RunSafe(action)));
                    return;
                }
            }
            catch (Exception ex)
            {
                Log("PostToUi: " + ex.Message);
            }

            Log("Sem janela de UI disponível; executando na thread de fundo.");
            RunSafe(action);
        }

        private void OnClientConnected(ClientConnection client)
        {
            PostToUi(() =>
            {
                SendTo(client, BuildHello());
                SendTo(client, BuildState());
                SendTo(client, BuildArtwork());
            });
        }

        private void OnClientMessage(ClientConnection client, string text)
        {
            PostToUi(() => HandleCommand(client, text));
        }

        private void OnPositionTick(object state)
        {
            BridgeServer s = server;
            if (s == null || s.ClientCount == 0) return;

            PostToUi(() =>
            {
                CheckRatingChange();
                if (mbApiInterface.Player_GetPlayState() != PlayState.Playing) return;
                Broadcast(BuildPosition());
            });
        }

        // Nota e favorito mudados dentro do próprio MusicBee nem sempre geram notificação:
        // compara a cada segundo e avisa os apps assim que mudar (tempo real).
        private string lastRatingSignature = "";

        // As leituras NowPlaying_* devolvem os dados de quando a faixa COMEÇOU a tocar (uma cópia em cache), então
        // nota e favorito mudados depois só apareciam ao pular a faixa e voltar. A biblioteca está sempre atualizada.
        private string LiveTag(string url, MetaDataType field)
        {
            if (!string.IsNullOrEmpty(url))
            {
                try
                {
                    string value = mbApiInterface.Library_GetFileTag(url, field);
                    if (value != null) return value;
                }
                catch { }
            }
            return mbApiInterface.NowPlaying_GetFileTag(field);
        }

        private void CheckRatingChange()
        {
            string url = mbApiInterface.NowPlaying_GetFileUrl();
            string signature = url + "|" + LiveTag(url, MetaDataType.Rating) + "|" + LiveTag(url, MetaDataType.RatingLove);
            if (signature == lastRatingSignature) return;

            bool first = lastRatingSignature.Length == 0;
            lastRatingSignature = signature;
            if (!first) Broadcast(BuildState());
        }

        private void SendTo(ClientConnection client, Dictionary<string, object> message)
        {
            client.SendAsync(json.Serialize(message));
        }

        private void Broadcast(Dictionary<string, object> message)
        {
            BridgeServer s = server;
            if (s != null && s.ClientCount > 0) s.Broadcast(json.Serialize(message));
        }

        // ------------------------------------------------------------------
        // Montagem das mensagens enviadas ao app
        // ------------------------------------------------------------------

        private Dictionary<string, object> BuildHello()
        {
            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "hello";
            m["protocol"] = ProtocolVersion;
            m["plugin_version"] = "2.36.0";
            m["musicbee_api_revision"] = mbApiInterface.ApiRevision;
            m["musicbee_interface_version"] = mbApiInterface.InterfaceVersion;
            return m;
        }

        private Dictionary<string, object> BuildState()
        {
            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "state";
            m["play_state"] = PlayStateName(mbApiInterface.Player_GetPlayState());
            m["position"] = mbApiInterface.Player_GetPosition();
            m["duration"] = mbApiInterface.NowPlaying_GetDuration();
            m["volume"] = mbApiInterface.Player_GetVolume();
            m["mute"] = mbApiInterface.Player_GetMute();
            m["shuffle"] = mbApiInterface.Player_GetShuffle();
            m["repeat"] = RepeatName(mbApiInterface.Player_GetRepeat());
            m["equaliser"] = mbApiInterface.Player_GetEqualiserEnabled();
            m["crossfade"] = mbApiInterface.Player_GetCrossfade();
            m["scrobble"] = mbApiInterface.Player_GetScrobbleEnabled();
            m["track"] = BuildTrack();
            return m;
        }

        private Dictionary<string, object> BuildTrack()
        {
            string url = mbApiInterface.NowPlaying_GetFileUrl();
            if (string.IsNullOrEmpty(url)) return null;

            Dictionary<string, object> t = new Dictionary<string, object>();
            t["url"] = url;
            t["title"] = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.TrackTitle);
            t["artist"] = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Artist);
            t["album"] = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Album);
            t["album_artist"] = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.AlbumArtist);
            t["year"] = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Year);
            t["genre"] = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.Genre);
            t["rating"] = LiveTag(url, MetaDataType.Rating);
            t["track_no"] = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.TrackNo);
            t["disc_no"] = mbApiInterface.NowPlaying_GetFileTag(MetaDataType.DiscNo);
            string loveTag = LiveTag(url, MetaDataType.RatingLove);
            t["favorite"] = IsLoved(loveTag);
            t["banned"] = IsBanned(loveTag);
            return t;
        }

        private Dictionary<string, object> BuildPosition()
        {
            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "position";
            m["position"] = mbApiInterface.Player_GetPosition();
            m["duration"] = mbApiInterface.NowPlaying_GetDuration();
            return m;
        }

        // A capa vai em base64, sem prefixo. O app detecta o formato (JPEG/PNG) pelos primeiros bytes.
        private Dictionary<string, object> BuildArtwork()
        {
            string data = null;
            try
            {
                data = mbApiInterface.NowPlaying_GetArtwork();
                if (string.IsNullOrEmpty(data)) data = mbApiInterface.NowPlaying_GetDownloadedArtwork();
            }
            catch (Exception ex)
            {
                Log("Artwork: " + ex.Message);
            }

            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "artwork";
            m["track_url"] = mbApiInterface.NowPlaying_GetFileUrl();
            m["data"] = string.IsNullOrEmpty(data) ? null : data;
            return m;
        }

        private static Dictionary<string, object> BuildEvent(string name, string file)
        {
            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "event";
            m["name"] = name;
            if (file != null) m["file"] = file;
            return m;
        }

        private static Dictionary<string, object> BuildAck(object id, string cmd, bool ok, string error)
        {
            Dictionary<string, object> m = new Dictionary<string, object>();
            m["type"] = "ack";
            m["id"] = id;
            m["cmd"] = cmd;
            m["ok"] = ok;
            if (error != null) m["error"] = error;
            return m;
        }

        private static string PlayStateName(PlayState s)
        {
            switch (s)
            {
                case PlayState.Playing: return "playing";
                case PlayState.Paused: return "paused";
                case PlayState.Stopped: return "stopped";
                case PlayState.Loading: return "loading";
                default: return "undefined";
            }
        }

        private static string RepeatName(RepeatMode r)
        {
            switch (r)
            {
                case RepeatMode.All: return "all";
                case RepeatMode.One: return "one";
                default: return "none";
            }
        }

        // ------------------------------------------------------------------
        // Comandos recebidos do app (executam na thread de UI)
        // ------------------------------------------------------------------

        private void HandleCommand(ClientConnection client, string text)
        {
            Dictionary<string, object> msg;
            try
            {
                msg = json.Deserialize<Dictionary<string, object>>(text);
            }
            catch
            {
                msg = null;
            }

            if (msg == null)
            {
                SendTo(client, BuildAck(null, null, false, "invalid_json"));
                return;
            }

            object id;
            msg.TryGetValue("id", out id);
            string cmd = GetString(msg, "cmd") ?? "";
            Log("Comando recebido: " + cmd);
            bool ok = true;
            string error = null;

            try
            {
                switch (cmd)
                {
                    case "get_state":
                        SendTo(client, BuildState());
                        break;

                    case "get_artwork":
                        SendTo(client, BuildArtwork());
                        break;

                    case "get_output_devices":
                        {
                            string[] names;
                            string active;
                            if (mbApiInterface.Player_GetOutputDevices(out names, out active))
                            {
                                Dictionary<string, object> m = new Dictionary<string, object>();
                                m["type"] = "output_devices";
                                m["devices"] = names;
                                m["active"] = active;
                                SendTo(client, m);
                            }
                            else
                            {
                                ok = false;
                                error = "unavailable";
                            }
                        }
                        break;

                    case "set_output_device":
                        {
                            string name = GetString(msg, "value");
                            if (name == null) { ok = false; error = "missing_value"; }
                            else ok = mbApiInterface.Player_SetOutputDevice(name);
                        }
                        break;

                    case "play_pause":
                        ok = mbApiInterface.Player_PlayPause();
                        break;

                    case "play":
                        ok = mbApiInterface.Player_GetPlayState() == PlayState.Playing || mbApiInterface.Player_PlayPause();
                        break;

                    case "pause":
                        ok = mbApiInterface.Player_GetPlayState() != PlayState.Playing || mbApiInterface.Player_PlayPause();
                        break;

                    case "stop":
                        ok = mbApiInterface.Player_Stop();
                        break;

                    case "next":
                        ok = mbApiInterface.Player_PlayNextTrack();
                        break;

                    case "prev":
                        ok = mbApiInterface.Player_PlayPreviousTrack();
                        break;

                    case "next_album":
                        ok = mbApiInterface.Player_PlayNextAlbum();
                        break;

                    case "prev_album":
                        ok = mbApiInterface.Player_PlayPreviousAlbum();
                        break;

                    case "seek":
                        {
                            double pos;
                            if (TryGetDouble(msg, "position", out pos))
                            {
                                ok = mbApiInterface.Player_SetPosition((int)Math.Max(0, pos));
                                Broadcast(BuildPosition());
                            }
                            else { ok = false; error = "missing_position"; }
                        }
                        break;

                    case "set_volume":
                        {
                            double vol;
                            if (TryGetDouble(msg, "value", out vol))
                                ok = mbApiInterface.Player_SetVolume((float)Math.Max(0.0, Math.Min(1.0, vol)));
                            else { ok = false; error = "missing_value"; }
                        }
                        break;

                    case "set_mute":
                        ok = mbApiInterface.Player_SetMute(GetBool(msg, "value"));
                        break;

                    case "set_shuffle":
                        ok = mbApiInterface.Player_SetShuffle(GetBool(msg, "value"));
                        break;

                    case "set_repeat":
                        {
                            string v = GetString(msg, "value");
                            RepeatMode mode = v == "all" ? RepeatMode.All : v == "one" ? RepeatMode.One : RepeatMode.None;
                            ok = mbApiInterface.Player_SetRepeat(mode);
                            Log("set_repeat pedido=" + v + " retorno=" + ok + " agora=" + mbApiInterface.Player_GetRepeat());
                            if (!ok) error = "repeat_rejected";
                        }
                        break;

                    case "set_equaliser":
                        ok = mbApiInterface.Player_SetEqualiserEnabled(GetBool(msg, "value"));
                        break;

                    case "set_crossfade":
                        ok = mbApiInterface.Player_SetCrossfade(GetBool(msg, "value"));
                        break;

                    default:
                        if (!TryHandleLibraryCommand(client, msg, cmd, out ok, out error)
                            && !TryHandleTagCommand(client, msg, cmd, out ok, out error)
                            && !TryHandleMoreCommands(client, msg, cmd, out ok, out error))
                        {
                            ok = false;
                            error = "unknown_command";
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                ok = false;
                error = ex.Message;
                Log("Comando '" + cmd + "': " + ex);
            }

            // Não depende da notificação do MusicBee: devolve o estado real logo após mudar uma configuração.
            if (ok && (cmd == "set_repeat" || cmd == "set_shuffle" || cmd == "set_mute" ||
                       cmd == "set_equaliser" || cmd == "set_crossfade"))
            {
                Broadcast(BuildState());
            }

            SendTo(client, BuildAck(id, cmd, ok, error));
        }

        private static string GetString(Dictionary<string, object> msg, string key)
        {
            object o;
            if (msg.TryGetValue(key, out o) && o != null) return Convert.ToString(o, CultureInfo.InvariantCulture);
            return null;
        }

        private static bool TryGetDouble(Dictionary<string, object> msg, string key, out double value)
        {
            value = 0;
            string s = GetString(msg, key);
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static bool GetBool(Dictionary<string, object> msg, string key)
        {
            object o;
            if (!msg.TryGetValue(key, out o) || o == null) return false;
            if (o is bool) return (bool)o;
            return string.Equals(Convert.ToString(o, CultureInfo.InvariantCulture), "true", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Porta e token, guardados em settings.txt dentro da pasta de dados do MusicBee.</summary>
    public sealed class BridgeSettings
    {
        public int Port = 8765;
        public string Token = "";
        public Dictionary<string, string> Mappings = new Dictionary<string, string>();
        private string filePath;

        public static BridgeSettings Load(string dir)
        {
            Directory.CreateDirectory(dir);
            BridgeSettings s = new BridgeSettings();
            s.filePath = Path.Combine(dir, "settings.txt");

            try
            {
                if (File.Exists(s.filePath))
                {
                    foreach (string line in File.ReadAllLines(s.filePath))
                    {
                        int i = line.IndexOf('=');
                        if (i <= 0) continue;
                        string key = line.Substring(0, i).Trim().ToLowerInvariant();
                        string value = line.Substring(i + 1).Trim();

                        if (key == "port")
                        {
                            int p;
                            if (int.TryParse(value, out p) && p >= 1024 && p <= 65535) s.Port = p;
                        }
                        else if (key == "token")
                        {
                            s.Token = value;
                        }
                        else if (key.StartsWith("map.") && key.Length > 4)
                        {
                            s.Mappings[key.Substring(4)] = value;
                        }
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(s.Token))
            {
                s.Token = NewToken();
                s.Save();
            }
            return s;
        }

        public void Save()
        {
            try
            {
                List<string> lines = new List<string> { "port=" + Port, "token=" + Token };
                foreach (KeyValuePair<string, string> kv in Mappings) lines.Add("map." + kv.Key + "=" + kv.Value);
                File.WriteAllLines(filePath, lines.ToArray());
            }
            catch { }
        }

        private static string NewToken()
        {
            byte[] bytes = new byte[16];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }
    }
}

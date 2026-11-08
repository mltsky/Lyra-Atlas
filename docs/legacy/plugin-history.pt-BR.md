# HTPC Bridge – plugin do MusicBee (passo 1)

Plugin que abre um servidor WebSocket local e expõe o estado do MusicBee (música atual, capa, volume, etc.) e aceita comandos de controle.

## 1. Montar a pasta do projeto

Crie uma pasta (ex.: `HtpcBridge`) com estes arquivos:

- `HtpcBridge.csproj`
- `Plugin.cs`
- `BridgeServer.cs`
- `MusicBeeInterface.cs` ← baixe do template que você me mandou:
  https://github.com/iSplasher/musicbee-plugin/raw/refs/heads/master/plugin/MusicBeeInterface.cs

(`test-client.html` pode ficar em qualquer lugar.)

## 2. Compilar

No terminal, dentro da pasta:

```
dotnet build -c Release
```

Saída: `bin\mb_HtpcBridge.dll`. O primeiro build baixa o pacote de referências do .NET Framework 4.8 (precisa de internet).

Atalho que já copia a DLL pro MusicBee:

```
dotnet build -c Release -p:MusicBeePluginsDir="C:\Program Files (x86)\MusicBee\Plugins"
```

(Ajuste o caminho. Em `Program Files` pode ser preciso abrir o terminal como administrador.)

## 3. Instalar

1. **Feche o MusicBee** e copie `mb_HtpcBridge.dll` para a pasta `Plugins` dele.
2. Abra o MusicBee → Editar → Preferências → Plugins → habilite **HTPC Bridge**.
3. Clique em **Configurar**: aparecem a porta (padrão 8765), o token e o status do servidor. Copie o token.

## 4. Testar

Abra `test-client.html` no navegador, cole o token e clique em **Conectar**. Você deve ver título, artista, capa, e os botões e sliders devem controlar o MusicBee.

Teste simples de que o servidor está de pé: abrir `http://127.0.0.1:8765/` no navegador mostra uma mensagem de texto.

## Protocolo (v1)

Mensagens em JSON. Conexão: `ws://127.0.0.1:PORTA/?token=TOKEN`.

**Servidor → app**

| type | conteúdo |
|---|---|
| `hello` | versão do protocolo e da API do MusicBee |
| `state` | `play_state`, `position`, `duration` (ms), `volume` (0–1), `mute`, `shuffle`, `repeat` (`none`/`all`/`one`), `equaliser`, `crossfade`, `scrobble`, `track` {url, title, artist, album, album_artist, year, genre, rating, track_no, disc_no} |
| `position` | `position` e `duration`, a cada 1 s durante a reprodução |
| `artwork` | `track_url` e `data` (imagem em base64, sem prefixo) |
| `event` | `name`: `tags_changed` (com `file`) ou `queue_changed` |
| `output_devices` | `devices` e `active` |
| `ack` | resposta a cada comando: `id`, `cmd`, `ok`, `error` |

**App → servidor** (`id` é opcional e volta no `ack`)

```
{"cmd":"get_state"}            {"cmd":"get_artwork"}        {"cmd":"get_output_devices"}
{"cmd":"play_pause"}           {"cmd":"play"}               {"cmd":"pause"}
{"cmd":"stop"}                 {"cmd":"next"}              {"cmd":"prev"}
{"cmd":"next_album"}           {"cmd":"prev_album"}
{"cmd":"seek","position":30000}
{"cmd":"set_volume","value":0.5}
{"cmd":"set_mute","value":true}      {"cmd":"set_shuffle","value":true}
{"cmd":"set_repeat","value":"all"}   {"cmd":"set_equaliser","value":true}
{"cmd":"set_crossfade","value":true} {"cmd":"set_output_device","value":"Nome do dispositivo"}
```

## Passo 2: biblioteca, fila, playlists e capas

Novo arquivo no projeto: `LibraryApi.cs` (coloque junto dos outros `.cs`).

**App → servidor**

```
{"cmd":"get_tracks","offset":0,"limit":500}        → {"type":"tracks","offset","total","tracks":[...]}
{"cmd":"get_tracks","refresh":true}                  recarrega a lista de arquivos da biblioteca
{"cmd":"get_tracks_info","urls":["..."]}           → {"type":"tracks_info","tracks":[...]}
{"cmd":"get_cover","url":"<arquivo>","size":300}   → {"type":"cover","url","size","data"}  (JPEG em base64)
{"cmd":"get_queue","offset":0,"limit":500}         → {"type":"queue","current_index","has_more","tracks":[...]}
{"cmd":"get_playlists"}                            → {"type":"playlists","playlists":[{url,name}]}
{"cmd":"get_playlist_tracks","url":"..."}          → {"type":"playlist_tracks","total","tracks":[...]}

{"cmd":"play_tracks","urls":[...],"start_index":0}   substitui a fila e toca
{"cmd":"play_now","url":"..."}      {"cmd":"play_playlist","url":"..."}
{"cmd":"queue_next","urls":[...]}   {"cmd":"queue_last","urls":[...]}
{"cmd":"queue_clear"}               {"cmd":"queue_remove","index":3}
{"cmd":"queue_move","from":[2,3],"to":0}
```

Cada faixa traz: `url`, `title`, `artist`, `album`, `album_artist`, `year`, `genre`, `track_no`, `disc_no`, `rating`. Álbuns e artistas o app monta agrupando as faixas.

**Novos eventos:** `library_changed`, `playlists_changed`.

Log de depuração: `log.txt` na pasta de dados do plugin (`...\MusicBee\HtpcBridge\`).

## Passo 3: edição de tags e capas (com backup e desfazer)

Novo arquivo no projeto: `TagEditor.cs`.

**Campos editáveis** (`tags` nos comandos): `title`, `artist`, `album`, `album_artist`, `year`, `genre`, `track_no`, `track_count`, `disc_no`, `disc_count`, `composer`, `conductor`, `grouping`, `publisher`, `mood`, `bpm`, `comment`, `lyrics`, `rating`, `love`.

**App → servidor**

```
{"cmd":"get_tags","url":"..."}                     → {"type":"tags","tags":{...},"properties":{...}}
{"cmd":"set_tags","urls":[...],"tags":{"genre":"Rock","year":"1999"}}
{"cmd":"set_cover","urls":[...],"data":"<imagem em base64>"}
{"cmd":"list_backups"}                             → {"type":"backups","backups":[{id,created,kind,files}]}
{"cmd":"undo_tags","backup_id":"20261105-153000-123"}
{"cmd":"cancel_job"}
```

`set_tags` e `set_cover` rodam como um *job*, em fatias de 5 arquivos, para não travar o MusicBee. Mensagens do servidor: `job_started`, `job_progress` (`done`/`total`) e `job_done` (`ok_count`, `failed_count`, `failures`, `backup_id`). Só um job por vez (senão `error: "busy"`).

**Backup:** antes de gravar, o plugin salva os valores antigos (e a capa antiga, se for trocar a capa) em `...\MusicBee\HtpcBridge\backups\`. Ficam os 50 mais recentes. `undo_tags` restaura as tags e a capa. Limitação: se o arquivo não tinha capa, o desfazer não consegue remover a capa nova.

## Passo 4: campos Disc / Release Type / Label, busca de capas, favoritos e letras

Novos arquivos no projeto do plugin: `CustomFields.cs`, `CoverSearch.cs`, `Features.cs`.

### Campos extras: `disc_name` (Disc), `release_type` (Release Type), `label` (Label)

A API de plugins do MusicBee **não grava uma tag por nome** (como `DISCNAME`). Ela só enxerga os campos que o
MusicBee conhece, incluindo os 16 campos personalizados (Custom1 a Custom16). Quem decide que o campo
personalizado vira `TXXX:DISCNAME` em MP3 e `discname` em FLAC/OGG é a configuração de tags do próprio MusicBee.
O plugin só precisa saber **qual** campo personalizado corresponde a cada um:

1. No MusicBee, configure três campos personalizados chamados **Disc**, **Release Type** e **Label**, ligados
   aos nomes de tag `DISCNAME`, `RELEASETYPE` e `LABEL` (as configurações de tags ficam em Preferências → Tags (1);
   não consegui conferir aqui o nome exato dos menus).
2. O plugin reconhece esses campos **sozinho pelo rótulo**. Confira no `log.txt` as linhas
   `Campo 'label': Custom5` (ou `NÃO configurado`).
3. Se o rótulo for outro, mapeie à mão: `{"cmd":"set_field_mapping","field":"label","slot":"Custom5"}`
   (ou, no `settings.txt` do plugin: `map.label=Custom5`). `{"cmd":"get_fields"}` lista os slots e os rótulos atuais.

Depois de gravar um campo, abra o arquivo num editor de tags para confirmar que o nome ficou como esperado.
Enquanto um campo não estiver configurado, `set_tags` responde `field_not_configured:<campo>` e `get_tags` o
lista em `unmapped_fields`.

### Busca de capas na internet

```
{"cmd":"search_covers","artist":"Radiohead","album":"OK Computer","sources":["itunes","deezer","musicbrainz"]}
  → cover_search_started, depois uma mensagem cover_candidates POR FONTE (assim que ela termina),
    e por fim cover_search_done. Cada candidato: id, source, title, artist, year, size_hint, preview (JPEG base64 ≤300px)
{"cmd":"apply_cover","candidate_id":"cs1-itunes-0","urls":["<arquivo>", ...]}
  → cover_downloaded (largura/altura reais), depois o job normal set_cover (com backup e desfazer)
```

Só aceita ids de candidatos que o próprio plugin devolveu (o app não manda URLs arbitrárias para o plugin baixar).

### Favoritos e nota

```
{"cmd":"set_favorite","urls":["..."],"value":true}   → grava o "Love" do MusicBee (valor "L")
{"cmd":"set_rating","urls":["..."],"value":"4"}      → "0" a "5" (aceita "3.5"); "0" remove
```

Os dois gravam direto (sem backup nem job), respondem com `quick_edit_done` e atualizam o estado.
`track.favorite` vem em `state`, na fila e nas listagens de faixas. **Verifique:** assumo que "Love" é o valor `L`;
se o coração não acender no MusicBee, me avise.

### Letras

```
{"cmd":"get_lyrics"}   ou   {"cmd":"get_lyrics","url":"<arquivo>"}
  → {"type":"lyrics","url":"...","candidates":[{"source":"library_synced|file.lrc|file.srt|tag|downloaded|...","text":"..."}]}
```

O plugin reúne todas as fontes (letra sincronizada e não sincronizada do MusicBee, a tag, letra baixada, e arquivos
`.lrc`, `.elrc`, `.srt`, `.vtt`, `.txt` ao lado do áudio, com detecção de codificação) e o app escolhe a melhor.
Evento novo: `lyrics_ready` (letra baixada pelo MusicBee).

## Versão 0.7.0: nota e favorito realmente em tempo real

- **Causa do "só atualiza ao pular a faixa":** as leituras `NowPlaying_*` do MusicBee devolvem uma **cópia em cache** das tags de
  quando a faixa começou a tocar. Nota e favorito mudados depois (no app ou no próprio MusicBee) não apareciam ali. Agora o plugin lê
  nota e "Love" da **biblioteca** (`Library_GetFileTag`), que está sempre atualizada, e avisa os apps em até 1 s. Não era uma
  limitação da API: era a fonte de leitura errada.

## Versão 0.6.0: token automático e tempo real

- **bridge.json:** ao iniciar, o plugin grava `%AppData%\HtpcPlayer\bridge.json` (`host`, `port`, `token`). O app HTPC
  lê esse arquivo a cada tentativa de conexão, então não precisa copiar o token à mão e um token novo é pego sozinho.
- **Nota e favorito em tempo real:** o plugin compara a nota e o "Love" da faixa tocando a cada segundo e avisa os apps
  quando mudam (mesmo se o MusicBee não gerar notificação).

## Diagnóstico (versão 0.5.0)

- **Favorito:** o plugin tenta gravar `L`, confere lendo o valor de volta e devolve em `quick_edit_done.details`
  o que aconteceu em cada tentativa (`set`, `commit`, `leitura`). O mesmo vai para o `log.txt`. A leitura aceita
  qualquer valor que comece com "L" (`L`, `Love`).
- **Repetir e outras configurações:** depois de `set_repeat`, `set_shuffle`, `set_mute` etc. o plugin devolve o
  estado real na hora (sem esperar a notificação do MusicBee) e registra `set_repeat pedido=… agora=…`.
  Se o MusicBee recusar, o `ack` volta com `ok:false`.
- **Letras:** a resposta de `get_lyrics` traz `sources` com TODAS as fontes consultadas e quantos caracteres cada
  uma devolveu (mesmo as vazias). Também vai para o `log.txt` (`Letras de …: library_synced=0 file.lrc=1830 …`).
- **Campos Disc / Release Type / Label:** `get_tags` agora devolve `custom_slots`, os 16 campos personalizados do
  MusicBee com rótulo e **valor desta faixa**. A página de teste mostra isso numa tabela (dentro do editor) com um
  seletor "Usar como" para ligar cada campo ao Disc, Release Type ou Label.

## Segurança

O servidor só escuta em `127.0.0.1`/`localhost` e exige o token. Isso impede que um site aberto no navegador controle seu player (importante quando entrarmos na edição de tags).

## Problemas comuns

- **Plugin não aparece:** o arquivo precisa se chamar `mb_*.dll` e estar em `Plugins` (não em subpasta). Reinicie o MusicBee.
- **Status "Erro ao iniciar" / acesso negado:** a porta está em uso ou o Windows exige permissão. Troque a porta nas configurações, ou rode uma vez como administrador:
  `netsh http add urlacl url=http://127.0.0.1:8765/ user=%USERNAME%` e o mesmo para `http://localhost:8765/`.
- **Erro de compilação:** me mande a mensagem completa.
- **Depuração:** o plugin escreve logs com prefixo `[HtpcBridge]` via `MB_Trace` do MusicBee.

## Próximo passo

Passo 2: leitura da biblioteca e da fila (artistas, álbuns, músicas, busca) pelo mesmo WebSocket.


## Versão 0.13.0

- **Mais fontes de capas** (`search_covers`): o iTunes agora consulta as lojas dos EUA, Japão, Coreia, Taiwan, Brasil e Reino Unido (muitos álbuns só existem na loja do próprio país);
  novas fontes **TheAudioDB** (`audiodb`) e **Wikipedia** (`wikipedia`, no idioma do nome também). Até 6 opções por fonte.

## Versão 0.12.0

- `get_track_lengths` `{urls}` → `track_lengths` `{lengths: {url: "3:45"}}`: durações só das faixas pedidas (usado pela página de um álbum).
- `get_artist_picture` `{artist}` → `artist_picture` `{artist, paths}`: as fotos de artista que o MusicBee já tem (só locais). A chamada é feita por reflexão
  (`Library_GetArtistPictureUrls`), então não afeta a compilação mesmo que a assinatura mude; se a API não tiver essa função, a lista vem vazia (veja `log.txt`).

## Versão 0.11.0

- **Reordenar a fila corrigido.** O log mostrou que `NowPlayingList_MoveFiles` lança erro ao mover para o fim e, em outros casos, devolve `True` sem mudar nada.
  Agora `queue_move_item` refaz o trecho da fila **depois da faixa tocando** com `RemoveAt` + `QueueFilesLast` (o que toca não é interrompido) e confere o resultado.
  Só dá para mover faixas para depois da que está tocando (para trazer uma faixa anterior para frente, use "tocar a seguir").
- Novo campo personalizado **`media_type`** (rótulo "MediaType", "Media" ou "Format" no MusicBee: LP, EP, Single...) enviado em cada faixa.
- **Banir** faixas: comando `set_ban` (valor "B" do campo Love/Ban do MusicBee); as faixas trazem `banned`.
- `get_queue` e `get_playlist_tracks` trazem `length` ("3:45").
- Comando `quit_musicbee` (fecha o MusicBee normalmente), usado pela opção "fechar o MusicBee ao sair".
- A página de teste (`test-client.html`) já com o token também é gravada ao lado do `bridge.json` (`%AppData%\HtpcPlayer`) a cada inicialização.

## Versão 0.10.0

- **Log fácil de achar:** Ferramentas → *HTPC Bridge: abrir pasta do log*, ou o botão na tela de configuração do plugin (Preferências → Plugins).
  O caminho também vai para `%AppData%\HtpcPlayer\bridge.json` (`log_dir`) e o app abre essa pasta em Configurações → Avançado.
  (Em instalações *portáteis* do MusicBee a pasta fica dentro da pasta do MusicBee, por isso não estava em `%AppData%`.)
- **Reordenar a fila refeito:** `queue_move_item` agora lê a fila, tenta o comando nativo, **confere** o resultado e, se não ficou certo, refaz só o trecho
  depois da faixa tocando. Responde com uma mensagem `queue_move_result` `{ok, method, error}` e registra cada passo no log.
- Cada faixa de `get_tracks`/`get_queue` agora traz `release_type` e `disc_name` quando esses campos estão configurados (Custom slots).

## Versão 0.9.0

- **Menu do MusicBee:** Ferramentas → *HTPC Bridge: abrir página de teste* abre a página HTML de teste já conectada (porta e token
  preenchidos). A página vai embutida na DLL e é gravada em `%AppData%\MusicBee\HtpcBridge\test-client.html` (com o token dentro; o arquivo fica só no seu computador).
- Novo comando `queue_move_item` `{from, to}`: move uma faixa da fila para a posição final `to`. Usado para reordenar a fila no app. O MusicBee não
  documenta se `NowPlayingList_MoveFiles` recebe a posição de inserção ou a final, então o comando confere onde a faixa parou e corrige uma vez
  (veja `log.txt` se algo ficar fora do lugar).

## Versão 0.8.0

- Novo comando `queue_jump` `{index}`: toca a faixa de posição `index` da fila e mantém as seguintes (a fila é refeita a partir dela,
  como em `play_tracks`). Usado pela tela "Fila de reprodução" do HtpcPlayer.
- Nada mais mudou no protocolo; o app novo usa `get_tracks`, `get_cover`, `get_queue`, `get_playlists`, `get_playlist_tracks`,
  `play_tracks`, `queue_last` e `queue_remove`, que já existiam.

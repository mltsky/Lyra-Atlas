# HTPC Player (cliente do MusicBee)

Aplicativo WPF (.NET 8) que conversa com o plugin **HTPC Bridge**. Esta versão traz a tela **Tocando agora**
no estilo BlackPlayer, temas e pacotes de ícones instaláveis, idiomas, letras sincronizadas, favoritos e nota em
tempo real, pop-ups, atalhos personalizáveis, guias de botão (teclado, Xbox ou PlayStation), abertura automática
do MusicBee e modos de janela.

**Ainda não existe (próxima etapa):** menu principal com telas separadas (biblioteca por artistas de álbum /
álbuns / faixas, playlists, fila), tela de abertura, biografia e foto do artista, fundo com fotos de artistas.

## v46 (screens-v46)

- Galeria: título só "Galeria", cobre a tela inteira (inclusive embaixo), fundo preto transparente sem borrão, sem o texto de origem da imagem.
- As imagens ficam guardadas (pasta de dados \Gallery): nas próximas vezes a galeria abre sem consultar a internet.
- Imagens banidas somem da grade; triângulo/Y alterna entre as liberadas e as banidas (onde dá para liberá-las).
- A imagem aberta aparece e some com fade; L1/R1 (e ←/→) trocam para a anterior/próxima com efeito de deslizar.

## v45 (screens-v45)

- Nova opção para desligar os avisos (toasts) em Configurações › Geral.
- Informações técnicas: o painel agora entra pela esquerda e a fila e a capa deslizam para a direita.
- Menus suspensos lembram o item selecionado ao voltar de um submenu.
- Segurar o botão de favoritar bane a faixa (toque continua favoritando; desligável em Geral). Também funciona na biblioteca do modo mini.
- Galeria de imagens em tela cheia: A/X abre a imagem quase em tela cheia com bordas arredondadas (←/→ trocam de imagem); quadrado/X bane ou libera.

## v44 (screens-v44)

- Corrigida a categoria "Comportamento e menus" duplicada (vazia) nas configurações.
- Informações técnicas do arquivo (← na fila) e galeria de imagens do artista (→ no painel do artista) agora abrem num painel novo: o que estava na tela desliza para a esquerda e o painel entra pela direita. Nada é selecionável nas informações técnicas (↑↓ rolam); na galeria, as setas movem e A / X / Y banem ou liberam a imagem.
- Cabeçalhos dos menus: opção para tirar a palavra "opções" (Faixa / Álbum / Artista), opção de MAIÚSCULAS, e "Desligado" agora remove o cabeçalho de todos os menus.
- O destaque de submenus (cor, negrito e recuo, sem seta) agora vale também nos menus de faixa/álbum/artista, exibição etc.
- Modo mini: Select abre as opções de exibição (buscar, ordenar, filtrar artistas/álbuns); X abre as opções do item (sem as opções de exibição); R3 favorita a faixa, o álbum ou o artista selecionado na biblioteca.

## v43 (screens-v43)

- Favoritar um álbum na aba Álbuns da biblioteca atualiza o coração do cartaz na hora.
- Cabeçalho dos menus de faixa/álbum/artista: opção para usar o nome do item, só "Opções de faixa/álbum/artista" (ou a categoria atual) ou nenhum; o cabeçalho agora tem visual próprio (cor de destaque e linha).
- Opção para agrupar as avaliações nos menus (avaliações, depois favoritos, banir por último).
- Tocando agora: letras ligadas por padrão (opção); R3 no painel do artista favorita o artista (aparece no guia de botões); Direita abre a galeria de imagens do artista, onde é possível banir/liberar imagens; Esquerda na fila mostra as informações técnicas do arquivo. Tudo pode ser desativado em Comportamento e menus › Atalhos do Tocando agora.
- Configurações reorganizadas: Geral (com Telas de abertura num submenu), Comportamento e menus (submenus: Navegação, Atalhos, Menus, Teclado, Fila/tags/biblioteca), Avançado (opções de desenvolvimento ocultas até ligar "Mostrar opções de desenvolvimento"). Vários nomes foram simplificados.
- Submenus das configurações se destacam por cor, negrito e recuo, sem a seta (desligável em Geral).

## v42 (screens-v42)

- Opções da faixa, com uma faixa selecionada: Faixa, Fila, "Favoritos e nota" (favorito, banir e a NOTA DA FAXA, em estrelas com meio ponto), Tags. Favorito/nota do álbum só aparecem na página do álbum; favorito do artista e foto/fundo só no tile ou na página do artista.
- Categorias sem a palavra "opções" (Faixa, Fila, Tags, Artista...).
- Categoria com um só item: o item aparece direto no menu, depois das categorias (opção "Menus: item único sem submenu").
- Não compilado: cole os erros de build aqui.

## v41 (screens-v41)

- Voltar (círculo/B/Esc) num submenu das opções volta para a página anterior do menu (só fecha na primeira página).
- "Favoritos e nota" agrupa favorito da faixa (♥/♡, como o do álbum e do artista), banir, favorito e nota do álbum e favorito do artista. Foto e fundo do artista foram para a categoria "Artista" das opções da faixa.
- O guia de botões troca o nome do comando: "Opções da faixa", "Opções do álbum" ou "Opções do artista", conforme o que está selecionado.
- "Interface: maiúscula nas palavras" (desligado / toda palavra / palavras depois da primeira) aplica-se aos rótulos de menus e configurações; a opção do teclado continua valendo para o editor de tags.
- A janela agora vem para a frente (sobre a barra de tarefas, com foco) ao abrir e ao voltar do mini, sem precisar de alt+tab.
- Não compilado: cole os erros de build aqui.

## v40 (screens-v40)

- Opções de exibição só têm o que muda a exibição (favorito/nota do álbum e do artista saíram de lá).
- Opções da faixa (X / quadrado) agora têm subcategorias: Faixa, Fila, Nota, Tags, Álbum e Artista (as vazias não aparecem; se só sobra uma, abre direto). Cada submenu termina com "‹ Voltar". No mini é igual.
- Nas notas dos menus as estrelas são desenhadas (com meia estrela de verdade), em vez de "½".
- Teclado: opção "maiúscula nas palavras" (desligado / toda palavra / palavras depois da primeira).
- Pop-up de nota: o atalho de favoritar aparece ao lado do coração, dentro do pop-up (e no guia de botões).
- Não compilado: cole os erros de build aqui.

## v39 (screens-v39)

- Meio ponto: as estrelas (Tocando agora, pop-up de nota, álbum) aceitam 0,5 a 5 de meio em meio (o plugin já gravava meio ponto no MusicBee). No mouse, a metade esquerda da estrela é meio ponto.
- Nota do álbum: por padrão vem do MusicBee (média das notas das faixas, como a "Album Rating (Calculated)"); se você der uma nota ao álbum aqui, ela vale no lugar (nota 0 volta para a do MusicBee). A nota "Album Rating" digitada no MusicBee não é lida (o plugin não a envia).
- Pop-up de nota: um só coração, à direita das estrelas; o comando de favorito (F / RS) o liga e desliga e aparece no guia de botões.
- Teclado: aparece e some com fade; opção de degradê na borda de cima.
- Não compilado: cole os erros de build aqui.

## v38 (screens-v38)

- Nota do álbum só com estrelas (sem o número). Corações: opção de cor (tema / cor do álbum / branco) e ♥/♡ nos menus em vez de ligado/desligado.
- Novo comando "Favoritar / desfavoritar o álbum" (Shift+F; configurável em Controles): funciona na biblioteca, na página do álbum e no Tocando agora. F nos álbuns/artistas da biblioteca também favorita.
- Voltar (círculo) no Tocando agora aberto pela biblioteca volta à biblioteca (opção em Navegação e nota).
- Pop-up de nota: faixa, álbum ou os dois (↑↓ trocam de linha), com opção de favoritar o álbum nele.
- Artistas favoritos: na aba Artistas (F ou opções), na página do artista, na biografia e no menu da fila do Tocando agora; filtro "Mostrar artistas" nas opções da aba Artistas.
- Não compilado: cole os erros de build aqui.

## v37 (screens-v37)

- **Menus**: opacidade do cartão, desfoque separado para menus e teclado (desligado / tela inteira / só o cartão), e menus longos rolam com altura fixa (Configurações → Biblioteca e busca → Menus; no mini, aba Aparência).
- **Mini**: opção para o teclado encostar nas laterais e na base da janela.
- **Tela de diagnóstico do mini**: F9 com o mini em foco (ou Comportamento → Tela de diagnóstico) mostra posições, tamanhos e valores da letra, capa, volume e "A seguir". Tire uma captura quando a letra sobre a capa sumir.
- **Biblioteca**: filtro de álbuns favoritos/avaliados no mini; favoritar/avaliar o álbum nas opções de exibição da página do álbum; triângulo/Y vai para o Tocando agora (principal e mini).
- Não compilado: cole aqui os erros de build, se houver.

## Desempenho (o que mudou na versão 0.7)

Se a resposta dos botões estava lenta, estas eram as causas, todas tratadas:

- **Leitura do controle fora da thread da interface.** `XInputGetState` num slot sem controle é lento; ser chamado 60x/s
  para 4 slots na thread da tela travava teclado, mouse e animações. Agora uma thread própria lê só os controles conectados
  (e procura novos a cada poucos segundos).
- **Fundo desfocado sem `BlurEffect`.** O desfoque agora é calculado uma vez, numa imagem de 256 px, em segundo plano. Mostrar
  esse bitmap custa quase nada; o efeito de tela cheia era recalculado pela placa de vídeo sempre que algo atrás mudava.
  (Desfoque 0 mostra a capa pequena, levemente suave, em vez de nítida.)
- **Conexão de baixa latência.** O app desliga o algoritmo de Nagle e pede ao Windows para confirmar cada segmento na hora;
  sem isso o servidor podia segurar a segunda mensagem seguida por até ~200 ms.
- **Play/pause instantâneo.** O ícone muda na hora; o MusicBee confirma em seguida (e o app corrige se ele recusar).
- Menos trabalho por quadro e por tick: progresso em passos de meio pixel, volume só quando muda, cores do tema já convertidas
  e animações de cor que não reiniciam sem necessidade.

## Instalar (IMPORTANTE: leia isto antes de copiar arquivos)

1. **Apague a pasta antiga do projeto** e extraia o zip inteiro numa pasta nova. Misturar arquivos novos com
   antigos causa o erro `CS0101: 'InputAction' já está definido` (o `Core\GamepadInput.cs` antigo ainda declara
   esse tipo; o novo não declara mais).
2. A estrutura correta é esta (cada arquivo no lugar indicado):

```
HtpcPlayer\
├─ HtpcPlayer.csproj
├─ App.xaml / App.xaml.cs
├─ MainWindow.xaml
├─ MainWindow.xaml.cs
├─ MainWindow.Input.cs
├─ Core\
│   ├─ AppConfig.cs          ├─ InputMap.cs          ← novo (atalhos)
│   ├─ BridgeClient.cs       ├─ GamepadInput.cs      ← substitui o antigo
│   ├─ ImageTools.cs         ├─ MusicBeeLauncher.cs  ← novo (abre o MusicBee)
│   ├─ JsonExt.cs            ├─ Localizer.cs
│   └─ PlayerState.cs
├─ Controls\
│   ├─ ButtonGlyph.cs        ← novo (botões Xbox/PlayStation/teclas)
│   ├─ Crossfade.cs  LyricsView.cs  UiIcon.cs
├─ Lyrics\  LyricsModels.cs  LyricsParser.cs
├─ Theming\ IconPack.cs  ThemeDefinition.cs  ThemeService.cs
├─ Themes\  metro-dark  metro-colors  soft-glass   (cada um com theme.json)
├─ Icons\   material  line                          (cada um com icons.json)
└─ Languages\ en.json  pt-BR.json  es.json
```

3. `dotnet build -c Release` (ou `dotnet run`) dentro da pasta `HtpcPlayer`.
4. No MusicBee, instale o plugin **0.6.0** (zip do plugin). Ao iniciar, ele grava
   `%AppData%\HtpcPlayer\bridge.json` com porta e token, e o app lê esse arquivo sozinho: **não precisa mais
   colar o token**. (Se preferir manual, desligue `autoConnect` no `config.json`.)

> O SDK de WPF remove `System.IO` dos "usings" automáticos. O projeto já devolve isso no `.csproj`
> (`<Using Include="System.IO" />`) e os arquivos importam explicitamente, então o erro `CS0103 ... 'File'/'Directory'`
> não volta.

## MusicBee abre sozinho

Ao iniciar, se o MusicBee não estiver rodando, o app o procura nos locais padrão (`Program Files (x86)\MusicBee`,
`Program Files\MusicBee`, `%LocalAppData%\Programs\MusicBee`) e o abre **minimizado** (ou **escondido**, ou normal;
Configurações → *Modo de abertura do MusicBee*). Se não achar, o app abre uma janela pedindo para você apontar o
`MusicBee.exe`; o caminho fica salvo (e dá para mudar em Configurações → *Local do MusicBee*).
No modo "escondido", a janela do MusicBee some do monitor e da barra de tarefas; para vê-la de novo, mude o modo
para *Minimizado* ou *Normal* e reabra o MusicBee.

## Controles (todos personalizáveis)

Configurações → Controles e guias → **Personalizar controles** lista cada ação com a tecla e o botão de controle atuais.
Selecione a ação, aperte **Enter/A** e depois a nova tecla ou botão (Esc cancela; some sozinho em 8 s).
**←** restaura só aquela ação; a última linha restaura tudo. Dois atalhos iguais nunca coexistem: o novo "rouba"
o atalho da ação antiga. As setas, Enter e Esc continuam funcionando como reserva para ninguém ficar sem acesso.

| Ação | Teclado (padrão) | Controle Xbox (padrão) |
|---|---|---|
| Mover (menus e listas) | setas | direcional / analógico esquerdo |
| Volume (Tocando agora) | ↑ ↓ | direcional ↑ ↓ |
| Biografia do artista | → (abre) / ← (fecha) | direcional → / ← |
| Selecionar / confirmar | Enter | A |
| Voltar / fechar | Esc | B |
| Menu principal | F2 | Start |
| Ir direto a Tocando agora / Biblioteca / Playlists / Fila / Configurações | F1 / F3 / F4 / F5 / F6 | — |
| Adicionar à fila (listas) / remover da fila | Q / Delete | X / Y |
| Play/pause | Espaço (ou Enter no Tocando agora) | A no Tocando agora |
| Faixa anterior / próxima | PageUp / PageDown | LB / RB |
| Voltar / avançar 5 s | Ctrl+← / Ctrl+→ | LT / RT |
| Letra | L | Y |
| Shuffle / repetir | S / R | X / Back |
| **Favoritar** | **F** | **RS** (clique do analógico direito) |
| **Avaliar (pop-up de estrelas)** | **G** | **LS** (clique do analógico esquerdo) |
| Volume + / − / mudo | + − / M | — |
| Rolar letra sem tempo | Ctrl+↑ / Ctrl+↓ ou roda do mouse | analógico direito ↑↓ |
| Modo de janela | **Alt+Enter** ou F11 | — |

**Alt+Tab e outras combinações com Alt são do Windows e o app as ignora** (exceto Alt+Enter). Era isso que fazia
as configurações abrirem e a letra "sumir" ao trocar de janela.

## Nota e favorito

- **Pop-up (padrão):** o atalho de nota abre um painel com 5 estrelas (←/→ escolhe, Enter confirma, números 0 a 5
  vão direto; Esc cancela). Favoritar mostra um coração que "pula" no centro da tela.
- **Estrelas na tela:** Configurações → *Estilo da nota* → "Estrelas na tela" mostra a fileira de estrelas abaixo dos botões.
- Tempo real: mudar a nota ou o favorito dentro do próprio MusicBee atualiza o app em até 1 segundo, e o coração
  e as estrelas "pulam" quando o valor muda.
- Se o MusicBee recusar a gravação, aparece um aviso no canto superior direito e o valor volta ao real.

## Letras

Entende LRC padrão, várias marcas por linha, LRC *enhanced* (palavra a palavra), `[offset:]`, SRT, WebVTT e texto puro.
- **Dois estilos, no mesmo lugar** (painel à direita): *lista com rolagem* e *uma linha* (a linha atual grande, com a
  anterior e a próxima esmaecidas).
- **Esmaecimento nas bordas:** cada linha tem a própria opacidade conforme sua posição na área visível (cheia no meio, sumindo
  nas pontas). Não usa `OpacityMask`: o WPF posiciona a máscara pelos limites de tudo que está dentro do elemento, inclusive a lista
  alta que rola, e a máscara andava junto com a letra. Letras sem tempo usam a mesma lista, então também esmaecem nas pontas.
- **Itálico e negrito:** Configurações → *Letra em itálico* (todas as linhas) e *Linha atual em negrito* (cada opção liga/desliga
  separadamente). Famílias "Light" não têm negrito de verdade, então a linha atual usa a família normal (ex.: Segoe UI Light → Segoe UI).
- **Linhas vazias:** um trecho instrumental (linha com tempo e sem texto) aparece como ♪, e várias vazias seguidas viram uma só.
- **Mais espaço (um só ajuste):** com *Dar mais espaço à letra* ligado, ao abrir a letra o título encolhe e fica numa linha e o bloco de
  volume/estrelas recolhe, animando a altura. O esmaecimento nas bordas é medido em pixels (20% da altura, entre 14 e 40 px) e há uma
  rede de segurança: se nenhuma linha ficaria visível, todas são mostradas.
- **Tamanho:** de 0,40x a 1,80x, em passos de 0,05.
- **Letra sem tempo:** acompanha a música sozinha e também rola à mão (roda do mouse sobre a letra, Ctrl+↑/↓ ou o
  analógico direito). Ao rolar à mão, o acompanhamento automático pausa por 12 s.

## Guias de botão

Opções em Configurações: **Estilo dos botões do controle** (Xbox / PlayStation), **Tamanho dos guias de botão** (60% a 140%, padrão 90%) e **Cores dos guias de botão**
(coloridos / monocromáticos). As molduras agora têm 1 px, e letras e símbolos são centralizados pelo desenho real (não
pelas métricas da fonte). Os símbolos ✕ ○ □ △ do PlayStation são desenhados como vetores.


A barra no rodapé mostra os atalhos da tela atual e **troca sozinha entre teclado e controle** conforme o último
dispositivo que você usou. Para o controle, escolha **Xbox** (A/B/X/Y coloridos) ou **PlayStation** (✕ ○ □ △, L1/R1...)
em Configurações → *Estilo dos botões do controle*. Os guias refletem os atalhos que você personalizou.

## Aparência

- **Animações:** troca de telas deslizando, foco com zoom suave, estrelas e coração com "pulo", play/pause com fade,
  progresso a 60 quadros por segundo, cor de destaque que muda com transição a cada capa, letra e blocos extras
  entrando e saindo deslizando.
- **Cantos da capa:** 0 a 60 (Configurações → *Cantos da capa do álbum*).
- **Barras arredondadas:** progresso e volume com pontas redondas ou retas. No estilo reto, a alça do progresso vira uma barrinha vertical em pé (como um "I"); no redondo, uma bolinha (*Barras arredondadas*; o tema pode definir o padrão com `layout.roundBars`).
- **Fundo:** capa desfocada (escurecimento adaptativo), cores do álbum ou cor sólida, mais intensidade do desfoque e ajuste do escurecimento.

## Janela

Abre como janela normal. **Alt+Enter** (ou F11) alterna para **tela cheia sem borda**, que cobre o monitor inteiro
onde a janela está e volta exatamente para onde estava. *Lembrar o estado da janela* guarda posição, tamanho, se estava
maximizada e se estava em tela cheia.

## Temas, ícones e idiomas

Um tema é uma pasta com `theme.json`. **Instalar = copiar a pasta para `%AppData%\HtpcPlayer\Themes`** (Configurações
→ *Abrir pasta de temas*). Tudo é opcional; veja `Themes\metro-dark\theme.json`. Seções: `background`, `glass`,
`colors`, `fonts`, `layout` (`coverSide`, `coverSize`, `controlSize`, `roundBars`) e `iconPack`.

Pacotes de ícones: `Icons\<nome>\icons.json` (ou `icons.json` dentro da pasta do tema). Cada ícone é um **vetor**
(`{"path": "M8 5v14l11-7z"}`, o `d` de um SVG 24×24; `stroke`, `fill`, `strokeWidth`), um **glifo** de fonte ou uma **imagem**
PNG. Nomes: `lyrics shuffle prev play pause next repeat repeat_one favorite favorite_off star star_off volume volume_off`.
O que faltar vem do pacote `material` (Google Material Icons, Apache-2.0).

Idiomas: `Languages\<código>.json` (copie `en.json` para `%AppData%\HtpcPlayer\Languages\fr.json`, traduza e escolha em
Configurações → Idioma). Chaves ausentes caem no inglês.

## Versão screens-v30

- **Menu do mini player:** saíram "Fila" e "Buscar" (a fila continua em **←** no Tocando agora; a busca ganhou um atalho). Ficam: Tocando agora · Biblioteca · Abrir o player principal · Configurações · Sair.
- **Busca no Tocando agora do mini:** **Ctrl+F / F7** no teclado e **Start** no controle (o clique do analógico esquerdo continua sendo a nota). Start no mini só abria o menu, que já abre com B.
- **Menu do player principal:** em Configurações → Aparência → Menu principal: *Mostrar "Buscar"*, *Mostrar "Fila"* (os atalhos delas continuam valendo) e *Segurar Voltar no menu para abrir o mini player*.
  Com essa última ligada (padrão), **segurar o círculo/B no menu principal** enche uma barra no rodapé e abre o mini player (o mesmo gesto, ao contrário, do menu do mini abre o principal). Um toque curto continua sendo "voltar" (só que agora ele acontece ao soltar).
- **"A seguir" no mini:** um cartão com a próxima faixa da fila no espaço livre embaixo do Tocando agora (atualiza quando a faixa ou a fila mudam). É a próxima **na ordem da fila**: com o embaralhar ligado o MusicBee pode escolher outra.
- **Letra sobre a capa:** opção do mini (*Letra sobre a capa (escurecimento transparente)*). A letra virou uma **lista que rola** (todas as linhas, a atual no centro e forte, as vizinhas esmaecendo, deslizando suavemente) e, ligada a opção, aparece **sobre a capa** com um escurecimento transparente em vez de escondê-la; desligada, ocupa o lugar da capa como antes.
- **Barra de volume sempre visível** no Tocando agora do mini (opção).
- **Cor de destaque pela capa, em pastel** (Configurações → Aparência → Tema): a cor dominante da capa, **mais clara e menos saturada** (saturação ×0,72 e luminosidade subindo ao território 0,66–0,88). Vale para qualquer tema (os destaques de listas, botões, barras, o mini player...) e substitui a cor fixa do tema enquanto estiver ligada.

## Versão screens-v29 — o mini player vira um player completo

O mini player agora tem **páginas próprias**, com transições suaves entre elas:

- **Tocando agora** — com os **mesmos atalhos do player principal**: **←** abre a fila, **→** a biografia, **↑↓** volume (uma barrinha aparece), **A** tocar/pausar, **B** abre o menu, **Y** alterna a letra (ela toma o lugar da capa, 7 linhas),
  **X** embaralhar, **Selecionar** repetir, **R3** nota (e banir), **LT/RT** ±5 s, **LB/RB** faixa anterior/próxima; mouse: clicar na capa alterna a letra, no nome do artista abre a biografia, na barra de progresso vai a um ponto.
  Mostra também o nome romanizado (se ligado) e, com letra sincronizada, a linha atual e a seguinte.
- **Menu** (B em "Tocando agora"): Tocando agora · Biblioteca · Fila · Buscar · Abrir o player principal · Configurações · Sair. **Segurar "voltar" no menu abre o player principal** (uma barra enche enquanto você segura; soltar antes é só "voltar").
- **Biblioteca** — abas Artistas · Álbuns · Faixas (**LB/RB** trocam de aba), entrar em artista → álbuns → faixas, **A** toca a partir da faixa, **X** opções (tocar, tocar a seguir, adicionar à fila, favoritar; para álbum/artista também embaralhar), **busca** (clique do analógico esquerdo, Ctrl+F ou o campo no topo) que acha também pela romanização.
- **Fila** — a mesma fila (A toca a faixa, **Y** remove, **X** opções: tocar agora, tocar a seguir, mover para o fim, remover); a seleção acompanha a faixa movida ou, se removida, a anterior.
- **Biografia** — foto, nome e texto que rola com ↑↓.
- **Configurações do mini player** (Menu → Configurações, e também em Configurações → Mini player): **fundo** (capa desfocada · cores do álbum · foto do artista · nenhum), **escurecimento do fundo**, **animações** (ligar/desligar e velocidade 0,5× a 2,5×),
  **mostrar o alfinete**, **mostrar o título no cabeçalho** (as duas opções que você pediu), sempre por cima, esconder o principal, voltar ao principal ao fechar, atalho global, posição X/Y exata.
- **Entrar no modo mini esconde o player principal** (desligável). Ao fechar o mini: o principal **volta se estava em foco quando você abriu** (F10 ou Configurações); abrindo pelo atalho global/linha de comando por cima de um jogo, ele **não** volta sozinho (para não tirar o foco do jogo).
  Para trazê-lo de volta: **segurar "voltar" no menu**, `--show`, abrir o programa de novo, ou a opção "sempre voltar ao principal ao fechar". Alt+F4 no mini só o fecha.
- **Animações:** entrada/saída da janela (fade + subida), troca de páginas (deslize + fade), linhas do menu em cascata, item selecionado do menu se afasta da borda, botões crescem ao passar o mouse e "pulam" ao apertar, título/artista deslizam ao trocar de faixa,
  capa em fade cruzado, progresso e volume suaves, trocas de linha da letra, abas, listas com fade, aviso que sobe, fundo em fade cruzado. Tudo respeita *Animações* e a velocidade.

## Versão screens-v28

- **Cabeçalho das configurações fixo:** sempre "Configurações", em qualquer categoria ou sub menu.
- **Fotos de artistas que não baixavam:** o app pedia ao TheAudioDB/Deezer mais depressa que o limite deles; depois do primeiro bloqueio **todo** pedido falhava e cada falha era gravada como "esse artista não tem foto" (por 2 dias, e na sessão inteira nas listas).
  Agora: **ritmo por serviço** (TheAudioDB ~1 pedido a cada 2,2 s; Deezer 4 por segundo), **recuo** quando um serviço responde 429/403/5xx ou cai (pausa de 30 s a 10 min e nem insiste), e uma falha de rede/limite **nunca vira "sem foto"**:
  o registro fica marcado como *incompleto* e é refeito em 10 min (só 404/400 contam como "não existe"). Nas listas, um artista sem foto volta a ser tentado depois de 1 min, e o fundo do artista sem fotos depois de 5 min.
  Se ainda faltar alguma: Configurações → Avançado → *Limpar cache*.
- **MINI PLAYER (painel flutuante)** — uma janelinha sem borda, de cantos arredondados e sombra, que abre **por cima de tudo** (como o painel do PS5), com capa, título/artista, barra de progresso (clique para ir a um ponto), anterior/play/próxima/embaralhar/repetir/favorito,
  a **linha atual da letra** (e a próxima, se a letra é sincronizada), **busca** na biblioteca (a mesma busca, com romanização) e o alfinete de **sempre por cima**.
  - **Abrir/fechar:** atalho global **Ctrl+Alt+M** (vale mesmo com o player em segundo plano; troque em Configurações → Mini player), **F10** dentro do player, ou pela linha de comando.
  - **Controle:** direcional escolhe (progresso → botões → busca → resultados), **A** ativa, **B** fecha (ou limpa a busca), **Selecionar** fixa/solta "sempre por cima", **X** num resultado = tocar a seguir, **LB/RB** anterior/próxima, **clique do analógico esquerdo** abre a busca (teclado na tela pequeno, com LT = maiúscula/caps lock).
    No teclado: setas, Enter, Esc, Ctrl+F para buscar; ← → no progresso pulam 5 s.
  - **Posição:** **arraste** pelo cabeçalho, ou digite as **coordenadas exatas** em Configurações → Mini player (X = esquerda, Y = topo do cartão visível, em unidades de tela do Windows, que já consideram a escala; ← → ajustam de 20 em 20, **A** abre para digitar) ou use `--mini-pos=X,Y`.
    Sem posição escolhida, aparece no canto inferior direito. A janela nunca fica totalmente fora da tela. A posição é lembrada.
  - **Linha de comando** (o programa agora é de **uma execução só**: abrir de novo entrega os argumentos ao que já está aberto; sem argumentos, traz a janela principal para a frente):
    `HtpcPlayer.exe --toggle-mini` · `--mini` · `--hide-mini` · `--mini-only` (só o mini player; a janela principal começa minimizada) · `--search="texto"` (abre já com a busca) · `--mini-pos=100,200` · `--topmost=on|off|toggle` · `--play-pause` · `--next` · `--previous` · `--show`.
    Dá para ligar isso a um atalho do Windows, a um botão do Stream Deck/Game Bar ou a um script.
  - O mini player e o player principal convivem: tocar algo pelo mini não muda a tela do principal.
- **Aviso de plugin desatualizado:** o app agora lê a versão que o plugin informa ao conectar. Configurações → MusicBee mostra "Versão do plugin do MusicBee" e, se for anterior à **0.13.0** (ou nem informar versão), aparece um aviso na tela.
  As mensagens "MusicBee refused queue_move_item: Index was out of range" e "move_not_applied" **não existem** no plugin 0.13: vêm de um `mb_HtpcBridge.dll` antigo que ficou na pasta Plugins do MusicBee.
  Para atualizar: feche o MusicBee, copie o `mb_HtpcBridge.dll` novo (gerado em `HtpcBridge-plugin\bin\`) para a pasta **Plugins** do MusicBee e abra o MusicBee de novo.

## Versão screens-v27

- **As fotos de artistas voltam a ser baixadas:** durante os travamentos (que eram o laço infinito do fundo do artista), cada fechamento anormal deixava um "marcador de leitura" e, na abertura seguinte, o antigo sistema de **quarentena** renomeava aquelas fotos (boas!) para `.bad`
  e **nunca mais as baixava**; além disso, o programa guardava "não achou foto" para esses artistas por 2 dias. Agora, **uma única vez** (na primeira abertura), todas as fotos em quarentena são **devolvidas** ao nome original, os marcadores sobrados são apagados
  e os registros "não achou/sem foto" são apagados para tentar de novo (o arquivo `%AppData%\HtpcPlayer\quarantine_released.flag` marca que isso já foi feito).
- **A quarentena deixou de existir para fotos de artistas e capas:** as fotos de artistas são lidas por um decodificador gerenciado (não conseguem derrubar o programa) e as capas voltaram à leitura normal; nada mais é bloqueado por um fechamento qualquer.
  Fotos realmente corrompidas continuam sendo apagadas sozinhas para serem baixadas de novo.
- Se ainda faltar alguma foto: Configurações → Avançado → *Limpar cache* refaz tudo do zero.

## Versão screens-v26

- **A CAUSA DO TRAVAMENTO (encontrada pelo `trace.log`):** o fundo do artista entrava num **laço infinito**. Quando o artista não tem fotos de fundo, `RefreshArtistBackground` voltava para a capa chamando `ApplyBackground()`, que chama
  `RefreshArtistBackground()` de novo, que não acha fotos, e assim por diante: como a busca já estava em cache, tudo acontecia na hora, sem esperar nada, até **estourar a pilha** e o Windows matar o programa sem erro nenhum
  (o rastro mostrava `buscando Shiina Ringo` / `0 foto(s) lida(s)` repetidos centenas de vezes por milissegundo). Por isso só travava com certos artistas (os sem fotos), e por isso baixar as fotos "consertava" o artista. **Não era imagem corrompida, nem o plugin, nem texto japonês.**
  Agora o artista sem fotos é lembrado (usa a capa desfocada) e a chamada circular foi removida. Essa lembrança é limpa ao escolher uma foto/fundo, ao limpar o cache e ao mudar o modo de fundo.
- **Ressincronizar letras:** segure o botão da letra → *Ressincronizar esta letra…* (ou Aparência → Letras → *Ressincronizar a letra atual…*). É o **mesmo processo da sincronização normal** (A marca cada linha, RB insere uma linha em branco, B desfaz, X volta 5 s, Y pausa, Opções termina),
  mas sobre as linhas que a letra já tem, **inclusive as em branco**: cada uma ganha um tempo novo no lugar do antigo. *Recomeçar* volta às linhas de antes.
- **Escolher a foto do artista não dá mais erro de "arquivo em uso"** (o erro do seu `crash.log`): a gravação agora é feita num arquivo temporário que substitui o definitivo, com algumas tentativas, e se não der avisa na tela em vez de abrir um erro.

## Versão screens-v25

- **Fotos de artistas corrompidas:** agora cada foto baixada (ou escolhida) é **conferida e refeita como PNG limpo antes de ir para o cache**; truncadas, corrompidas, páginas de erro ou com tamanho absurdo são descartadas e nunca chegam ao disco.
  Uma foto que **já estava** no cache e não abre é **apagada junto com o registro do artista**, então é baixada de novo sozinha na próxima vez. O `trace.log` ganhou o passo a passo do **fundo do artista** (buscando, fotos lidas, desfocando, mostrando).
  Para refazer todas à mão: Configurações → Avançado → *Limpar cache*.
- **Editar letras sincronizadas:** segure o botão da letra → *Editar esta letra sincronizada…* (ou Aparência → Letras → *Editar a letra sincronizada atual…*). **↑↓** escolhem a linha; **← →** mudam o tempo dela em 0,1 s (**LB/RB** em 1 s); **A** toca de um pouco antes da linha;
  **X** edita o texto (vazio = linha em branco); **Y** pausa/continua; **Selecionar** abre o menu: salvar, pôr a linha no tempo atual, inserir linha em branco ou com texto, apagar a linha, continuar ou descartar. As linhas ficam sempre em ordem de tempo.
  Ao salvar vira linha a linha (o tempo por palavra de um LRC "enhanced" se perde; o menu avisa). Sincronizar uma letra sem tempos continua igual.
- **Configurações:** dentro de um sub menu o título agora é só o caminho (ex.: *Aparência › Letras*), sem a palavra "Configurações".
- **Busca com romanização:** digitar `wang fei` acha 王菲. A busca usa a romanização que **já se conhece** (edições suas, conversão local de hangul/kana e consultas online já guardadas) e **nunca dispara consultas online** (senão uma busca pediria milhares de nomes à internet); os nomes que aparecem nas listas vão sendo romanizados e passam a ser achados.
- **Teclado na tela:** **LT** (ou o botão ⇧ da tela) alterna: 1º aperto = maiúscula só na próxima letra; 2º = **caps lock** (continua ligado, o botão vira ⇪); 3º = desliga.

## Versão screens-v24

- **Causa do travamento encontrada (por você): a imagem de fundo do artista.** Essas fotos vêm da internet e iam direto para o decodificador nativo do Windows, que pode morrer com um arquivo malformado (sem erro nenhum).
  Agora **toda foto de artista** (a baixada, a do cache, a do MusicBee e as candidatas na escolha) é lida e reduzida por um **decodificador gerenciado** (ImageSharp): um arquivo ruim vira um erro comum, e o WPF só carrega o PNG limpo que sai daí.
  As capas do MusicBee seguem o caminho normal. A quarentena e o `trace.log` continuam. (O NuGet baixa o `SixLabors.ImageSharp` uma vez ao compilar.)
- **Romanização de volta, com edição** (Aparência → Romanização): mostra o nome romanizado, **menor e mais apagado**, ao lado do original, separado por **ponto** ou **parênteses**; cada lugar liga e desliga à parte (Tocando agora, Artistas, Álbuns, Faixas, Fila).
  Hangul, kana, cirílico e grego são convertidos no próprio aplicativo; **kanji/hanzi usam uma consulta online** (Google Tradutor) guardada em `%AppData%\HtpcPlayer\romanization.json` (cada trecho é consultado uma vez; dá para desligar a consulta).
  **Editar:** em *Opções da faixa* (X) de uma faixa, álbum ou artista, no menu *Ir para* do Tocando agora e nas opções da fila há **Editar romanização…**: escolha o nome (título, artista ou álbum) e digite a sua versão. **Vazio** volta à automática; **-** oculta a romanização daquele nome.
  As edições ficam em `romanization_custom.json` e valem mais que a automática; em Aparência → Romanização há *Restaurar as romanizações que editei*. Nomes que já trazem uma palavra latina (ex.: "王菲 (Faye Wong)") não são romanizados.

## Versão screens-v23

- **O esmaecimento agora é transparência de verdade (sem camada preta):** o conteúdo cortado vai ficando transparente e deixa ver o fundo. É uma única máscara de opacidade **estática** na própria lista, com coordenadas absolutas, trocada só quando o tamanho
  da lista muda ou quando uma borda passa a ter conteúdo escondido (nada por linha, nada refeito a cada quadro). Aparência → Listas e seleção: liga/desliga e tamanho. Se achar que a máscara causa algum problema, desligue ali.
- **Teste de renderização (travamentos):** Configurações → Avançado → *Renderização* → **Por software** (reiniciar). O programa passa a desenhar pela CPU, sem a placa de vídeo. Se os travamentos pararem, a causa é o driver/placa de vídeo com o WPF.
  O mesmo teste sem abrir o programa (vale para qualquer aplicativo WPF; para desfazer, troque `1` por `0`):
  `reg add "HKCU\Software\Microsoft\Avalon.Graphics" /v DisableHWAcceleration /t REG_DWORD /d 1 /f`
- **Como descobrir o que travou de verdade:** depois de um travamento, abra o **Visualizador de Eventos** → *Logs do Windows* → *Aplicativo* e procure um evento de **Erro de Aplicativo** com o nome `HtpcPlayer.exe` (ou `MusicBee.exe`, se foi o MusicBee). A linha *"Nome do módulo com falha"*
  (ex.: `wpfgfx_cor3.dll`, `PresentationCore.dll`, `windowscodecs.dll`, `nvwgf2umx.dll`…) diz quem derrubou o processo.

## Versão screens-v22 (base: a grande atualização v13)

Esta versão parte **exatamente da v13 que você enviou** (sem romanização, modo seguro, ImageSharp nem nenhuma das mudanças das versões 14 a 21) e acrescenta só o que você pediu:

- **Sincronizar letras:** a tecla **RB / PageDown** insere uma **linha em branco** com o tempo atual (fim de um verso, trecho instrumental; **B** desfaz inclusive a linha em branco). A sincronização **não termina sozinha**: você termina em **Opções**
  (Salvar / Continuar / Recomeçar / Descartar); se a **música acabar**, o aplicativo mostra um aviso perguntando se quer salvar. Linhas sem marca ficam de fora do arquivo `.lrc`. Erros dentro da tela são registrados em `crash.log` em vez de derrubar o programa.
- **Esmaecimento das bordas cortadas** (álbuns e artistas cortados pelas abas, fila, configurações, biografia, edição de tags, letra sincronizada): uma **faixa de degradê por cima da lista**, só na borda onde há conteúdo escondido (em cima depois de rolar, embaixo enquanto há mais).
  Não usa máscaras de opacidade nem toca no texto. Aparência → Listas e seleção: ligar/desligar e tamanho (o tema também pode definir `ui.edgeFade` e `ui.edgeFadeSize`).
- **Voltar de uma página de álbum/artista não "desce" mais a lista:** com o painel lateral fechando, a lista calculava a posição com a largura antiga (menos colunas) e depois se ajustava sem recentralizar. Agora ela recentraliza no item selecionado quando a largura muda.
- **Diagnóstico leve (sem mudar o funcionamento):** `%AppData%\HtpcPlayer\trace.log` registra por onde o programa passou (abertura, conexão, faixa, letra e cada foto de artista lida, **antes** de decodificá-la). Se o programa morrer lendo uma imagem, na abertura seguinte ela vai para
  **quarentena** (arquivo `.bad`) e não é lida nem baixada de novo, então uma imagem ruim custa no máximo um fechamento. Imagens com cabeçalho absurdo (enormes, 12 bits, CMYK) são recusadas com um erro comum.

## Novidades da versão screens-v13 (grande atualização)

O plugin continua o 0.12.0: a edição de tags e a busca de capas já existiam nele; agora o aplicativo tem a tela para usá-las.

- **Busca** (biblioteca): `Ctrl+F` / `F7` / clique do analógico esquerdo, a entrada *Buscar* do menu principal, ou *Buscar* em Opções de exibição. Filtra Artistas, Álbuns e Faixas pelo texto (sem diferença de maiúsculas e acentos;
  todas as palavras precisam aparecer; funciona com kanji e hangul); cada aba mostra quantos resultados tem; **voltar** limpa a busca. Em Configurações → Biblioteca e busca, "Filtrar enquanto digita".
- **Caixa de texto com teclado na tela:** no controle, direcional move, **A** digita, **X** apaga, **Y** espaço, **LB/RB** movem o cursor, **Start** confirma, **B** cancela. No teclado é uma caixa de texto de verdade
  (digita, cola e funciona com IME de japonês/coreano/chinês); Enter confirma, Esc cancela.
- **Edição de tags:** Opções da faixa (X) → *Editar tags…* (uma faixa, todos os campos, incluindo tipo de lançamento, tipo de mídia e nome do disco quando mapeados) e *Editar tags do álbum…* (todas as faixas de uma vez).
  Mostra o que mudou (●), reverte um campo com ←, confirma antes de gravar (opcional), grava pelo MusicBee **com backup**, **busca capas na internet** e **desfaz a última edição**.
- **Sincronizar letras sem tempo:** segure o botão da letra → *Sincronizar esta letra…* (ou Configurações → Aparência → Letras → *Sincronizar a letra atual…*). A música recomeça e você marca cada linha com **A / Enter / Espaço**;
  **B** desfaz, **X** volta 5 s, **Y** pausa. No fim, salva um `.lrc` ao lado da música (guarda o anterior como `.lrc.bak`) e a letra passa a vir sincronizada. Compensação do tempo de reação em Letras (padrão 220 ms).
- **Sons da interface:** Configurações → Som. Pacotes prontos (gerados por síntese): *crystal*, *soft*, *click*, *retro*. Pacotes seus: uma pasta em `%AppData%\HtpcPlayer\Sounds\<nome>\` com `move`, `select`, `back`, `tab`, `toggle`,
  `open`, `close`, `error`, `success` e `startup` (wav, mp3, flac...). Temas podem escolher o pacote (`ui.soundPack`).
- **Controles PlayStation / DirectInput:** DualShock 4, DualSense, Switch Pro e pads genéricos funcionam sem programas extras (Cruz = A, Círculo = B, Quadrado = X, Triângulo = Y...), com os mesmos atalhos e guias de botão.
  Configurações → Controles → *Tipo de controle* (automático, XInput, DirectInput).
- **Configurações reorganizadas:** **Aparência** agora tem sub menus (Tema, Fundo, **Listas e seleção**, **Animações e efeitos**, Tocando agora, Menu principal, Biblioteca, Artista, Letras, Visualizador, **Botões e guias**);
  Som, Biblioteca e busca, Controles, MusicBee e Avançado são categorias separadas. O título mostra o caminho (Configurações › Aparência › ...).
- **O tema vale para a interface inteira:** novo bloco `ui` no `theme.json` — `transition` (slide, rise, fade, none) e `transitionMs`, `tabStyle` (underline, pill, plain), `hintPosition` (left, center, right), `soundPack`
  e `titleFontOnScreens` (usa a fonte de título do tema nos títulos, abas e menus de todas as telas). Cada um tem opção própria em Aparência para sobrepor o tema. O tema *Lumière* usa todos.

## Novidades da versão screens-v12

- **Fila (tela Fila e fila lateral do Tocando agora):** ao atualizar por uma mudança, a seleção fica na faixa que foi **movida**; se a faixa foi **removida**, vai para a **anterior** (se era a primeira, para a seguinte).
  A remoção aparece na hora (sem esperar o MusicBee), então apertar remover várias vezes tira as faixas certas.
- **Destaque da seleção (Configurações → Tema → *Destaque da seleção*):** vale para o menu principal, configurações, menus de contexto, biblioteca e fila. Estilos:
  *barra lateral*, *barra + preenchimento*, *preenchimento sólido*, **degradê** (some para o lado oposto ao do texto: para a direita se o texto está à esquerda, para a esquerda se está à direita, e nas pontas se centralizado),
  *preto transparente*, *preto com degradê*, **bolinha**, **seta**, *sublinhado*, *contorno*, *pílula arredondada*, *brilho* e *nenhum*. "Padrão do tema" usa o campo `screens.highlight` do `theme.json`
  (aceita os mesmos nomes: `bar`, `both`, `fill`, `fade`, `dark`, `darkfade`, `dot`, `arrow`, `underline`, `outline`, `pill`, `glow`, `none`); `screens.highlightOpacity` controla a intensidade.
- **Novo tema "Lumière"** (elegante e minimalista): texto menor, título em Palatino, dourado champagne fixo, fundo escuro de cores da capa, ícones de linha fina, destaque em degradê e **brilhos cintilantes** (pontos e estrelas de quatro pontas que acendem e apagam e sobem devagar)
  além de um **reflexo de luz que atravessa o título** da faixa de tempos em tempos.
- **Efeitos em qualquer tema:** novo bloco `effects` no `theme.json` (`sparkles`, `sparkleCount`, `sparkleColor` = `accent` | `white` | `#RRGGBB`, `sparkleSize`, `sparkleSpeed`, `sparkleOpacity`, `sparkleLayer` = `front` | `back`, `shimmerTitle`).
  Em Configurações → Tema → *Efeito de brilhos*: padrão do tema / ligado / desligado (funciona com qualquer tema).

## Versão screens-v11 (retorno)

Foram **desfeitas** todas as tentativas de corrigir o travamento/tela preta ao voltar de um álbum com título em kanji/hangul (a causa era a rolagem até o álbum, e as tentativas só deixaram a biblioteca lenta):
a textura em cache das capas voltou, e saíram a proteção por item, a limpeza de texto das tags, o aviso de erro na lista e a opção de renderização por software.
Ficou o que foi pedido (escurecimento dos fundos, playlists, menu à direita...) e a correção da biblioteca presa em "carregando 0/0".

## Novidades da versão screens-v10

- **Biblioteca presa em "carregando 0/0" corrigida:** se o menu principal pedia a biblioteca (fundo de colagem/artistas) antes de o aplicativo conectar ao MusicBee, o pedido se perdia e ela nunca carregava.
  Agora o pedido espera a conexão e é enviado assim que ela existe; se a conexão cair no meio, recomeça sozinho ao voltar; e uma rede de segurança refaz o pedido se ficar parado por mais de 15 s.
  Páginas repetidas ou atrasadas são ignoradas.

## Novidades da versão screens-v9

- **Menu principal com o texto à direita:** o menu vai para o **canto direito da tela**, com a barra de seleção na borda direita de cada linha e o cartão do que está tocando passa para a esquerda.
- O item de configurações que abre a pasta com o `crash.log` se chama *Abrir a pasta de dados (configurações e crash.log)* (`%AppData%\\HtpcPlayer`).

## Novidades da versão screens-v8

- **Escurecimento dos fundos (artista, álbum e menu com colagem/fotos) corrigido:** a camada de escurecimento estava *embaixo* das imagens (Z-index), então nunca aparecia. Agora fica sempre por cima e segue o
  escurecimento do Tocando agora. Ela também some quando o fundo é removido (antes ficava um véu preto ao sair de uma página com fundo).
- **Playlists:** a lista de playlists não tem mais "Opções de exibição" nem "Opções da faixa" (só dentro de uma playlist aberta).
- **Ir para artista/álbum (Tocando agora):** sem as opções de escolher foto/fundo do artista (continuam nas Opções de exibição da biblioteca).

## Novidades da versão screens-v7

- O menu do botão **selecionar/voltar** na biblioteca agora sempre se chama **"Opções de exibição"** (antes mostrava o nome do álbum/artista). O ajuste "A numa faixa" virou **"Ao selecionar esta faixa:"**.
- As imagens de fundo das páginas do **artista** e do **álbum** (e do menu) seguem **exatamente o escurecimento do Tocando agora**: adaptativo (imagem clara escurece mais) + o ajuste de *Fundo → Ajuste do escurecimento*,
  sem o escurecimento extra das telas cheias.
- **Banir** saiu da fileira de controles e entrou na **tela de nota**: depois de "sem nota", aperte **←** mais uma vez para chegar ao ícone de banir (vermelho); **A** liga/desliga o banimento
  (numa faixa já banida a tela abre nessa opção). A tecla `B` e as Opções da faixa continuam valendo.
- O **contador** (ex.: "12 álbuns") nas telas da biblioteca e da fila fica alinhado com o **centro vertical** do texto das abas/título.

## Novidades da versão screens-v6

- **Dois botões de opções na biblioteca:** **Opções** (selecionar/voltar, `O`) = só aparência (ordenação, modo, tamanho, foto/fundo do artista, ir para a fila).
  **Opções da faixa** (**quadrado/X**, `T`) = ações do item selecionado: faixa (tocar só ela, fila, a seguir, favoritar, banir, "A numa faixa"), disco, álbum ou artista (tocar, embaralhar, fila, a seguir),
  e nas páginas do artista/álbum/playlist também "tocar tudo". O botão de adicionar à fila (`Q`) continua no teclado; no controle ele fica nas Opções da faixa.
- **Fila lateral do Tocando agora (←):** agora com as mesmas ações da tela Fila: **X** abre as opções (tocar agora, a seguir, mover para o fim, **reordenar**, favoritar, banir, remover), **Y** remove, **R3** favorita e `B` bane
  a faixa selecionada. **Reordenar** agarra a faixa (↑↓ movem, A solta, B cancela); só dá para mover faixas depois da que toca.
- **Aba Faixas com duração:** as durações são pedidas ao MusicBee aos poucos, só para as linhas que aparecem.
- **Busca por letra:** nas listas da biblioteca, **LT/RT** (ou `Ctrl+←/→`) pulam para o começo da letra anterior/seguinte (usa a letra do campo de ordenação: artista, título ou álbum).
- **Info do álbum:** o **tipo de lançamento** (Release Type) aparece depois do ano; o **MediaType** (LP, EP...) agora só serve para separar álbuns de mesmo nome e artista, e não aparece.
- Cartão do menu principal sem o nome do álbum; na lista de faixas do álbum o número sobe um pouco e o ponto tem metade do tamanho.

## Novidades da versão screens-v5

> Os recursos de **duração no álbum** e da **foto do MusicBee** exigem o **plugin 0.12.0**.

- **Escurecimento igual ao do resto do app:** os fundos das páginas do artista e do álbum e os fundos do menu (colagem e fotos de artistas) usam o mesmo escurecimento adaptativo do fundo do player
  (imagem clara escurece mais; vale o ajuste em *Fundo → Ajuste do escurecimento*) somado ao *Escurecimento das telas*.
- **Faixas (Opções `O`, numa faixa):** *tocar só esta faixa*, *adicionar só esta faixa à fila*, *favoritar* e **banir** (também a tecla `B`). Em Configurações → Biblioteca → Fila, *A numa faixa toca*:
  "dali em diante" (padrão) ou "só aquela faixa".
- **Foto do artista, em ordem:** a que você escolheu → a baixada pelo HTPC → **a que o MusicBee já tem** → a capa do álbum. A aba **Artistas** agora usa a foto baixada (busca só a foto, no máximo 2 por vez e só dos artistas que estão na tela).
- **Imagem de fundo do artista:** Opções → *Escolher a imagem de fundo do artista…* (também no **A** da biografia); fica guardada separada da foto e é a primeira usada no fundo da página do artista.
- **Duração das faixas na página do álbum** (pedida só para o álbum aberto, então a biblioteca continua carregando rápido).
- **Página do artista e do álbum:** sem o título acima da capa/foto (o painel ao lado já tem), sem o nome do álbum na segunda linha das faixas, e o **ponto** entre o número e o título ficou mais grosso e visível.
- **Aba Álbuns mais rápida:** as capas e fotos viram texturas (o WPF só as move ao rolar), mover o cursor só troca a moldura de seleção (não refaz textos nem pincéis) e saiu a animação de "crescer" ao selecionar.

## Novidades da versão screens-v4

> **Primeira compilação:** o projeto agora usa o pacote NuGet **NAudio** (captura de áudio do visualizador). O `dotnet build` baixa sozinho; precisa de internet nessa vez.
> Os recursos de fila, banir, tipo (MediaType), duração e "fechar o MusicBee ao sair" exigem o **plugin 0.11.0**.

**Corrigido**
- **Reordenar a fila** (veja o plugin 0.11.0): o log mostrou que `MoveFiles` do MusicBee lança erro ao mover para o fim e, em outros casos, não faz nada. Agora a fila depois da
  faixa tocando é refeita com `RemoveAt` + `QueueFilesLast` e conferida. **Só dá para mover faixas para depois da que toca**; para trazer uma anterior à frente use "tocar a seguir".
- **Grade de álbuns lenta:** rolar agora move um contêiner só (uma transformação), as capas e a cor delas são lidas/decodificadas em segundo plano, os pincéis são reaproveitados e as animações
  só rodam quando algo muda. **Voltar de um álbum** mantém o álbum no meio da tela (antes caía para baixo).
- **A borda de seleção cortada** nas capas grandes: as grades têm margem lateral.
- **Volume suave** sem aceleração: passo fixo de 5%, e ele **para assim que você solta** a tecla (antes continuava deslizando).
- **Tipo do álbum** agora vem do campo **MediaType** (LP, EP, Single...) do MusicBee (rótulo "MediaType", "Media" ou "Format" na coluna personalizada); álbuns de mesmo nome e artista com tipos diferentes ficam separados.
- **Configurações:** a última opção sumia. As duas colunas agora **rolam** e acompanham a seleção. Há mais categorias e **títulos de seção** dentro das longas.
- **Lista de faixas do álbum:** sem capa, aparece um **ponto** entre o número e o título. Com tamanho **abaixo de 80%** as capas das linhas somem sozinhas.

**Novo**
- **Menu principal:** alinhamento à **esquerda** por padrão (esquerda/centro/direita), título trocável ("HTPC Player", "Music Player", "MusicBee" ou oculto), e **fundo** com fotos de artistas que se revezam ou uma **colagem de capas** gerada (também salva em `%AppData%\HtpcPlayer\collage.jpg`). **Playlists** saiu do menu: virou a **4ª aba da biblioteca** (o atalho F4 abre essa aba).
- **Biblioteca:** **banir** faixas (tecla `B`; o MusicBee guarda "B" no campo Love/Ban) e **favoritar** (R3/`F`) direto nas listas e na página do álbum; **lembrar o artista/álbum aberto** ao trocar de aba;
  **cantos arredondados** (opção; os temas Soft Glass e Float já vêm arredondados); **fundo** nas páginas do artista (foto) e do álbum (capa desfocada ou cores); a **biografia** aparece na página do artista, abaixo da foto
  (o direcional direito rola); em álbuns de **vários discos** o segundo disco mostra a **capa do segundo disco**.
- **Foto do artista:** Opções → *Escolher a foto do artista…* (também no **A** da biografia) busca candidatas (TheAudioDB e Deezer), você escolhe e a foto fica **guardada** em `%AppData%\HtpcPlayer\Artists\…\custom.jpg`.
  (Não consegui substituir a foto *dentro* do MusicBee: a API de plugins não permite gravar fotos de artista.)
- **Fila lateral:** **←** no Tocando agora abre a fila (desliza da esquerda, como a biografia vem da direita); ↑↓ escolhem, **A** pula para a faixa, **→**/**B** fecham. Na fila: **duração** à direita, título mais forte e artista/álbum mais finos.
- **Letras:** alinhamento à **direita**, **cor da linha atual** (cor do texto, cor da capa ou 6 cores), **opacidade das linhas fora de foco** e **fonte** — tudo também no menu de segurar o triângulo.
- **Visualizador de espectro** (Configurações → Visualizador): na base, no topo ou como fundo; estilos barras, espelhado, linha, pontos e blocos; cores da capa, degradê, branco ou arco-íris; opacidade, número de barras e altura. Usa o áudio de saída do Windows (WASAPI).
- **MusicBee:** *fechar o MusicBee ao sair* e *manter o foco aqui depois que o MusicBee abrir* (só disputa o foco com o MusicBee, por ~30 s).
- **Outros:** idiomas com o **nome na própria língua**; ocultar a **versão** nas configurações e a **fonte da biografia**; **ícone** do app (hexágono de colmeia com uma nota, branco e minimalista).

## Novidades da versão screens-v3

**Reordenar a fila (refeito) e o log**
- Ao reordenar, a faixa se move só na tela; ao **soltar (A)** o app manda **um** comando ao MusicBee (**B** cancela e volta como estava). O plugin 0.10.0 tenta o
  comando nativo, **confere** o resultado lendo a fila e, se não ficou certo, refaz o trecho depois da faixa tocando. Se falhar, aparece um aviso.
- **O log do plugin** fica na pasta de dados do plugin, que depende da instalação do MusicBee (em instalações *portáteis* fica dentro da pasta do MusicBee,
  por isso não estava em `%AppData%`). Agora há três atalhos: MusicBee → Ferramentas → *HTPC Bridge: abrir pasta do log*; o botão na configuração do plugin;
  e, no app, Configurações → Avançado → *Abrir a pasta do log do plugin* (o plugin informa o caminho em `bridge.json`).

**Biblioteca**
- **Página do artista e do álbum** com painel lateral: capa grande (álbum) ou foto (artista) + informações. A lista de faixas do álbum agora mostra a capa
  (e, se quiser, uma capa em cada linha: Configurações → Biblioteca).
- **Ano com 4 dígitos** (de "2019-03-22" ou "22/03/2019" sai "2019"). **Tipo de lançamento** (campo "Release Type" do MusicBee) aparece na legenda do álbum
  ("2019 · EP"). **Discos:** álbuns com mais de um disco ganham um cabeçalho por disco ("Disco 2 — nome", usando o campo de nome do disco).
  **Álbuns com o mesmo nome e artista mas tipos diferentes** (ex.: *Álbum* e *Coletânea*) ficam separados.
  Esses dois campos vêm das colunas personalizadas do MusicBee (rótulo "Release Type" / "Disc"): veja a seção de campos personalizados do plugin.
- **Modos de visualização:** artistas e álbuns em **grade** ou **lista**; faixas em **lista** ou **compacta**; cada um com **tamanho** de 50% a 200%.
  Tudo no botão **Opções** (`O` / Back-View) em qualquer nível, e em Configurações → Biblioteca.
- **Legenda dos álbuns:** posição (**abaixo** da capa ou **sobre** ela), fundo (**cor da capa**, **preto transparente** ou **nenhum**), texto **à esquerda ou
  centralizado**, e se mostra o artista e "ano · tipo".
- **Dupla ordenação:** "ordenar por X, depois por Y" (cada uma crescente ou decrescente). Álbuns também ordenam por tipo de lançamento e nº de faixas.
- **Ir para a fila** a partir da página do artista/álbum: Opções → *Ir para a fila* (também *tocar tudo*, *embaralhar tudo*, *adicionar tudo à fila*);
  e na biografia há o botão **Fila ›** e a escolha no **A**.

**Letra de uma linha** agora segue o alinhamento escolhido (esquerda/centralizado), igual à rolante.

**Temas controlam tudo.** O `theme.json` ganhou a seção `screens` (veja `Themes/metro-dark/theme.json`, que traz todos os campos com os valores padrão):

| Campo | O que faz |
|---|---|
| `dim` | escurecimento atrás das telas (o usuário pode sobrepor) |
| `highlight`, `highlightOpacity`, `rowRadius` | como o item selecionado é marcado: `bar`, `fill`, `both` ou `none`; opacidade; canto das linhas |
| `panelColor`, `panelBorder`, `panelRadius` | cor, contorno e canto dos menus de contexto |
| `menuAlign`, `menuItemSize`, `menuItemHeight`, `menuCard` | menu principal: alinhamento (`left`/`center`), tamanhos e o cartão "tocando agora" |
| `titleSize`, `settingsTitleSize`, `settingsCategorySize`, `settingsRowSize`, `pageMarginX` | tamanhos de texto e margens das telas |
| `library.*` | padrões da biblioteca: `artistsView`, `albumsView`, `tracksView`, `*Scale`, `albumCaption`, `albumCaptionBackground`, `albumCaptionAlign`, `albumShowArtist`, `albumShowMeta`, `albumTrackCovers` |

O que o usuário muda nas configurações vale sobre o tema; "Padrão do tema" volta ao valor do `theme.json`.

## Novidades da versão screens-v2

**Botões (controle) e teclas**
- O app **abre no menu principal** (Janela → Tela inicial permite abrir direto no Tocando agora).
- **Círculo / B / Esc** no Tocando agora abre o **menu principal**. **Start / F2** abre as **configurações**. **Tab** abre o menu de qualquer tela.
- No menu principal, **triângulo / Y** vai direto ao Tocando agora (o cartão à direita mostra o que está tocando).
- No Tocando agora, **tocar** o triângulo/Y (ou L) liga/desliga a letra; **segurar** (~0,5 s) abre as **opções da letra**
  (estilo, tamanho, alinhamento, itálico, negrito, atraso, esconder extras).
- **Opções** (`O` / botão Back-View do controle): na biblioteca abre a **ordenação** (por aba: nome / nº de álbuns / nº de faixas;
  artista / título / ano; título / artista / álbum / ano / nota / gênero; crescente ou decrescente, guardado nas configurações);
  na fila abre as ações da faixa.

**Fila e adicionar à fila**
- **X / Q** abre "adicionar à fila": *tocar a seguir*, *adicionar ao fim*, *tocar agora (substitui a fila)* ou *tocar embaralhado*.
  Em Player → *Botão de adicionar à fila* dá para pular a pergunta (sempre a seguir / sempre ao fim). **N** adiciona direto como próxima.
- Na **fila**: **R3/F** favorita a faixa, **Opções** mostra *tocar agora, tocar a seguir, mover para o fim, reordenar, favoritar, remover*.
  **Reordenar** "agarra" a faixa: ↑ ↓ movem, A solta. Exige o plugin 0.9.0.

**Biografia do artista**
- Fundo **transparente** (com sombra nos textos para continuar legível; ajustável em Aparência → *Fundo da biografia*).
- **Pular para o artista ou o álbum**: botões no painel (mouse) ou **A** (abre a escolha). A biblioteca abre direto no artista/álbum e **Voltar** retorna.
- Rolagem **suave**. Na primeira faixa da fila mostra as **duas próximas** (e na última, as duas anteriores).

**Outros**
- **Volume suave** (Player): o volume sobe/desce em curva e **acelera** enquanto você segura a tecla ou o direcional.
- **MAIÚSCULAS** opcional para menus/categorias/títulos e, separado, para as abas da biblioteca. Textos do menu agora em Title Case ("Tocando Agora", "Fila de Reprodução").

**Plugin 0.9.0:** Ferramentas → *HTPC Bridge: abrir página de teste* abre a página HTML de teste já conectada.

## Telas, menu e navegação (versão screens-v1)

O **Tocando agora** não tem mais "foco" nos botões: cada função tem o seu atalho (o rodapé mostra os principais).
Setas/direcional: **↑ ↓** volume, **→** abre a biografia do artista, **←** fecha.

**Menu principal** (tecla de menu, `F2` / Start): Tocando agora, Biblioteca, Playlists, Fila de reprodução, Configurações e Sair.
**A / Enter** abre, **B / Esc** volta. Cada entrada mostra o seu atalho direto, que funciona de qualquer tela
(padrão: `F1` Tocando agora, `F3` Biblioteca, `F4` Playlists, `F5` Fila, `F6` Configurações; tudo regravável em *Personalizar controles*).

**Biblioteca** tem três abas (**LB/RB** ou `PageUp/PageDown` trocam): **Artistas do álbum**, **Álbuns** e **Faixas**.
Artista → álbuns do artista → faixas do álbum; Álbum → faixas. **A** abre ou toca (a partir da faixa escolhida), **X / Q** adiciona à fila,
**B** sobe um nível. As capas são pedidas ao MusicBee aos poucos e guardadas em `%AppData%\HtpcPlayer\Covers`, então da segunda vez abre na hora.

**Playlists** e **Fila**: **A** toca/abre; na fila, **Y / Delete** remove e **A** pula para a faixa (a fila é refeita a partir dela).

**Biografia do artista** (→ no Tocando agora): o conteúdo desliza para a esquerda e o painel entra pela direita com a foto (círculo, squircle ou
quadrado arredondado, à sua escolha), a biografia (↑ ↓ rolam) e a faixa anterior e a próxima da fila. Foto, fan arts e biografia vêm do TheAudioDB
(com Deezer e Wikipedia de reserva), no idioma do app, e ficam em `%AppData%\HtpcPlayer\Artists` (30 dias). Precisa de internet só na primeira vez de cada artista.

**Fundo com fotos do artista**: Configurações → Aparência → Fundo → *Fotos do artista (rotativas)*. Troca a cada N segundos (configurável); sem fotos
do artista, usa a capa desfocada.

**Tela de abertura** com fade (desligável em Janela). Qualquer tecla a dispensa.

## Configurações (agora em tela cheia, com categorias)

À esquerda as categorias (**Aparência, Fontes, Letras, Player, Controles e guias, Janela, MusicBee, Avançado**), à direita as opções da categoria.
**↑ ↓** escolhem a categoria, **→ / A** entram nas opções, **← / B** voltam. Não há moldura: o fundo da tela cheia é o próprio fundo do player com um
escurecimento extra que você ajusta em *Aparência → Escurecimento das telas* (vale também para menu, biblioteca, playlists e fila).

**Fontes**: *Fonte dos menus* e *Fonte da letra* separadas. A lista traz as fontes comuns instaladas; para usar outra, coloque o `.ttf/.otf` em
`%AppData%\HtpcPlayer\Fonts` (botão em Avançado) e ela aparece na lista marcada com ★. Também dá para escrever o nome de qualquer fonte instalada em
`config.json` (`menuFont`, `lyricsFont`).

**Letras → Alinhamento**: padrão do tema, esquerda ou **centralizada** (vale para a letra rolante e a de uma linha).

## Tema "Float"

Sem o quadro de vidro em volta, capa menor à direita, botões menores e bem espaçados. Escolha em *Aparência → Tema*. Os tamanhos vêm do
`theme.json` (`layout.controlButtonSize`, `playButtonSize`, `controlSpacing`, `controlSize`), então qualquer tema seu pode usar os mesmos ajustes.

## Se algo não funciona

- **O programa fecha ou dá erro:** agora os erros inesperados são gravados em `%AppData%\HtpcPlayer\crash.log` (com a pilha completa) e o programa tenta continuar aberto.
  Abra Configurações → Avançado → *Abrir a pasta de dados (configurações e crash.log)* — é a pasta `%AppData%\\HtpcPlayer` — e envie o `crash.log`.

- **Letra que "sumia depois de umas 8 linhas" (corrigido na lyrics-v5).** A lista de linhas ficava num Grid; o WPF dava a ela uma
  "fatia" do tamanho da área visível e cortava o que passasse disso, no sistema de coordenadas da própria lista. Como a rolagem é uma
  transformação, o corte andava junto com o texto e só as primeiras ~8 linhas de qualquer música podiam aparecer. Agora a lista mora
  num Canvas (que não corta os filhos) e só o painel externo limita a área visível.

- **Qual versão está rodando?** O nome da versão aparece ao lado do título em Configurações (agora `lyrics-v5`). Se não aparecer,
  os arquivos novos não foram usados.
- **Painel de diagnóstico: F9.** Mostra, ao vivo, o estado da letra (linhas, linha atual, posição, quantas linhas estão visíveis), o
  tamanho da área da letra e o estado do bloco de estrelas/volume. Se a letra sumir, aperte F9 e mande uma captura de tela.

## Limitações

- Biblioteca: as faixas são lidas inteiras na primeira abertura (500 por vez; bibliotecas grandes levam alguns segundos). Não há busca por texto ainda.
- Fila: pular para uma faixa refaz a fila a partir dela (as anteriores saem da lista). Exige o plugin 0.8.0 ou mais novo.
- Artistas: dependem de internet e do TheAudioDB; artistas pouco conhecidos podem não ter foto nem biografia.

- Não consegui compilar nem rodar nada aqui: é código novo, sem teste. Se o `dotnet build` apontar erro, mande a mensagem inteira.
- Só XInput (Xbox e compatíveis, inclusive controles PlayStation via Steam Input/DS4Windows). DirectInput nativo entra depois.
- Modo de abertura "escondido" depende de o MusicBee mostrar a janela de forma comum; se ele reaparecer, use "Minimizado".

## Versão screens-v31

**Mini player**
- Configurações do mini com **abas** (Aparência · Tocando agora · Janela · Comportamento); troque com LB/RB ou clicando. As mesmas seções aparecem em Configurações → Mini player.
- **Tamanho da janela** (60% a 180%; limitado ao que cabe na tela).
- Opção para **esconder "Abrir o player principal"** do menu do mini e para **desativar segurar Voltar** para abri-lo (a dica some junto).
- **Letra em lista abaixo da barra de volume** (opção); a barra de volume ganhou o **ícone de alto-falante**; o espaço entre o volume e o "A seguir" ficou bem menor.
- "A seguir" com **capa** (opção) e fundo **translúcido, branco ou preto**.

**Saída e transições**
- Sair pelo player principal mostra uma **tela de despedida** com fade (opção em Configurações → Geral); sair pelo mini usa o fade do próprio mini. Ao entrar no mini, o principal esmaece antes de sumir, e volta com fade.

**Biblioteca**
- A aba **Faixas** e a **página do álbum** agora têm tamanho e capa ao lado **separados** (Configurações → Biblioteca e menu "opções de exibição").

**Aparência / visualizador / sons**
- Destaque **Pílula** mais suave (degradê esmaecido).
- Visualizador: estilo **Círculo**, posição **Meio da tela**, até **256 barras** e altura de até 700 px.
- Pacote de sons **subtle**: notas graves e longas, sem "bips".

## Versão screens-v32

**Mini player**
- O cartão **"A seguir" fica sempre embaixo**. Fundo do cartão: translúcido, **combinar com o tema/capa** (substitui o branco) ou **preto transparente**.
- Opção de **letra de uma linha só**, valendo para a letra abaixo do volume e para a letra sobre a capa.
- O escurecimento sobre a capa agora **segue o canto arredondado** da capa.
- A lista de letra abaixo do volume não usa mais a máscara (que a escondia).
- O teclado de busca do mini agora cabe na janela.
- "Sair" no menu do mini sai direto (sem confirmação). **Círculo/B no menu do mini só esconde o mini player** e o programa continua na **bandeja do sistema** (clique no ícone para abrir o principal; botão direito: abrir principal/mini ou sair).

**Principal**
- Opção **Minimizar para a bandeja** (Configurações → Geral).
- **Tela de abertura personalizável** (Configurações → Geral → Tela de abertura): título, mensagem de despedida, fundo (cor sólida, última capa tocada, última foto de artista ou o último mosaico de álbuns), escurecimento da imagem, cores do fundo, do texto e da linha, e uma prévia. As imagens de fundo são guardadas em %AppData%\HtpcPlayer (a capa e a foto só são guardadas enquanto a opção correspondente está ativa).

## Versão screens-v33

**Mini player — letra**
- As opções de letra do mini foram removidas. A letra fica **sempre abaixo da barra de volume**: **uma linha** quando é sincronizada, **lista rolando** quando não é. **Triângulo/Y** (ou clicar na capa) só liga e desliga a letra.
- Novas opções (aba "Tocando agora"): **porcentagem do volume** e **bolinha no fim da barra de progresso** (indica o ponto atual).
- Cartão "A seguir" preto agora com cerca de 25% de opacidade.

## Versão screens-v34

- A letra do mini player voltou ao comportamento original: **lista rolando no lugar da capa** (ou **sobre a capa** com o escurecimento, pela opção "letra sobre a capa"), com as duas linhas de letra aparecendo quando a lista está fechada. Triângulo/Y e clicar na capa ligam e desligam. As opções de letra abaixo do volume e de uma linha foram removidas.
- Continuam: porcentagem do volume, bolinha na barra de progresso, "A seguir" sempre embaixo (capa, fundo combinando ou preto a 25%).

## Versão screens-v35

**Mini player**
- Opção **letra em itálico**. As duas linhas de letra (quando a lista não está aberta) agora ficam realmente **abaixo da barra de volume**.
- Reforcei a letra sobre a capa (recalcula posição e cores ao ligar/trocar o modo).

**Biblioteca — álbuns**
- **Favoritar álbum** e **dar nota ao álbum** (1–5 estrelas), guardados só no HTPC Player (arquivo `album_marks.json` em %AppData%\HtpcPlayer). Use as opções da faixa (quadrado/X/T) num álbum da lista ou na página do álbum. A nota e o ♥ aparecem junto do ano/tipo do álbum.
- Nova aba **Favoritos** (álbuns favoritos; liga/desliga em Configurações → Biblioteca). Ela aceita ordenação e busca.
- **Filtro** da aba Álbuns: todos · só favoritos · só com nota (menu "opções de exibição" ou Configurações → Biblioteca); vale também para os resultados da busca.

**Teclado na tela (busca)**
- Em Configurações → Busca: **transparência** do painel, **escurecimento** do fundo e formato **cartão no centro** ou **largura toda colado na base da tela**. No mini player o teclado ficou mais compacto.

## Versão screens-v36

**Teclado na tela**
- Teclado na base da tela com **altura das teclas ajustável** (Configurações → Busca) e opção para **esconder o fundo de cada tecla**.
- O **guia de botões do teclado** agora aparece dentro do próprio teclado (principal e mini) e substitui o guia geral enquanto ele está aberto.
- O mini player segue o estilo do teclado do principal (formato centro/base, transparência, escurecimento, fundo das teclas), em tamanho compacto.
- Opção **desfoque extra** atrás dos menus e do teclado (principal e mini).

**Mini player**
- Letra sobre a capa: o texto agora é sempre claro sobre o escurecimento e o tema é aplicado antes de desenhar (antes podia ficar escuro sobre escuro e "sumir").
- **Favoritar e dar nota ao álbum** também no mini (opções da biblioteca do mini).

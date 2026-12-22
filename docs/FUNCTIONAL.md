# Funcionalidades

Este documento cobre os dois aplicativos, que trabalham sobre as mesmas pastas e o mesmo `trip.json`:

- **App Windows** (`UltraViagem.App`): todas as seções abaixo, até "Orçamento".
- **App Android** (`UltraViagem.Android`): seção [App Android](#app-android), no final.

## Campos De Texto

Em todo o app Windows, os campos de texto editáveis (de uma ou de várias linhas) selecionam o conteúdo inteiro ao receber o foco por `Tab` ou ao abrir uma edição (quando o cursor já cai no campo), para que digitar substitua o valor.

- O foco por clique não seleciona: o clique posiciona o cursor ou seleciona com arraste, normalmente. Clique triplo seleciona tudo.
- Campos somente leitura ficam de fora.
- Implementado em `App.xaml.cs` (tratadores de classe para `TextBox`).

## Menu Lateral (Sidebar)

Itens, nesta ordem: **Visão Geral**, **Dados da viagem**, **Roteiro**, **Gastos**, **Dicas**, **Tarefas**, **Mapa**, **Arquivos** e **Exportar PDF** (ação, não tela: abre o mesmo diálogo do botão da Visão Geral). Embaixo ficam Configurações e Sobre.

A sidebar é colapsável: clicar no logo + nome do app alterna entre o modo expandido (220 px) e o modo colapsado (68 px) com animação suave.

- **Modo expandido**: ícone + label de cada item, logo com nome "UltraViagem" e painel de repositório visível.
- **Modo colapsado**: apenas os ícones, centralizados horizontalmente; o painel de repositório é substituído por um ícone de pasta que abre a pasta diretamente.
- O estado (expandido/colapsado) é salvo em `%APPDATA%\UltraViagem\settings.json` e restaurado na próxima abertura.

## Seleção De Repositório

O usuário escolhe uma pasta raiz onde ficam as viagens. O caminho é salvo em:

```text
%APPDATA%\UltraViagem\settings.json
```

Na sidebar expandida, o caminho do repositório aparece como link clicável para abrir a pasta.

## Seleção De Viagem

O botão superior com a viagem atual abre a janela de seleção. Ele exibe ícone de mala, nome da viagem, período com duração em dias e um indicador de abertura.
A janela:

- mostra viagens favoritas no topo;
- agrupa demais viagens por ano;
- permite marcar/desmarcar favoritas com estrela amarela quando marcada;
- permite iniciar criação de nova viagem.

Ao criar uma viagem, a pasta é nomeada com o ano e mês da data inicial, seguidos pelo nome normalizado da viagem, no formato `yyyy-mm-nome-da-viagem`.

## Dados Da Viagem

O botão `Dados da viagem` abre uma tela interna com:

- nome;
- data inicial (editável via calendário);
- data final (somente leitura — calculada automaticamente como data inicial + número de dias do roteiro ativo); um botão **Alterar data** permite deslocar toda a sequência de dias: a data inicial é ajustada e todas as datas derivadas são recalculadas;
- pessoas;
- moeda base;
- casas decimais para cotações (controla a precisão das taxas exibidas na aba Moedas);
- caminho completo da pasta da viagem.

A data inicial é editada por controle de calendário. A tela permite renomear apenas a pasta da viagem dentro do repositório atual, sem alterar a pasta raiz escolhida.

A tela segue o mesmo padrão dos demais painéis internos, com ícone, título, botão `<` para voltar e, no rodapé:

- botão `Salvar Dados` (direita);
- botão `Copiar Viagem` (direita) — abre modal pré-preenchido com "Cópia de [Nome]"; ao confirmar, cria nova pasta com cópia integral do conteúdo e abre a nova viagem;
- botão `Excluir Viagem` (esquerda, destrutivo) — exige confirmação; remove a pasta da viagem e volta à tela de seleção.

Ao trocar de viagem, o painel de dados é atualizado automaticamente para refletir a viagem carregada.

## Arquivo Ocupado

Quando o `trip.json` ou o `config.json` está ocupado (sincronização do Drive, outra cópia do app) ou inacessível, o app não fecha:

- a leitura e a gravação são repetidas por alguns instantes;
- se a viagem ainda assim não for gravada, a barra de status avisa "ALTERAÇÕES NÃO SALVAS" e o app tenta de novo a cada 2 segundos, até conseguir ("Alterações pendentes salvas às HH:mm"); dá para continuar editando ou abrir outra viagem enquanto isso;
- fechar o app com alterações pendentes pede confirmação (o padrão é não fechar);
- se a viagem não puder ser aberta, a barra de status avisa e basta selecioná-la de novo;
- sem acesso ao `config.json`, só favoritos e viagens recentes deixam de ser carregados ou atualizados, com aviso.

## Sobre

O item `! Sobre` no menu lateral abre uma janela modal com:

- nome do aplicativo;
- versão;
- data do build lida do assembly compilado;
- autor: `Marcus Siqueira via ChatGPT Codex`;
- descrição curta do app.

## Visão Geral

A visão geral resume:

- roteiro por dia;
- tarefas pendentes/concluídas;
- gastos estimados, pagos e pendentes;
- mapa do Google My Maps;
- dicas;
- arquivos.

O cabeçalho da visão geral exibe o título da viagem, uma estrela de favorito clicável e o período com duração inclusiva em dias.
As telas internas de cards ativos, como `Tarefas`, `Dicas` e `Arquivos`, têm um botão `<` no cabeçalho para voltar à visão geral.
Na visão geral, todos os cabeçalhos de card são clicáveis (cursor de mão, efeito hover) e navegam para a tela correspondente. Não há botões `>` nos cards.

### Card de roteiro na visão geral

O card de roteiro exibe um scroll horizontal com um card fixo de 210×240 px por dia do itinerário ativo. O cabeçalho da seção é clicável e navega para o painel de roteiro. Cada card de dia mostra:

- **Círculo numerado** (número do dia, cor de acento) e **título** do dia na primeira linha.
- **Imagem de capa** (60×60 px): buscada automaticamente no Wikimedia Commons/Wikipedia com base no `CardTitle` do dia (resumo ou nome do pernoite). Cacheada localmente em `.cache/day-{hash}-{offset}.jpg`. Ao passar o mouse, um botão ↻ discreto permite recarregar (cada recarga busca um resultado diferente via `sroffset`). Enquanto sem imagem, exibe um emoji de câmera. As imagens são recarregadas automaticamente ao trocar de versão do roteiro. Quando o `CardTitle` muda, a imagem é rebuscada em background sem apagar a anterior até a nova estar pronta.
- **CardTitle**: resumo do dia se preenchido; caso contrário, título da atividade `Pernoite`.
- **PernoiteLabel**: 🛏 + "Pernoite em {nome}" — exibido quando existe atividade do tipo `Pernoite`; o texto quebra se necessário.
- **Lista de atividades** dinâmica que preenche o espaço restante do card (clipada automaticamente). Exibe atividades ordenadas por slot, excluindo tipos `Refeição` e `Pernoite`. Cada item mostra `OverviewIcon` e título.
  - Ícones padrão: 📍 para tipos não especificados, ícone customizado quando definido.

O scroll horizontal responde ao rolar do mouse (wheel vertical é convertido em scroll horizontal).
Clicar em qualquer área do card também navega para o painel de roteiro.

## Tarefas

Tarefas têm:

- título;
- categoria (opcional);
- status: `pending` ou `done`;
- notas.

Na visão geral, cada tarefa tem uma chave liga/desliga (menor) e a concluída aparece cinza e riscada.

Na tela de tarefas:

- a lista é única, sem painel lateral de edição;
- é possível filtrar todas, pendentes e concluídas;
- o topo da tela mantém apenas a ação global `+ Nova Tarefa`;
- as tarefas ficam agrupadas por categoria, como os gastos: cabeçalho com o nome da categoria e "X de Y concluídas"; tarefas sem categoria vão para **Outros**; os grupos seguem a ordem em que cada categoria aparece na lista;
- cada card mostra a chave de conclusão (mesmo estilo da chave de ativo dos gastos), título e notas (notas só aparecem se preenchidas);
- nas notas, endereços web (`http://`/`https://`) viram links que abrem no navegador padrão, no mesmo estilo do link das Dicas (cor de destaque, sem sublinhado, mais claro ao passar o mouse); a pontuação final fica fora do link, como no PDF;
- tarefa concluída fica com título e notas em cinza e riscados (os links continuam clicáveis);
- a chave alterna o status entre `pending` e `done` (não há campo de status em edição);
- cada card tem ações por ícone para editar e excluir, no mesmo padrão da tela de gastos;
- ao acionar editar (ou criar uma tarefa nova), o card expande mostrando os campos `Título`, `Categoria` e `Notas` inline, com o cursor no `Título` e o texto selecionado;
- os botões de ação trocam para aceitar (✓) e rejeitar (×) enquanto a edição está aberta;
- `Enter` aceita a edição; `Shift+Enter` quebra linha no campo `Notas`; `Esc` descarta;
- duplo clique no card também alterna entre editar e descartar;
- aceitar persiste imediatamente e fecha o editor; se a categoria mudou, a tarefa passa para o grupo correspondente (o reagrupamento espera o fim da edição, para o card não pular enquanto se digita);
- rejeitar restaura os valores anteriores (ou descarta a tarefa se ela acabou de ser criada);
- excluir remove a tarefa imediatamente e salva;
- como em gastos, arrastar um card reordena dentro da própria categoria, e arrastar o cabeçalho move a categoria inteira (inclusive as tarefas escondidas pelo filtro);
- soltar um card em outra categoria muda a categoria da tarefa: ela entra na posição do card alvo ou, se solta no cabeçalho ou no espaço do grupo, no fim dele (soltar em **Outros** deixa a categoria vazia); com `Ctrl`, a cópia é que vai para a outra categoria e a original fica onde estava;
- arrastar com `Ctrl` pressionado copia a tarefa (cursor com "+"): a cópia, com título, categoria, notas e status, entra onde for solta;
- botão `Salvar Tarefas` no rodapé da tela.

## Dicas

Dicas usam a lista `links` do `trip.json`.

Na visão geral:

- aparece um card compacto com as primeiras dicas;
- o texto da dica aparece em várias linhas, com os endereços web clicáveis (como na tela de dicas);
- o cabeçalho do card é clicável e abre a tela completa.

Na tela de dicas:

- lista compacta de cards com nome e texto/link, agrupada por categoria como tarefas e gastos: cabeçalho com o nome da categoria e a contagem ("3 dicas"); sem categoria = **Outros**; os grupos seguem a ordem em que cada categoria aparece;
- botão `+ Nova Dica`;
- o texto da dica pode ter várias linhas e mistura texto e links: endereços web (`http://`/`https://`) dentro do texto viram links clicáveis, no mesmo estilo das notas das tarefas; o nome fica no topo do card, alinhado à primeira linha;
- o lápis coloca o card em edição inline, com os campos nome, categoria (com o texto "Categoria" em cinza quando vazio) e texto/link;
- ao aplicar a edição, se a categoria mudou, a dica passa para o grupo correspondente (o reagrupamento espera o fim da edição);
- `F2` edita o card selecionado;
- `Enter` aplica a edição; `Shift+Enter` no campo de texto quebra a linha (colar texto com várias linhas mantém todas);
- `Esc` descarta a edição;
- sair do foco aplica a edição;
- duplo clique no espaço do nome ou texto/link entra em edição (o duplo clique num link não entra em edição);
- ao entrar em edição (dica nova ou existente), o cursor já cai no campo do nome, com o texto selecionado;
- cada card tem ação para excluir;
- arrastar um card reordena dentro da categoria; arrastar o cabeçalho move a categoria inteira;
- soltar um card em outra categoria muda a categoria da dica (no lugar do card alvo, ou no fim do grupo se solto no cabeçalho ou no espaço dele; soltar em **Outros** deixa a categoria vazia);
- arrastar com `Ctrl` pressionado copia a dica (cursor com "+"): a cópia entra onde for solta, na categoria do destino;
- botão `Salvar Dicas`;
- autosave em alterações.

## Arquivos

Arquivos são representados em `attachments` no `trip.json`.

Na visão geral:

- aparece um card compacto com os primeiros arquivos;
- cada arquivo exibe ícone, nome, tipo e tamanho;
- o nome do arquivo é clicável para abrir o arquivo;
- o cabeçalho do card é clicável e abre a tela completa.

### Verificação de consistência ao abrir viagem

Ao abrir uma viagem, o app verifica automaticamente dois cenários e exibe um dialog para cada um que se aplique (em sequência):

1. **Arquivos sem vínculo** — arquivos presentes na pasta da viagem que não estão listados nos anexos. Opções: *Incorporar tudo* (adiciona todos aos anexos), *Excluir da pasta* (apaga os arquivos do disco) ou *Não fazer nada*.
2. **Anexos não encontrados** — arquivos listados nos anexos cujo arquivo físico não existe mais na pasta. Opções: *Remover da lista* (remove as entradas do `trip.json`) ou *Não fazer nada*.

Na tela de arquivos:

- é possível anexar arquivos por botão;
- é possível anexar arquivos por drag-and-drop em qualquer área da seção; soltos sobre um grupo da lista (cabeçalho, card ou espaço do grupo), já entram na categoria dele (em **Outros**, sem categoria), no fim do grupo;
- os arquivos anexados são copiados para a pasta da viagem;
- a lista visual mostra cada arquivo como um card compacto com ícone do tipo de arquivo configurado no Windows, nome, tipo e tamanho;
- a lista é agrupada por categoria, como Dicas: cabeçalho com o nome da categoria e a contagem ("3 arquivos"); sem categoria = **Outros**; a categoria fica só no `trip.json` (o arquivo continua na pasta da viagem, sem subpastas);
- clicar no card seleciona o arquivo;
- o topo da tela mantém apenas a ação global `+ Anexar arquivos`;
- duplo clique no card abre o arquivo no aplicativo padrão do Windows;
- cada card tem ações por ícone para renomear e excluir;
- os ícones de ação têm tooltip;
- o botão de renomear (ou a tecla `F2`) abre a edição inline com o nome do arquivo e a categoria (com o texto "Categoria" em cinza quando vazia); ao aplicar, se a categoria mudou, o arquivo passa para o grupo dela;
- `Enter` aplica a edição;
- `Esc` descarta a edição;
- sair do foco aplica a edição;
- arrastar um card reordena dentro da categoria; arrastar o cabeçalho move a categoria inteira; soltar um card em outra categoria muda a categoria do arquivo (no lugar do card alvo, ou no fim do grupo); não há cópia com `Ctrl`, porque o arquivo é um só;
- ao salvar, o arquivo físico também é renomeado na pasta da viagem;
- é possível excluir o arquivo selecionado;
- ao excluir, o arquivo é removido da lista e apagado fisicamente da pasta da viagem;
- a remoção exige confirmação;
- a tecla `Delete` exclui o arquivo selecionado, também com confirmação.

## Mapa

O app usa `MyMapsUrl` no `trip.json` para exibir um mapa público do Google My Maps.

Na tela de mapa:

- o usuário cola ou edita o link público do Google My Maps;
- o link é salvo ao pressionar `Enter`, sair do campo ou clicar em `Salvar URL`;
- o app transforma links de edição/visualização do My Maps em URL pública embutida (`/maps/d/embed?mid=...`);
- o mapa é exibido dentro do app usando WebView2;
- o botão `Abrir no navegador` abre o link original no navegador padrão.

Na visão geral:

- o card de mapa exibe o mesmo mapa embutido em formato compacto via WebView2;
- o cabeçalho do card é clicável e abre a tela completa de mapa;
- o header nativo do Google My Maps é ocultado via injeção de CSS após carregamento.

O botão **Salvar URL** sempre força o recarregamento do mapa (navega para `about:blank` e depois para a URL), garantindo que o estado de zoom do Google My Maps seja reiniciado mesmo que a URL não tenha mudado.

A edição do mapa, rotas, camadas e pontos é feita no próprio Google My Maps. O app não edita o conteúdo do mapa nem exporta KML.

## Roteiro

O roteiro (itinerário) é uma linha do tempo visual baseada em blocos por dia. Cada viagem tem um número configurável de blocos por dia (`ItinerarySlotsPerDay`, padrão 16), editável nos Dados da Viagem. O campo `ShowItineraryGrid` (padrão `false`) ativa linhas verticais divisórias de slot no canvas de cada dia e do banco; pode ser ativado ou desativado em Dados da Viagem.

### Versões de roteiro

Cada viagem pode ter múltiplas versões independentes do roteiro, armazenadas em `itineraryVersions` no `trip.json`. Cada versão possui dias, atividades e banco próprios.

- Uma barra de abas exibida abaixo do cabeçalho do painel lista as versões existentes.
- A versão ativa tem fundo branco (`PanelBackground`) e borda de destaque (`AccentBrush`); as demais ficam com fundo `SidebarPanelBackground`.
- Clicar em uma aba inativa salva a versão atual e carrega a versão selecionada.
- Duplo-clique na aba inicia renomeação inline; `Enter` ou perda de foco confirma; `Esc` cancela.
- O botão `+ Nova versão` cria uma versão vazia.
- O botão `⧉ Duplicar` cria uma cópia independente da versão ativa com todos os dias, atividades e banco.
- O botão de lixeira em cada aba exclui a versão com confirmação; a última versão não pode ser excluída.
- Ao trocar de versão, qualquer edição aberta de dia ou atividade é descartada.
- Viagens criadas antes da funcionalidade são migradas automaticamente: o roteiro existente vira "Versão 1".
- `activeVersionId` no `trip.json` indica a versão ativa; os campos legados (`itinerary`, `bankRows`, `bankActivities`) espelham a versão ativa após cada salvamento para compatibilidade com versões antigas do app.

### Dias

- Cada dia tem um **resumo** de texto livre editável. Título ("Dia N") e data são **computados** automaticamente a partir do índice do dia e da data de início da viagem — não são campos livres.
- O botão `+ Dia` adiciona um novo dia ao final.
- Clicar duas vezes no painel do nome do dia entra em modo de edição: apenas o campo `Resumo` fica editável. Enter confirma; Esc cancela. Um segundo duplo-clique cancela a edição.
- O botão `🗑️ Excluir Dia` aparece na própria forma de edição; a exclusão pede confirmação.
- O dia em edição recebe borda de destaque (AccentBrush) e os demais dias ficam esmaecidos (opacidade 0,35).
- **Reordenar dias**: passe o mouse sobre o cabeçalho de qualquer dia para revelar o ícone de arrastar (⠿) à esquerda. Arraste-o verticalmente para mover o dia na sequência; ao soltar, o roteiro é salvo. As datas e títulos de todos os dias são recalculados automaticamente após a reordenação.

### Atividades

Cada atividade tem:

- **Título**;
- **Tipo** (`Atividade`, `Refeição` ou `Pernoite`): determina o estilo visual do bloco;
- **Ícone** (emoji livre, opcional);
- **Cor** (cor de fundo do bloco, hex);
- **Slot de início** (`StartSlot`): posição horizontal no canvas do dia;
- **Duração em slots** (`DurationSlots`): largura do bloco;
- **Detalhes** (texto livre, opcional);
- **Dados adicionais** (texto livre, opcional).

No editor inline, Detalhes e Dados adicionais ocupam a largura toda, um abaixo do outro; Dados adicionais tem altura mínima de três linhas e cresce conforme o conteúdo. Nos dois campos, Shift+Enter quebra a linha e colar texto com várias linhas mantém todas as linhas.

Atividades do tipo `Pernoite` são exibidas com bordas arredondadas (pílula) e padding vertical reduzido para indicar visualmente a hospedagem.

### Canvas do dia

O canvas de cada dia representa visualmente todos os slots do dia em uma faixa horizontal. Três bandas decorativas mostram os períodos do dia:

- **Manhã** (slots 0 a 5): fundo azul-claro;
- **Tarde** (slots 6 a 11): fundo laranja-claro;
- **Noite** (slots 12 em diante): fundo roxo-claro.

As atividades são blocos coloridos absolutos sobre o canvas. A cor de fundo é definida individualmente por atividade; a cor do texto é calculada automaticamente (branco ou escuro) para contraste.

### Drag e redimensionamento

- **Mover**: clicar no centro do bloco e arrastar altera o `StartSlot`; o bloco encaixa no slot mais próximo durante o arraste.
- **Redimensionar**: clicar e arrastar na borda direita do bloco (área de ~10 px) altera o `DurationSlots`.
- **Mover entre dias**: arrastar um bloco sobre outro dia (destaque em azul) o transfere para aquele dia com recálculo do slot de destino.
- **Mover entre banco e dia**: arrastar um bloco do banco para um dia (ou vice-versa) o transfere entre os contextos.
- **Copiar arrastando**: com `Ctrl` pressionado durante o arraste (antes ou depois de começar, como nas outras telas), uma cópia do bloco (mesmos dados, inclusive a pendência) fica na posição de origem e o bloco arrastado vai para onde for solto — no mesmo dia, para outro dia ou para o banco. Soltar o `Ctrl` antes de soltar o mouse volta a ser mover. Soltar o bloco exatamente na posição de origem descarta a cópia.
- **Empilhamento**: o bloco arrastado (movido ou copiado) fica sempre por cima dos demais, durante o arraste e depois de solto — se cair sobre um bloco existente, é o que fica visível.
- **Cursor do arraste**: o arraste de blocos usa os cursores padrão de arrastar do Windows — mover, ou copiar (com "+") quando o `Ctrl` está pressionado —, os mesmos das listas de tarefas, dicas e gastos.
- Os valores são clamped para não ultrapassar os limites do dia.
- Ao soltar o botão do mouse, o roteiro é salvo automaticamente.

### Banco de atividades

O banco é uma seção colapsável exibida abaixo de todos os dias. Ele armazena atividades extras que ainda não foram encaixadas em um dia da programação (reserva para uso posterior ou substituições).

- O banco tem uma ou mais **linhas** configuráveis via botões `−` e `+` no cabeçalho.
- Cada linha usa o mesmo canvas de slots que os dias do roteiro.
- Um único rótulo **"Banco"** aparece na coluna esquerda, abrangendo todas as linhas.
- O botão `+ Atividade` no cabeçalho cria uma nova atividade na primeira linha do banco, já com o editor inline aberto e o cursor no campo `Título`.
- As atividades do banco têm os mesmos campos que as atividades dos dias (título, tipo, ícone, cor, detalhes, etc.) e o mesmo editor inline.
- Para **mover** uma atividade entre banco e dia (ou vice-versa), basta arrasta-la; não há botão de transferência.
- A quantidade de linhas e as atividades do banco são persistidas em `trip.json` (`bankRows`, `bankActivities`).

### Pendências

Uma atividade pode ser marcada como **com pendência** quando ainda há algo a resolver (reserva, confirmação etc.). Vale para os dias e para o banco.

- A atividade marcada exibe um selo vermelho com "!" no canto superior esquerdo do bloco.
- A tecla `P` marca/desmarca a atividade selecionada (fora da edição inline). A mudança é salva na hora.
- No cabeçalho do Roteiro, antes do botão `! Pendências`, uma cápsula (fundo branco, selo "!" à esquerda e contador `xx/yy`) mostra quantas atividades dos dias da versão ativa têm pendência (`xx`) e o total de atividades dos dias (`yy`). Borda, selo e número ficam vermelhos quando há alguma pendência e cinza quando não há.
- O botão `! Pendências` no cabeçalho do Roteiro marca/desmarca todas as atividades dos dias da versão ativa: se houver alguma marcada, desmarca todas; se não houver nenhuma, marca todas. Pede confirmação antes de aplicar.
- As atividades do banco não estão no roteiro, então ficam fora do contador e do botão. Ainda podem ser marcadas uma a uma com `P`, e a marca vai junto quando a atividade é arrastada para um dia.
- Duplicar a versão, duplicar a atividade (`Ctrl+D`) e colar (`Ctrl+V`) preservam a marca.

### Sobreposição de atividades

Quando dois blocos ocupam slots que se sobrepõem no mesmo canvas, ambos exibem uma **borda vermelha** de alerta. A borda azul de seleção tem prioridade sobre a vermelha: um bloco sobreposto e selecionado simultaneamente exibe apenas a borda azul.

### Seleção de slot vazio

Clicar em uma área vazia do canvas de um dia ou do banco **seleciona o slot** clicado, indicado por um contorno tracejado azul. Um segundo clique no mesmo slot deseleciona. Selecionar uma atividade limpa a seleção de slot. A seleção de slot serve como destino para a operação de colar (Ctrl+V).

### Seleção e editor inline

Clicar em uma atividade a seleciona (destaque azul na borda). Um painel de edição aparece abaixo do canvas da respectiva linha, mostrando:

- campo `Título`;
- campo `Duração (blocos)`;
- combobox `Tipo` (`Atividade`, `Refeição`, `Pernoite`);
- campo `Detalhes` (texto livre);
- seletor de ícone (emoji) e de cor de fundo;
- botão `Copiar atividade` (duplica a atividade no mesmo dia);
- botão excluir.

Ao abrir o editor (duplo clique numa atividade existente ou criação de uma nova), o cursor já cai no campo `Título`, com o texto selecionado.

Enter confirma a edição; Esc cancela. Clicar fora de qualquer atividade (área vazia do canvas) desmarca a seleção e cancela edições pendentes.

### Atalhos de teclado no painel Roteiro

| Atalho | Ação |
|--------|------|
| `Ctrl+C` | Copia o bloco selecionado para a área de transferência interna |
| `Ctrl+V` | Cola o bloco copiado no slot selecionado (ou no slot do bloco selecionado) |
| `Ctrl+Shift+V` | Cola apenas o estilo (cor, tipo, ícone) do bloco copiado no bloco selecionado |
| `Ctrl+D` | Duplica o bloco selecionado |
| `Delete` | Exclui o bloco selecionado (pede confirmação; padrão: Sim) |
| `Esc` | Cancela edição inline aberta |
| `P` | Marca/desmarca a pendência do bloco selecionado |

### Zoom

Os botões `−` e `+` no cabeçalho do painel alteram a largura em pixels de cada slot (`ItinerarySlotWidth`) em passos de 8 px. O valor é salvo em `config.json` e restaurado ao abrir o mesmo repositório.

### Salvamento

- O botão `Salvar Roteiro` salva explicitamente.
- O roteiro também é salvo automaticamente ao soltar o mouse após mover ou redimensionar uma atividade.

## Exportação PDF

O botão **Exportar PDF** na Visão Geral (ou o item **Exportar PDF** do menu lateral) abre um diálogo de salvar, sugerindo como nome de arquivo o nome atual da viagem (ex.: `2027-01 Tailândia.pdf`; caracteres proibidos em nomes de arquivo viram espaço). Após confirmação, gera um PDF com todas as seções da viagem e abre automaticamente no visualizador padrão do sistema.

O PDF é gerado via **QuestPDF** (Community License) e contém as seguintes seções, nesta ordem.

Em todo o PDF, endereços web (`http://`/`https://`) aparecem no estilo padrão de link (azul `#0563C1`, sublinhado) e são clicáveis, inclusive no meio de um texto (notas). Pontuação colada ao fim do endereço fica fora do link.

### Roteiro

Página **landscape (A4)**. Uma página por versão de roteiro, com o nome da versão no cabeçalho (`Roteiro — <versão>`).

- Layout em **Gantt horizontal**: cada linha representa um dia, o eixo horizontal representa os slots de tempo.
- O rótulo do dia (título + data) aparece numa célula teal à esquerda.
- Cada atividade ocupa largura proporcional à sua duração em slots.
- A cor do texto do bloco é calculada automaticamente (preto ou branco) para contraste com a cor de fundo da atividade.
- Título e campo Detalhes são exibidos no bloco (se preenchidos), centralizados.
- Atividades com pendência exibem o selo vermelho com "!" no canto superior esquerdo do bloco, como no app.
- Slots vazios aparecem em cinza claro.

### Gastos

Página **landscape (A4)**. Tabela completa com uma linha por gasto:

| Coluna | Conteúdo |
|--------|----------|
| # | Índice |
| Item | Título, notas (sub-texto) e link de reserva (endereços como link) |
| Tipo | Categoria |
| Fornecedor | Empresa |
| Moeda | Código ISO |
| Preço unit. | `price + taxes` na moeda do item |
| Pes.×Qtd | Multiplicadores |
| Câmbio | Taxa para a moeda base (`—` se mesma moeda) |
| Total (base) | Subtotal convertido |
| Pago (base) | Valor já pago |

Linha de totais no rodapé (Total base e Total pago). Itens inativos aparecem em cinza com prefixo `[inativo]`.

### Dicas

Lista todas as dicas com título e URL/texto. O endereço sai como link; texto simples aparece em cinza. Se alguma dica tem categoria, a lista sai agrupada, com o nome de cada categoria (teal) como subtítulo, como em Tarefas; se nenhuma tem, sai a lista simples.

### Tarefas

Lista todas as tarefas na mesma ordem do app. Se alguma tarefa tem categoria, a lista sai agrupada, com o nome de cada categoria (teal) como subtítulo, como na tela (sem categoria = **Outros**); se nenhuma tem, sai a lista simples. Checkboxes estilizadas:
- **Concluída**: caixa teal com "✓" e título riscado em cinza.
- **Pendente**: caixa com borda cinza.

Notas aparecem como sub-texto abaixo do título, com os endereços web como link.

---

Todas as seções seguem o mesmo cabeçalho: título da viagem (teal) + nome da seção (cinza) + linha separadora teal. Rodapé com numeração de páginas.

## Orçamento

Gastos ficam em `expenses`. A visão geral calcula apenas itens ativos:

- total estimado;
- total pago;
- total pendente;
- totais por categoria.

A tela de gastos permite:

- criar e excluir itens;
- ativar/desativar itens para simular opções sem apagar alternativas;
- navegar por abas de itens, resumo e Moedas;
- visualizar gastos como cards compactos agrupados por categoria, como transporte, hospedagem, passeios e outros;
- reordenar gastos dentro da mesma categoria com drag-and-drop;
- soltar um gasto em outra categoria muda a categoria dele (no lugar do card alvo ou, se solto no cabeçalho ou no espaço do grupo, no fim dele) e salva; com `Ctrl`, a cópia vai para a outra categoria;
- arrastar um gasto com `Ctrl` pressionado copia o gasto (cursor com "+"): a cópia entra onde for solta, na categoria do destino, com todos os dados exceto o valor pago (começa zerado); é a forma de duplicar um gasto, como nas outras telas;
- reordenar categorias inteiras com drag-and-drop pelo cabeçalho do grupo;
- selecionar um card alterando o fundo do próprio card;
- ativar/desativar um gasto por um controle visual de status no card;
- ver no card o status de pagamento: "Quitado" (verde), "A pagar" ou "Falta X" (vermelho), ou "Pago a mais X" (laranja) quando o valor pago passa do total (diferença arredondada a centavos); a dica do "Pago a mais" mostra o pago e o total e sugere conferir o valor pago, o preço ou a cotação; gastos inativos ou com valor zero não mostram status; o total do card de um gasto inativo aparece cheio (total × cotação), em cinza, e não entra nos totais;
- quitar um gasto: clicar no status "A pagar" ou "Falta X" do card preenche o valor pago com o total na moeda base e salva; a barra de status mostra a confirmação com o link **Desfazer**, que volta o valor pago anterior (o link some quando outra mensagem aparece). No editor, o link **Quitar** ao lado de "Pago em" faz o mesmo no campo, gravado ao aceitar a edição. Gasto inativo, zerado ou já quitado não oferece a quitação;
- editar ou criar gastos expandindo o próprio card, sem abrir janela modal; ao abrir a edição (gasto novo ou existente), o cursor já cai no campo da descrição, com o texto selecionado;
- ao abrir um card para edição (ou criar um gasto), a lista rola o mínimo necessário para o card expandido ficar inteiro visível;
- editar descrição, empresa, link, observações, preço unitário, taxas unitárias, pessoas, quantidade, moeda, cotação do item e valor pago; no editor, os valores ficam numa linha só: Preço, Moeda, Taxas, Pessoas, Qtd., **Total** (só leitura, na moeda do gasto), Cotação, **Total em <moeda base>** (só leitura, total × cotação, mesmo com o gasto inativo) e Pago em <moeda base>; os totais só leitura se atualizam ao sair de cada campo; apagar o preço, as taxas ou o valor pago (campo vazio ao sair do campo ou ao salvar) grava zero; a cotação vazia ou qualquer texto inválido volta ao valor anterior;
- `Enter` aceita a edição gravando também o campo que está sendo digitado (inclusive os numéricos, que só são formatados ao sair do campo); `Esc` descarta, inclusive o que foi digitado no campo atual;
- acompanhar o subtotal convertido para a moeda base da viagem;
- consultar totais e distribuição por categoria na aba de resumo;
- cadastrar as moedas usadas na viagem por código ISO, símbolo e casas decimais (controla a precisão dos valores exibidos nessa moeda);
- editar nome e símbolo de cada moeda, com nome padrão igual ao código;
- excluir moedas que não sejam a moeda de referência e que não estejam em uso por gastos;
- visualizar moedas com código, nome, símbolo, casas decimais, taxa para a moeda de referência da viagem e data de atualização;
- editar manualmente a taxa de cada moeda;
- atualizar automaticamente as taxas públicas usando a AwesomeAPI quando houver internet;
- definir a precisão das taxas exibidas na aba Moedas pelo parâmetro "casas decimais para cotações" nos dados da viagem.

**Cotação automática ou fixa por gasto:** o campo Cotação do card de edição possui um checkbox "Automática". Quando marcado (padrão), a cotação segue a taxa cadastrada na aba Moedas e é atualizada automaticamente; o campo é exibido em cinza e bloqueado para edição. Quando desmarcado, a cotação fica fixa no valor informado manualmente e não é afetada por atualizações da aba Moedas. Ao marcar novamente como automática, o campo sincroniza imediatamente com a taxa atual.

Itens com valor pago ou com cotação fixa não têm a taxa sobrescrita pela atualização automática de cotações gerais, preservando a taxa efetivamente usada.

---

# App Android

O app Android é a versão de bolso do UltraViagem: abre as mesmas viagens do app Windows (mesmas pastas, mesmo `trip.json`) e permite editar parte dos dados durante a viagem. Ele não tem todas as funções do desktop; o que ainda falta está em `docs/TODO.md`.

## Onde ficam as viagens

Na lista de viagens, o botão **Selecionar pasta de viagens** (ou **Trocar pasta**, quando já há uma pasta) pergunta onde estão as viagens:

- **Google Drive**: entra na conta Google e navega pelas pastas do Drive até a pasta de viagens, confirmando com **Usar esta pasta**.
- **OneDrive**: o mesmo fluxo, com a conta Microsoft.
- **Armazenamento interno**: abre o seletor de pastas do Android, para pastas no próprio celular (o Google Drive também costuma aparecer nesse seletor).

Regras:

- A pasta escolhida deve ter uma subpasta por viagem, cada uma com seu `trip.json`, a mesma estrutura usada pelo app Windows.
- O login de cada provedor fica salvo: alternar entre Google Drive e OneDrive não pede login de novo, a menos que a sessão tenha expirado ou sido revogada.
- As edições feitas no celular são gravadas direto no provedor. Elas aparecem no app Windows depois que a nuvem sincroniza a pasta no PC, e vice-versa.

## Lista de viagens

- Cabeçalho "UltraViagem — Suas viagens no bolso".
- Nome da pasta atual e botão **Trocar pasta**.
- **Última viagem**: atalho para a última viagem aberta nesta pasta.
- **Todas as viagens**: da mais recente para a mais antiga, pela data de início.
- A lista aparece imediatamente a partir da cópia guardada no celular e é atualizada em segundo plano.
- Quando o acesso à pasta deixa de valer, aparece o cartão vermelho "Acesso à pasta perdido", que orienta a reautorizar por **Trocar pasta**.
- Pasta na nuvem e sem internet: aparece o aviso "Sem internet: mostrando a lista salva no celular".

Ao abrir, o app vai direto para a última viagem aberta, sem passar pela lista. Voltar da Visão Geral leva à lista.

## Tela da viagem

- **Barra superior** (teal, com a área da barra de status do celular na mesma cor): **☰** abre o menu lateral; no centro, o nome da seção atual (vazio na Visão Geral); à direita, **✕** na Visão Geral (fecha a viagem e volta à lista) ou uma **seta de voltar** nas demais seções (volta à Visão Geral).
- **Botão voltar do Android**: numa seção, volta à Visão Geral; na Visão Geral, fecha a viagem.
- **Menu lateral**: nome da viagem; as seções (Visão Geral, Roteiro, Gastos, Dicas, Tarefas, Arquivos); **Baixar para uso offline** (só em viagens na nuvem, com o status dos anexos); **Exportar PDF**.
- **Faixa amarela de somente leitura**: aparece em viagens na nuvem quando não há internet.

## Visão Geral (Android)

No topo, uma faixa teal com o nome e as datas da viagem. Abaixo, uma grade de blocos coloridos, cada um com ícone, título e um resumo. Tocar num bloco abre a seção correspondente:

| Bloco | Resumo | Ao tocar |
|-------|--------|----------|
| Detalhes | pessoas · moeda base | abre o editor dos dados da viagem |
| Roteiro | nº de dias · nº de atividades | abre o Roteiro |
| Tarefas | "X de Y feitas" | abre Tarefas |
| Mapa | "Ver no Google Maps" ou "Não configurado" | abre o link do My Maps no navegador |
| Gastos | total estimado · % pago | abre Gastos |
| Dicas | nº de links úteis | abre Dicas |
| Arquivos | nº de anexos | abre Arquivos |

**Dados da viagem** (bloco Detalhes): editor com nome, data inicial, data final, número de pessoas, moeda base e URL do My Maps. Ao salvar, as datas do roteiro, os totais e os resumos são recalculados.

## Roteiro (Android)

- Mostra a versão ativa do roteiro; não é possível trocar de versão no celular.
- Um cartão por dia, com o número do dia (D1, D2…), o resumo e a data.
- As atividades aparecem em lista na ordem do horário, com uma barra na cor da atividade, título e tipo. Atividades com pendência exibem o selo vermelho com "!" antes do título.
- Tocar numa atividade com detalhes expande ou recolhe os detalhes; o indicador › só aparece nas atividades que têm detalhes.
- Tocar e segurar numa atividade abre o editor: título, pendência (liga/desliga), tipo, cor (paleta) e detalhes. Posição e duração não mudam, para não desarranjar a linha do tempo do desktop.
- Ao abrir o Roteiro, se hoje for um dos dias da viagem, a tela já rola até esse dia.
- Não é possível adicionar, excluir ou reordenar atividades, nem editar os dias.

## Gastos (Android)

- Gastos agrupados por categoria; cada grupo tem ícone, cor e subtotal.
- Cada item mostra título, status (✓ pago ou "pendente" em vermelho) e valor na moeda base; itens inativos aparecem esmaecidos; gastos com valor zero não mostram status.
- Tocar num item expande os detalhes: fornecedor, preço unitário na moeda do item, pessoas × quantidade, câmbio (quando a moeda é diferente da base), valor pago, observações e o link **Abrir reserva**.
- Tocar e segurar abre o editor com todos os campos: título, categoria, fornecedor, link, observações, preço unitário, taxas, pessoas, quantidade, moeda, câmbio, valor pago e ativo. Há também o botão **Excluir**, com confirmação.
- O botão **+** cria um gasto novo com os padrões da viagem (número de pessoas e moeda base), já com o cursor no título e o teclado aberto.
- Rodapé com **Estimado**, **Pago** e **A pagar** (em vermelho), e uma barra do quanto já foi pago. Só itens ativos entram nos totais.
- Não existe a aba Moedas/cotações do desktop: o câmbio de cada gasto é informado manualmente.

## Dicas (Android)

- Lista de dicas, com título e link ou texto.
- Tocar numa dica com endereço válido abre o link no navegador.
- Tocar e segurar edita título e URL, com opção de excluir.
- O botão **+** cria uma dica nova, já com o cursor no título e o teclado aberto.

## Tarefas (Android)

- Lista com caixa de conclusão, título e notas (as notas só aparecem quando preenchidas).
- Tocar na caixa alterna entre pendente e concluída; tarefas concluídas aparecem riscadas.
- Tocar e segurar edita título e notas, com opção de excluir.
- O botão **+** cria uma tarefa nova, já com o cursor no título e o teclado aberto.

## Arquivos (Android)

- Lista dos anexos da viagem, com um selo colorido da extensão e o nome do arquivo.
- Tocar abre o arquivo no app padrão do celular. Em viagens na nuvem, o arquivo é baixado antes de abrir, com o aviso "Abrindo…".
- Tocar e segurar entra no modo de seleção, com caixas de marcação e a barra **Cancelar / Baixar / Excluir**:
  - **Baixar** salva uma cópia em `Downloads/UltraViagem`.
  - **Excluir** apaga o arquivo da pasta da viagem, depois de confirmação. No Google Drive e no OneDrive, o arquivo vai para a lixeira do provedor.
- Não é possível anexar arquivos novos pelo celular.

## Uso sem internet

Vale para viagens no Google Drive e no OneDrive. Viagens no armazenamento interno não dependem de internet.

- O celular guarda uma cópia de cada viagem, atualizada sempre que a lista é atualizada, a viagem é aberta ou algo é salvo. Sem internet, a viagem abre por essa cópia.
- **Anexos offline**: com internet, use **Baixar para uso offline** no menu lateral. O app baixa todos os anexos da viagem, mostra o progresso e depois o status ("Tudo disponível offline", "3 de 7 anexos offline"…). Sem internet, só abrem os anexos já baixados.
- **Somente leitura**: sem internet, a viagem não pode ser editada. A faixa amarela no topo indica isso, e qualquer tentativa de edição mostra um aviso. As edições voltam quando a conexão volta; uma viagem aberta pela cópia offline precisa ser reaberta com internet para ser editada.
- Se um salvamento falhar (por exemplo, a conexão cai no meio), o app avisa.

## Exportação PDF (Android)

**Exportar PDF**, no menu lateral, gera as mesmas seções do PDF do desktop (Roteiro, Gastos, Dicas e Tarefas) e abre o compartilhamento do Android, para salvar ou enviar. O arquivo leva o nome atual da viagem, como no desktop. O layout é equivalente ao do desktop (inclusive o selo "!" das atividades com pendência), mas gerado por outro motor de PDF, então não é idêntico byte a byte.

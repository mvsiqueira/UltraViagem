# Todo / Roadmap

# Pendências

## App Windows

- **Sincronizar My Maps**: a detalhar o que deve ser sincronizado (o desktop já exibe o My Maps embutido via WebView2).

## App Android

- **Testar no aparelho as mudanças recentes** (teste em lote): gasto com valor zero sem status de pagamento, nome do PDF pelo nome da viagem, novas seções do PDF (Roteiro, Gastos, Dicas, Tarefas), links azuis sublinhados, selo e interruptor de pendência no roteiro (tela e PDF) e foco no título ao criar gasto, dica ou tarefa. A versão com essas mudanças está na raiz do Google Drive (`UltraViagem.apk`), ainda não instalada no celular.
- **Dicas com várias linhas e links no texto**: o Windows já mostra o texto da dica em várias linhas, com os links clicáveis. No Android a lista mostra o texto inteiro, mas o editor usa um campo de uma linha (teclado de URL) e os links dentro do texto não são clicáveis. Avaliar campo de várias linhas e links como no Windows.
- **Categoria nas tarefas, dicas e arquivos**: o Windows agrupa tarefas, dicas e arquivos por categoria (campo `category`). O Android já preserva o campo ao salvar, mas ainda não mostra nem edita a categoria nem agrupa as listas. Avaliar fazer como em Gastos.
- **Rever gastos (casas decimais e foco nos campos)**: revisar a formatação de casas decimais (valores) e o comportamento de foco/teclado ao editar os campos no `ExpenseEditPage` (ordem de foco, tipo de teclado numérico, seleção do conteúdo ao focar).
- **Sincronizar My Maps**: hoje o bloco Mapa só abre o link do My Maps no navegador. Avaliar sincronizar/refletir o mapa (ex.: exibir embutido numa WebView como no desktop e/ou manter a URL/versão em dia).

### Demais pendências do app Android

O que falta para o app ficar completo como ferramenta de viagem:

- **Edição que ainda falta** (Gastos, Dicas e Tarefas já têm criar/editar/excluir; Roteiro já tem editar atividade):
  - Roteiro: adicionar/excluir/reordenar atividades, editar resumo do dia e adicionar/excluir dias (envolve slots/posição — mais complexo).
  - Anexar novos arquivos na tela de Arquivos (hoje lista/abre/baixa/exclui).
- **Moedas / Cotações**: não há a aba de cotações do desktop (cadastro de moedas + atualização automática de câmbio via AwesomeAPI). Gastos mostram o câmbio salvo, mas não há gestão/atualização de taxas.
- **Versões de roteiro**: a UI usa só a versão ativa; falta poder trocar entre versões (o PDF já exporta todas).
- **Diversos / qualidade**: favoritos de viagens (`favoriteTrips` do config); filtro/ordenação em Tarefas e Gastos; estados de erro/vazio mais consistentes.
- **Gestão de viagens** — prioridade menor (pode nem ser implementado no celular); editar metadados já está feito:
  - Criar viagem nova do zero (equivalente ao fluxo de criação do desktop).
  - Excluir viagem.

## Transversais

- Avaliar sincronização multi-dispositivo (edição offline com sincronização posterior ficou fora do escopo do uso offline do Android, por decisão).
- Ideia de versão futura (sem trabalho previsto): **UltraViagem 3**, web/PWA off-line com o roteiro como base dos gastos, dicas, arquivos e tarefas. Considerações em [ULTRAVIAGEM3.md](ULTRAVIAGEM3.md).

## Dívidas Técnicas

- `MainWindow.xaml.cs` concentra navegação e comandos demais.
- `AppViewModel.cs` concentra muitas coleções e conversões.
- Falta suite de testes para serialização e regras de persistência.

---

# Concluído

## App Windows — melhorias (levantadas após o uso numa viagem)

### Roteiro

- ✅ **Pendência no roteiro**: campo `hasPending` na atividade (Core; só gravado quando `true`), selo vermelho com "!" no canto superior esquerdo do bloco (dias e banco), tecla `P` para marcar/desmarcar a selecionada (fora da edição inline), cápsula no cabeçalho com o contador pendentes/total e botão `! Pendências` para marcar/desmarcar todas, com confirmação. Contador e botão consideram só os dias da versão ativa (o banco não está no roteiro). Duplicar versão, `Ctrl+D` e `Ctrl+V` preservam a marca. Não usa texto nem borda vermelha (o texto tem cor calculada para contraste e a borda vermelha indica sobreposição).
- ✅ **Pendência no PDF (Windows)**: o selo vermelho "!" aparece no canto superior esquerdo do bloco no Roteiro (`TripPdfExporter.PendingBadge`).

### Edição (tarefas, dicas, gastos e roteiro)

- ✅ **Arrastar com Ctrl copia**: em tarefas, dicas, gastos e blocos do roteiro, arrastar com `Ctrl` copia o item em vez de movê-lo. Nas listas usa o efeito `Copy` do drag-and-drop do WPF (cursor com "+"); no roteiro (arraste feito à mão), o `Ctrl` pode ser pressionado/solto a qualquer momento: em modo cópia uma cópia (`CreateActivityCopy`) fica na posição de origem e o bloco segue o mouse; soltar no lugar de origem descarta a cópia. O cursor usa os cursores de arrastar do Windows (mover/copiar, recursos do `ole32.dll`, em `OleDragCursors.cs`).
- ✅ **Focar o campo nome ao criar/abrir um item**: em tarefas, dicas, gastos e atividades (dia e banco), criar um item novo ou abrir um existente para edição já põe o cursor no campo do nome, com o texto selecionado. Uma atividade nova (`+ Atividade` do roteiro e do banco) já abre com o editor inline. Gasto e atividade usam `FocusEditTitle()` (TextBox com `Tag="EditTitle"`); a abertura do editor da atividade ficou em `BeginActivityEdit`.
- ✅ **Selecionar o conteúdo do campo ao focar**: em todo o app, campos de texto editáveis (inclusive os de várias linhas) selecionam o texto inteiro ao receber o foco por Tab ou ao abrir uma edição; o foco por clique não seleciona (`App.xaml.cs`).

### Gastos

- ✅ **Correção: app fechava (ou perdia a edição) com o `trip.json` ocupado.** A gravação que falha fica pendente e é refeita a cada 2 segundos, com aviso na barra de status; fechar o app com algo pendente pede confirmação. Copiar viagem não grava mais uma viagem vazia se não conseguir ler a cópia (`SaveTripOrQueue`, `TripRepository.TrySaveTrip`).
- ✅ **Correção: app não abria com o `config.json` ocupado** (sincronização do Drive ou outra cópia do app). Leitura e gravação tentam de novo por instantes e, se não der, o app segue: a viagem abre, e só favoritos/recentes ficam sem atualizar, com aviso na barra de status (`TripRepository.TryUpdateConfig`, `IsConfigAvailable`).
- ✅ **Dicas com texto em várias linhas e links dentro do texto** (tela de Dicas e card da Visão Geral), usando `LinkText` como nas notas das tarefas; `Shift+Enter` quebra a linha no editor. O texto continua no campo `url` do `trip.json` (sem mudança de esquema). Os handlers `OpenTipLink_Click`/`OpenSelectedTip_Click`, sem uso, saíram.
- ✅ **Editor de gastos: valores numa linha só** (Preço, Moeda, Taxas, Pessoas, Qtd., Total, Cotação, Total na moeda base, Pago), com os dois totais novos só leitura (`SubtotalText`, `SubtotalInBaseText`; estilo `ReadOnlyAmountBox`). Descrição, Categoria e Empresa na primeira linha; Link na terceira.
- ✅ **Gasto inativo sem status de pagamento** no card (sem "Quitado", "A pagar", "Falta X" nem "Pago a mais"), e com o total cheio em cinza em vez de "BRL 0" (`SubtotalInBase`; os totais do orçamento seguem usando `SubtotalBase`, que zera o inativo).
- ✅ **Editor do roteiro: colar várias linhas** em Detalhes e Dados adicionais (antes só a primeira linha entrava). Os campos ganharam `AcceptsReturn="True"`; Enter continua aceitando a edição.
- ✅ **Editor do roteiro:** "Dados adicionais" fica abaixo de "Detalhes" (os dois com a largura toda), com no mínimo 3 linhas (`MinLines`) e crescendo com o conteúdo.
- ✅ **Correção: app fechava ao clicar no texto das notas de uma tarefa.** O alvo do clique é um Run/Hyperlink das notas com link (`LinkText`), que não é Visual; a subida pela árvore (`VisualTreeHelper.GetParent`) lançava exceção. Todas as subidas no `MainWindow.xaml.cs` passam por `ParentOf`, que sobe pela árvore lógica nesses casos.
- ✅ **Campo de valor vazio vira zero** (gastos): preço, taxas e valor pago apagados gravam 0 e o campo mostra "0,00"; cotação vazia ou texto inválido volta ao valor anterior (`ExpenseEditorViewModel.SetAmountFromText`).
- ✅ **Alerta de pago a mais**: o card mostra "Pago a mais X" em laranja (`#C2410C`), em vez de "Quitado", quando o valor pago passa do total (`ExpenseEditorViewModel.IsOverpaid`/`OverpaidAmount`, só gasto ativo e com valor), com dica explicando. Sem tolerância por enquanto: diferenças de centavos (arredondamento de câmbio) também aparecem. Opções levantadas e não feitas: aviso no editor com "Ajustar pago ao total" / "Usar cotação efetiva", contador no cabeçalho de Gastos, tolerância, e o mesmo alerta no Android e no PDF.
- ✅ **Quitar gasto**: clique no status "A pagar"/"Falta X" do card quita e salva, com **Desfazer** na barra de status (`AppViewModel.SetStatusWithUndo`, genérico para outras ações); link **Quitar** no editor ao lado de "Pago em". O valor pago vira o total na moeda base (`ExpenseEditorViewModel.Settle`). Em moeda estrangeira, se a cotação mudar depois, a diferença aparece como "Falta X" ou pago a mais (decisão: deixar assim).
- ✅ **Duplicar gasto**: feito pelo arrasto com `Ctrl` (sem botão próprio, como nas outras telas). A cópia leva todos os dados, exceto o valor pago (zerado) (`AppViewModel.CopyExpense`).
- ✅ **Ao abrir um gasto, rolar a tela se necessário**: ao entrar em edição (lápis, duplo clique ou `+ Novo Gasto`), a lista rola o mínimo para o card expandido ficar inteiro visível (`ScrollExpenseIntoView` em `MainWindow.xaml.cs`, após o layout).
- ✅ **Enter nos campos numéricos do gasto**: aceitar a edição com `Enter` perdia o valor digitado em preço, taxas, cotação e valor pago (binding por `LostFocus`, e o campo ainda estava focado). `CompleteExpenseEdit` agora grava o campo focado antes de fechar; `RejectExpenseEdit` descarta o texto pendente, para o `Esc` não gravar o valor digitado ao fechar.
- ✅ **Gasto zerado não mostra status**: um gasto com subtotal 0 não exibe status de pagamento (antes aparecia "Quitado", porque o pendente também fica 0). `PaymentStatusLabel` em `AppViewModel.cs` retorna vazio quando `Subtotal == 0`. Corrigido também no app Android, onde o gasto zerado aparecia como "pendente" (`ExpenseRow.StatusLabel`).

### Tarefas e navegação

- ✅ **Ordem do menu lateral**: Visão Geral, Dados da viagem, Roteiro, Gastos, Dicas, Tarefas, Mapa, Arquivos, e depois **Exportar PDF** (mesma ação do botão da Visão Geral, que continua lá).
- ✅ **Chave em vez de checkbox nas tarefas**: a conclusão usa a mesma chave liga/desliga do ativo dos gastos (estilo `ToggleSwitch` compartilhado em `MainWindow.xaml`), na tela de Tarefas e, menor, no card da Visão Geral.
- ✅ **Categoria nas tarefas**: campo `category` no `TaskItem` (Core), editado no card ao lado do título. A tela agrupa por categoria como em Gastos (`TaskGroups`/`TaskCategoryGroupViewModel`, "X de Y concluídas", sem categoria = "Outros"), com arrasto de card dentro do grupo e arrasto do cabeçalho para mover o grupo. O PDF (Windows e Android) agrupa as tarefas quando alguma tem categoria (`TaskItem.GroupByCategory`). O Android preserva a categoria ao editar, mas ainda não a mostra nem agrupa.

- ✅ **Categoria nos arquivos**: campo `category` no `AttachmentItem` (Core), só no cadastro (sem subpastas). Editado na edição inline (F2/lápis) ao lado do nome. Lista agrupada como em Dicas (`AppViewModel.AttachmentsView`), com arrasto de card dentro do grupo e para outro grupo e arrasto do cabeçalho; sem cópia com `Ctrl`. Arquivos do Explorer soltos sobre um grupo já entram na categoria dele (`AddAttachmentFiles(paths, category)`). O Android preserva a categoria, mas ainda não a mostra.
- ✅ **Categoria nas dicas**: campo `category` no `LinkItem` (Core), editado inline entre o nome e o link. A lista (um `ListBox`, para manter seleção, `F2` e `Ctrl`) usa uma `ListCollectionView` agrupada (`AppViewModel.TipsView`, reagrupada só em `RefreshTipGroups`), com cabeçalho "N dicas" (`CountLabelConverter`), arrasto de card dentro do grupo e para outro grupo, e arrasto do cabeçalho para mover o grupo. O PDF (Windows e Android) agrupa as dicas quando alguma tem categoria. A regra comum (vazia = "Outros", agrupar na ordem de aparição) ficou em `Categories`, no Core. O Android preserva a categoria ao editar, mas ainda não a mostra.
- ✅ **Links e risco nas notas das tarefas**: na tela de Tarefas, os endereços web das notas viram links clicáveis, no mesmo estilo do link das Dicas (propriedade anexada `LinkText.Text`, em `LinkText.cs`, que usa o mesmo `PdfLinks.Split` do PDF), e as notas de tarefa concluída também ficam riscadas, como o título.
- ✅ **Mover entre categorias arrastando**: em Tarefas e em Gastos, soltar um card em outro grupo muda a categoria do item (no lugar do card alvo, ou no fim do grupo se solto no cabeçalho/espaço). Com `Ctrl`, vai uma cópia (no gasto, sem o valor pago). Em tarefas, soltar em "Outros" deixa a categoria vazia (`MoveTaskToGroup` / `MoveExpenseToGroup` no `AppViewModel`).

### Exportação PDF

- ✅ **Nome do PDF pelo nome da viagem**: a exportação (Windows e Android) sugere o arquivo com o `title` atual da viagem, e não mais com o `id`, que é fixado na criação e não acompanha renomeações (`Trip.SuggestedPdfFileName` no Core).
- ✅ **Seções do PDF enxugadas**: saíram o "Roteiro" em lista (retrato) e o "Gastos" resumido, que repetiam o que as versões detalhadas já mostram. O antigo "Roteiro Detalhado" (diagrama por versão) virou **Roteiro** e o antigo "Orçamento Detalhado" virou **Gastos**. Ordem final: Roteiro, Gastos, Dicas, Tarefas. Feito também no Android (`AndroidPdfExporter`).
- ✅ **Links no estilo padrão**: endereços web (`http://`/`https://`) saem em azul (`#0563C1`), sublinhados e clicáveis no PDF, inclusive no meio do texto: endereço das dicas, link de reserva e notas dos gastos, e notas das tarefas. O resto do texto fica em cinza. A separação texto/endereço fica no Core (`PdfLinks.Split`, que deixa fora do link a pontuação final) e é usada pelo `LinkText` do Windows e do Android.

## App Android — melhorias pós-uso real (levantadas em 16/09/2026)

Itens surgidos após usar o app numa viagem de verdade:

- ✅ **Pendência no roteiro**: selo "!" antes do título na tela do Roteiro, interruptor "Pendência" no editor da atividade (`ActivityEditPage`) e selo no canto do bloco no PDF. O MigraDoc não sobrepõe elementos numa célula, então no PDF o dia com pendência usa duas linhas de tabela (faixa do selo + título) e as demais células mesclam as duas (`AndroidPdfExporter.ItineraryDiagram`).
- ✅ **Cabeçalho do PDF nas páginas deitadas**: a tabela cobria a linha verde do cabeçalho (margem superior de 2,4 cm para um cabeçalho de ~2,4 cm). A margem superior das páginas deitadas passou para 2,8 cm, igual à das páginas em pé (`AndroidPdfExporter.NewSection`).
- ✅ **Focar o título ao criar**: gasto, dica e tarefa novos abrem com o cursor no título e o teclado aberto (`EntryFocusExtensions.FocusWhenLoaded`). Só ao criar: ao abrir um item existente o teclado cobriria a tela.
- ✅ **Resolver armazenamento OneDrive e Google Drive**: no Galaxy S24 (Android 16) a lista de locais do seletor de pasta do sistema (`ACTION_OPEN_DOCUMENT_TREE`) parou de abrir, deixando só o armazenamento interno acessível. Depois voltou a funcionar (provavelmente após resetar o seletor com `pm clear com.google.android.documentsui`, ou por atualização do Drive/Arquivos) e o **Google Drive voltou a aparecer no seletor**; o **OneDrive continua não aparecendo**. Solução adotada mesmo assim: acesso **via API nativa**, com backends plugáveis atrás de `ITripStorage` — mais rápido (scan paralelo) e independente das instabilidades do seletor. O caminho SAF para o Drive fica como plano B.
  - ✅ **Google Drive — feito e validado no aparelho** (listar, abrir, editar e salvar no Drive). Ver "Armazenamento na nuvem via API" abaixo.
  - ✅ **OneDrive — feito e validado no aparelho** (Microsoft Graph; listar, abrir, editar e salvar).
  - ✅ **Sessões mantidas**: trocar de provedor reaproveita o login salvo de cada um (sem logar de novo).
  - ✅ **Anexos na nuvem**: abrir, baixar e excluir anexos funcionam em viagens do Drive e do OneDrive (validado no aparelho).
  - ✅ **Uso offline (somente leitura)**: viagens da nuvem abrem sem internet pela cópia no celular; anexos baixados pelo botão "Baixar para uso offline" abrem sem conexão; edições ficam bloqueadas com aviso (validado no aparelho). Edição offline com sincronização posterior ficou fora de escopo por decisão.
- ✅ **Abrir na última viagem**: ao abrir, o app vai direto para a última viagem do repositório atual (pula a lista); o voltar na Visão Geral retorna à lista. A abertura não espera a varredura da nuvem — `TripsViewModel.PrepareRepo()` resolve o repositório e a última viagem pelo cache/prefs (rápido), abre na hora, e a lista é varrida em segundo plano (`RescanAsync`). Guardado por `_initialized` (abre só uma vez por processo, sem loop ao voltar).

## App Android (`UltraViagem.Android`, .NET MAUI) — funcionalidades implementadas

- Base: navegação Shell → TripsPage → TripPage.
- Bugs de build corrigidos: bindings compilados em `ItineraryPage` ajustados via `NumberedDay` wrapper.
- Bug crítico de inicialização corrigido: `MainApplication.cs` (subclasse de `MauiApplication`) estava ausente; sem ela o Android nunca chama `CreateMauiApp()` e o app exibe tela branca.

- **Acesso à pasta via SAF (Storage Access Framework)**: a pasta de viagens é escolhida pelo usuário e a permissão é persistida (`TakePersistableUriPermission`). `TripFileService.ScanRepositoryAsync` varre as subpastas procurando `trip.json`.
  - Perda de acesso (`SecurityException` após reinstalar o APK ou reiniciar) é detectada (`ScanPermissionDenied`) e a TripsPage exibe um card vermelho pedindo para reautorizar via "Trocar pasta".
  - O rótulo da pasta resolve o nome real mesmo em provedores de nuvem (Google Drive usa docIds opacos): cai para consulta de `_display_name` via `ContentResolver` quando o docId não é hierárquico.

- **TripPage com drawer lateral (hambúrguer)**: troca de seção sem recriar a página; o conteúdo de cada seção é injetado em `ContentArea.Content`. Evento `TripViewModel.SectionRequested` permite que páginas-filho disparem a troca de seção.
  - Botão voltar (hardware): numa seção interna volta para a Visão Geral; só na Visão Geral fecha a viagem e retorna à lista.
  - Botão da barra superior (direita): na Visão Geral é **✕** (fecha a viagem → lista); nas seções internas vira uma **seta de voltar** (ícone Tabler `arrow-left` como `Path`) que retorna à Visão Geral.

- **Visual**: barra superior da viagem em teal (`Accent`), com ícones e título brancos; a área da barra de status do Android também fica teal, com ícones brancos, enquanto a viagem está aberta (`WindowCompat...AppearanceLightStatusBars`). Fundo geral cinza-esverdeado (`AppBackground` `#EEF2F1`), inclusive na lista de viagens e na Visão Geral.

- **Visão Geral**: faixa teal logo abaixo da barra, com o nome e as datas da viagem (a barra não mostra título nessa tela). Abaixo, grade de blocos coloridos com ícone (Tabler outline embutido como `Path` SVG), título e resumo; fundos com saturação moderada para contrastar com o fundo cinza-esverdeado. O primeiro bloco é **Detalhes** (rosa) — abre o editor de metadados; os demais são as seções (Roteiro, Tarefas, Mapa, Gastos, Dicas, Arquivos), cada um com uma cor. O bloco Mapa abre o Google My Maps direto.
  - **Editar metadados** (`TripDetailsEditPage`, modal): nome, datas (início/fim via `DatePicker`), nº de pessoas, moeda base e URL do mapa. Salvo via `TripViewModel.UpdateTripDetailsAsync`, que recalcula tudo que depende desses campos (datas do roteiro, totais, resumos) e dispara `TripUpdated` para atualizar o nome no drawer.

- **Roteiro** (`ItineraryPage`): cada dia é um card (badge Dx + resumo + data) com as atividades em lista vertical ordenada por `StartSlot` (`ActivityRow`). Cada atividade mostra acento colorido (cor da atividade), título e tipo; toque expande os detalhes/notas quando houver (chevron só aparece em atividades com detalhes).
  - **Editar atividade** (`ActivityEditPage`, modal): toque longo abre o editor com título, tipo, **cor** (paleta) e detalhes. Salvo via `TripViewModel.UpdateActivityAsync`; preserva `StartSlot`/`DurationSlots` (não bagunça a linha do tempo do desktop). Adicionar/excluir/reordenar atividades e editar o resumo do dia estão nas pendências.
  - **Rolar até hoje**: ao abrir o Roteiro, se a data de hoje for um dos dias, a lista rola automaticamente até ele (`NumberedDay.Date` + `CollectionView.ScrollTo` no `Loaded`). Se hoje não estiver na viagem, abre no topo normalmente.

- **Permissão de escrita SAF** (corrigido): as edições (Gastos, Detalhes, Roteiro) precisam de permissão de **escrita** persistida na pasta — antes só se pegava leitura, então salvar no `trip.json` falhava silenciosamente. O `SaveRepoUri` agora faz `TakePersistableUriPermission` com **leitura + escrita** e, se o provedor recusar a escrita (provedores somente-leitura), **cai para somente leitura** (a pasta ainda funciona como visualizador). O intent do `FolderPickerService` pede **apenas leitura** de propósito: exigir escrita no seletor faz o DocumentsUI da Samsung **desabilitar o "USAR ESTA PASTA"** em provedores somente-leitura. **Usuários existentes precisam usar "Trocar pasta" uma vez** para reautorizar com escrita.
  - **Instabilidade do seletor no Android 16 (Galaxy S24)**: a lista de locais do seletor SAF (`ACTION_OPEN_DOCUMENT_TREE`) chegou a não abrir, deixando só o armazenamento interno. A causa não era o Drive negar acesso a pastas: depois de resetar o seletor (`pm clear com.google.android.documentsui`) ou de alguma atualização, o **Google Drive voltou a aparecer** e pode ser escolhido pela opção "Armazenamento interno". O **OneDrive segue ausente** do seletor. Por isso o acesso à nuvem usa **APIs nativas** (ver abaixo), com o SAF do Drive como plano B.

- **Armazenamento na nuvem via API (backend plugável)**: o armazenamento foi abstraído em `ITripStorage` (listar viagens, carregar/salvar `trip.json`, abrir/excluir anexos). Implementações:
  - `TripFileService` — SAF/armazenamento interno (o de sempre).
  - `GoogleDriveStorage` — **Google Drive API v3**: varre a pasta de viagens (paralelizado, até 6 simultâneas, com token pré-aquecido), carrega/salva o `trip.json`.
  - `OneDriveStorage` — **Microsoft Graph** (`/me/drive`): mesmo padrão de varredura paralela; localiza o `trip.json` por endereçamento de caminho (`items/{pasta}:/trip.json`) e baixa pelo link pré-autenticado `@microsoft.graph.downloadUrl` (evita o redirecionamento de `/content` para outro host); salva com `PUT .../content`.
  - Os dois backends também implementam abrir/excluir anexo (`OpenAttachmentAsync`/`DeleteAttachmentAsync`), usados pela tela de Arquivos.
  - Auth: base comum `OAuthPkceService` — OAuth 2.0 + PKCE via `WebAuthenticator`, refresh token no `SecureStorage` (a Microsoft rotaciona o refresh token a cada renovação; o novo é salvo). `EnsureSignedInAsync` reaproveita a sessão salva e só abre o login interativo se não houver sessão válida — trocar de provedor não pede login de novo.
    - `GoogleAuthService`: cliente OAuth do tipo **iOS** no Google Cloud (esquema de redirect reverso `com.googleusercontent.apps.<id>`, interceptado no Android; clientes Android não suportam mais esquema personalizado). Em modo **"Testando"** a conta precisa estar na lista de usuários de teste e o Google **expira o acesso em 7 dias** — publicar o app ("Em produção") remove esse prazo, sem exigir verificação (limite de 100 usuários + aviso de app não verificado).
    - `OneDriveAuthService`: app registrado no **Azure (Entra ID)** como cliente público "Aplicativos móveis e da área de trabalho", tipo de conta "qualquer diretório + contas pessoais" (endpoint `common`), redirect `msal<clientId>://auth`, permissões delegadas `Files.ReadWrite` + `offline_access`. Contas pessoais não registram mais apps fora de um diretório: foi preciso criar a conta gratuita do Azure (que cria o diretório).
  - Navegação de pastas genérica: `ICloudFolderBrowser` (implementada pelos dois backends) usada pela `DriveFolderPickerPage`.
  - Seleção de provedor na `TripsPage` (action sheet **Google Drive / OneDrive / Armazenamento interno**). O repositório ativo (provedor + ref + rótulo) é persistido; `TripsViewModel`/`TripViewModel` roteiam scan/load/**save** pelo backend ativo.
  - A **"última viagem"** é vinculada ao repositório atual (`last_trip_repo`): não mostra o atalho se pertence a outro provedor/pasta (evitava tentar abrir uma ref SAF pelo Drive → "acesso perdido").
  - Manifesto: `WebAuthenticationCallbackActivity` com um intent-filter por esquema de redirect (Google e Microsoft) + permissão `INTERNET`.
  - **Uso offline** (`OfflineStore`, em `AppDataDirectory/offline`, que o Android não limpa):
    - Cópia do `trip.json` de cada viagem da nuvem, atualizada na varredura (sem tráfego extra), ao abrir e a cada salvamento. Sem internet, `TripsViewModel.OpenTripAsync` abre pela cópia e marca a viagem como `IsOfflineCopy` (somente leitura).
    - Varredura: nuvem sem internet não varre; mantém a lista salva e mostra "Sem internet: mostrando a lista salva". Falha de token por falta de rede não marca mais "acesso perdido" (`AccessDenied` só com internet).
    - Anexos: item **"Baixar para uso offline"** no menu lateral da viagem (só nuvem) baixa todos os anexos com progresso e mostra o status (ex.: "3 de 7 anexos offline"). Abrir e baixar usam a cópia local quando existe.
    - Edição: `TripViewModel.CanEditAsync()` bloqueia com aviso as edições em viagem da nuvem sem internet ou aberta pela cópia (tarefas, dicas, gastos, detalhes, atividades, excluir anexo). Faixa amarela de "somente leitura" na `TripPage`, atualizada quando a conectividade muda.
    - `SaveAsync` avisa quando o salvamento falha (antes era silencioso).
    - Permissão `ACCESS_NETWORK_STATE` para checar a conectividade.

- **Exportação PDF** (`AndroidPdfExporter` + `CalibriFontResolver`): o QuestPDF usado no desktop **não roda no Android** (recusa runtimes não-suportados, sem binário nativo `QuestPdfSkia` para Android). Por isso o Android reimplementa o mesmo layout com **MigraDoc/PDFsharp** (`PDFsharp-MigraDoc`), que roda no Android, reproduzindo de perto a saída do `TripPdfExporter`: mesmas 4 seções (Roteiro por versão em landscape, Gastos em landscape, Dicas, Tarefas), cores, tamanhos e o diagrama de slots (tabela com células mescladas).
  - A fonte **Calibri** fica embutida em `UltraViagem.Core/Fonts` (resource) e é fornecida ao PDFsharp via `IFontResolver` (o Android não tem Calibri no sistema) — sem isso a quebra/paginação divergiria.
  - Gatilho: item "Exportar PDF" no drawer da `TripPage` → gera em `FileSystem.CacheDirectory` (`TripViewModel.ExportPdfAsync`) e abre a folha de compartilhamento (`Share`).
  - Observação: por ser outro motor de layout, não é byte-a-byte idêntico ao desktop, mas visualmente equivalente.

- **Arquivos** (`FilesPage`): lista os anexos de `Trip.Attachments` (não varre a pasta). Toque abre o arquivo; toque longo entra em modo de seleção com checkboxes e barra de ação Baixar/Excluir.
  - Abrir/baixar/excluir passam pelo backend ativo (`ITripStorage`), então funcionam no armazenamento local, no Google Drive e no OneDrive. O `FolderUri` da viagem (id da pasta) é capturado no scan e propagado até o `TripViewModel`.
  - Abrir: no SAF abre a URI direto (`BuildSiblingUri`, com fallback `FindSiblingInFolder` para docIds opacos); na nuvem baixa o anexo para `CacheDirectory/attachments/<hash da pasta>/` e abre com `Launcher.OpenAsync(OpenFileRequest)` (o MAUI cuida do FileProvider).
  - Baixar: lê o anexo pelo backend e grava em `Download/UltraViagem/` via `MediaStore`. Excluir apaga o arquivo no provedor (no Drive/OneDrive vai para a lixeira).
  - Sobreposição de progresso ("Abrindo…/Baixando…/Excluindo…") durante as operações, bloqueando toques repetidos.

- **Cache da lista de viagens**: o resultado do scan é persistido em `trips_cache.json` (arquivo privado em `FileSystem.AppDataDirectory`, contendo `repoUri` + entries). Na abertura, a lista do cache é exibida imediatamente e o scan roda em segundo plano, atualizando a lista só se mudou — evita a espera do scan, que é lento com muitas viagens.
  - O cache só é usado se o `repoUri` salvo bate com a pasta selecionada; trocar de pasta o ignora e sobrescreve.
  - Se o acesso for perdido num rescan silencioso, o cache permanece visível e o card de erro aparece (em vez de esvaziar a tela).

- **Gastos** (`ExpensesPage`): lista agrupada por categoria (`CollectionView` com `IsGrouped`), construída em `TripViewModel.BuildExpenseGroups`.
  - Cada grupo tem cabeçalho com ícone Tabler + cor por categoria (`ExpenseCategoryStyle`, com mapa fixo de categorias conhecidas — Hospedagem/Transporte/Passeios/Refeição/Compras — e fallback genérico cinza para categorias livres; normaliza acentos e maiúsculas) e o subtotal da categoria.
  - Itens (`ExpenseRow`) mostram título, status (✓ pago / pendente, inativos esmaecidos) e valor na moeda base. Toque expande o item exibindo Fornecedor, Preço unit. (na moeda do item), Pessoas × Qtd, Câmbio (só quando a moeda ≠ base), Pago, notas e link "Abrir reserva".
  - Cartão-resumo no rodapé: Estimado / Pago / A pagar (este em vermelho) + `ProgressBar` (`PaidFraction`). Totais consideram apenas itens ativos.
  - **Edição** (`ExpenseEditPage`, modal): toque longo no item abre o editor com formulário completo (título, categoria, fornecedor, link, observações, preço unit., taxas, pessoas, quantidade, moeda, câmbio, valor pago e toggle ativo); botão Excluir (com confirmação). FAB "+" cria um gasto novo com defaults da viagem. Persistido via `TripViewModel.AddExpenseAsync` / `UpdateExpenseAsync` / `DeleteExpenseAsync`, que reconstroem grupos e totais e salvam o `trip.json`.

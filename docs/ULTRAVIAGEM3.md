# UltraViagem 3 — ideias para uma versão futura

> **Status:** só ideias, ainda sem decisão nem trabalho começado (registrado em 13/12/2026). Este documento guarda as
> considerações para quando o assunto voltar. Nada aqui muda os apps atuais (Windows e Android).

## Em uma frase

Uma versão **web, instalável e que funciona off-line (PWA)**, em que o **roteiro é a base das informações**: gastos,
dicas, arquivos e tarefas ficam ligados aos itens do roteiro, e não mais em listas separadas.

## Motivação

- Durante a viagem, a pergunta é "o que tem hoje / neste lugar?". A resposta hoje fica espalhada: o voucher está em
  Arquivos, o valor em Gastos e a dica em Dicas. Com o roteiro como base, tudo do trecho aparece junto.
- Um único código no lugar de dois apps (WPF e .NET MAUI), sem recompilar o APK nem copiá-lo para o Drive.
- Acesso de qualquer aparelho (celular, notebook, computador de outra pessoa).

## 1. Modelo de dados com o roteiro como base

### Princípios

1. **Vínculo opcional, nunca obrigatório.** Cada gasto, dica, arquivo ou tarefa aponta para um item do roteiro
   **ou para a viagem inteira**. Muita coisa não pertence a um momento: seguro viagem, passaporte, chip de celular,
   dicas gerais do país, tarefas de preparação. Com vínculo obrigatório, aparecem itens falsos no roteiro só para
   pendurar coisas.
2. **Itens com duração.** Hotel, aluguel de carro e passes cobrem vários dias. O item precisa de início e fim
   (data e, se quiser, hora), não só de um dia. Hoje a `ItineraryActivity` vive dentro de um único `ItineraryDay`
   (`StartSlot`/`DurationSlots`), e uma hospedagem de 4 noites vira 4 blocos ou um texto no resumo do dia.
3. **Um gasto, vários itens (no futuro).** Um voo de ida e volta, ou um passe que vale para três passeios. Começar
   com **um** vínculo por registro (`itineraryItemId`) e deixar o modelo aberto para virar uma lista
   (`itineraryItemIds`) sem quebrar dados antigos.
4. **As visões atuais continuam valendo.** A lista de Gastos por categoria, com o resumo e as cotações, as Tarefas
   e as Dicas continuam úteis no planejamento. Muda a organização principal: as telas de hoje viram **filtros e
   visões** sobre os mesmos dados (por exemplo, "todos os gastos", "gastos do dia 14", "gastos sem vínculo").

### Esboço

```
Trip
 ├─ itineraryVersions[]          (já existe: planos alternativos)
 │    └─ items[]                 ItineraryItem: id, title, type, start, end, place?, color, icon, details, hasPending
 ├─ expenses[]                   + itineraryItemId?   (null = viagem inteira)
 ├─ links (dicas)[]              + itineraryItemId?
 ├─ attachments[]                + itineraryItemId?
 ├─ tasks[]                      + itineraryItemId?
 └─ currencyRates[]              (sem mudança)
```

- `place` (nome, endereço, coordenadas) no item do roteiro substitui, para o dia a dia, o mapa do My Maps (ver
  seção 4).
- Na tela do item: o que está ligado a ele (gastos com status de pagamento, arquivos, dicas, tarefas pendentes).
- Na tela do dia: os itens do dia, com os totais dos gastos e as pendências.

### Pontos em aberto

- **Versões do roteiro.** Hoje existem várias versões (`ItineraryVersions`) e um banco de atividades sem horário
  (`BankActivities`). Se um gasto aponta para um item que só existe na versão A, o que aparece quando a versão B
  está ativa? Opções:
  1. o vínculo aponta para um id que pode existir em mais de uma versão (copiar a versão mantém os ids);
  2. o gasto aparece como "sem vínculo nesta versão";
  3. versões deixam de ser cópias inteiras e viram só variações de horário.

  A opção 1 parece a mais simples, mas precisa ser decidida antes de definir o formato.
- **Itens do banco** (sem dia nem horário) também podem receber vínculos: um passeio ainda sem data já pode ter
  voucher e valor.
- **Apagar um item do roteiro:** os registros ligados voltam para "viagem inteira", sem serem apagados, e o app avisa
  quantos eram.
- **Categorias continuam existindo** (as de gastos, tarefas, dicas e arquivos já implementadas). O vínculo com o
  roteiro é outra dimensão, não substitui a categoria.

## 2. Web com acesso off-line

### Requisito central

Sem conexão (avião, interior, roaming desligado), o app precisa **abrir, mostrar tudo da viagem, permitir editar e
abrir os anexos**. Isso é requisito desde o primeiro dia, não melhoria posterior.

### Arquitetura sugerida: local-first no navegador

- **PWA instalável**: um service worker guarda o próprio app (HTML/JS/CSS), que abre sem rede.
- **Os dados ficam no aparelho** (IndexedDB) e são a fonte de verdade da tela: ela lê e grava sempre no local, com
  ou sem rede. A sincronização roda em segundo plano quando há conexão.
- É a mesma filosofia local-first de hoje (dados com o usuário, não presos a um servidor), com o navegador no lugar
  da pasta.

### Opções de sincronização

| Opção | Prós | Contras |
|---|---|---|
| **Serviço pronto com modo off-line** (Firestore; Supabase com uma biblioteca de sync como PowerSync/ElectricSQL) | O mais simples de fazer funcionar; o modo off-line e a fila de envio já vêm prontos | Dados num serviço de terceiros; conta e possivelmente custo; menos "dono dos dados" |
| **Continuar com o `trip.json` no Google Drive** (API do Drive no navegador) | Mantém a ideia atual (arquivos no Drive do usuário); compatível com os apps atuais durante a transição | Login OAuth e renovação de token no navegador; conflitos resolvidos à mão (o arquivo inteiro é a unidade); anexos grandes pela API |
| **Bibliotecas próprias para sync off-line** (Automerge, Yjs) | Mesclam edições concorrentes automaticamente | Exagero para um único usuário; ainda precisam de um lugar para trocar os dados |

**Conflitos:** como é um único usuário em vários aparelhos, regras simples resolvem quase tudo: cada registro com
`updatedAt`, e **a última edição de cada registro vence** (não o arquivo inteiro). Exclusões viram marcações
("apagado em"), para não ressuscitarem na próxima sincronização.

> Observação: o TODO já registra que a edição off-line com sincronização posterior ficou fora do escopo do Android
> atual. A versão 3 é o lugar natural para isso.

### Arquivos (anexos) off-line

A parte mais delicada: vouchers, passagens e reservas são exatamente o que se precisa sem sinal.

- Botão **"Baixar viagem para uso off-line"**: baixa todos os anexos da viagem atual para o aparelho (Cache Storage
  ou OPFS) e mostra quanto ocupa.
- Pedir armazenamento persistente (`navigator.storage.persist()`), para o navegador não apagar os dados quando
  faltar espaço.
- Indicar em cada anexo se está disponível off-line.
- Viagens antigas não precisam ficar no aparelho: só a atual e as próximas.

### Cuidados por plataforma

- **iPhone/Safari:** sites não usados por alguns dias podem ter os dados apagados. Instalado na tela inicial, o app
  fica bem mais protegido, mas isso **precisa ser testado** antes de confiar.
- **Android/Chrome:** PWA instalada funciona bem off-line; armazenamento persistente costuma ser concedido para
  apps instalados.
- **Acesso direto a pastas** (File System Access API) não existe no Chrome do Android nem no Safari, então não dá
  para "abrir a pasta do Drive" como os apps atuais fazem. A sincronização tem de passar por uma API.

## 3. Ganhos e custos

**Ganhos**
- Um código só, em qualquer aparelho, sem instalar APK.
- O roteiro como centro, mais útil durante a viagem.
- Edição off-line com sincronização (hoje o Android é só para consulta e pequenas edições).

**Custos**
- Reescrever tudo do zero, sem aproveitar o código C#.
- Refazer funções do Windows que deram trabalho: arrastar entre categorias, edição inline, cotações automáticas
  (AwesomeAPI), quitar gasto e desfazer, alerta de pago a mais, exportação para PDF com links, e a grade do roteiro
  com blocos arrastáveis.
- Manter um serviço de sincronização (ou a integração com o Drive) funcionando.
- Testes off-line reais em celular, que não se resolvem só no computador.

## 4. Mapa

Hoje o mapa é um embed do Google My Maps, que **não funciona sem internet**. Na versão 3:

- cada item do roteiro tem um local (endereço e coordenadas) que abre no **app de mapas do celular** (Google Maps,
  Maps.me, Organic Maps), que têm mapas off-line próprios;
- um mapa próprio da viagem (Leaflet/MapLibre com os pontos do roteiro) pode vir depois. Guardar os mapas para uso
  off-line dentro do app é possível, mas dá bem mais trabalho e tem limites de uso dos provedores de mapas.

## 5. Plano sugerido (quando for a hora)

1. **Prova da parte off-line, antes de qualquer tela bonita.** Um PWA mínimo que, no celular:
   - abre uma viagem importada;
   - edita no modo avião;
   - sincroniza ao voltar a conexão (inclusive com edições nos dois aparelhos);
   - abre um PDF anexo sem rede;
   - continua com os dados depois de dias sem abrir (principalmente no iPhone).

   Se isso funcionar bem, o resto é trabalho normal. Se não, é melhor saber antes de reescrever tudo.
2. **Definir o modelo novo** (itens com duração, vínculos opcionais, versões do roteiro) e escrever um
   **importador do `trip.json` atual**, para trazer as viagens antigas. Na importação, os gastos, dicas, arquivos e
   tarefas entram como "viagem inteira"; ligá-los ao roteiro é trabalho manual (ou com sugestões por título/data).
3. **Telas de viagem primeiro** (hoje, dia, item, anexos off-line) e depois as de planejamento (grade do roteiro,
   gastos com cotações, exportação PDF).
4. **Manter os apps atuais** funcionando até a versão 3 cobrir o que é usado durante a viagem.

## Decisões a tomar antes de começar

- [ ] Onde sincronizar: serviço pronto, Google Drive ou outro.
- [ ] Como os vínculos se comportam entre versões do roteiro.
- [ ] Vínculo único ou múltiplo para gastos já na primeira versão.
- [ ] Mapa: só links para apps externos, ou mapa próprio.
- [ ] Tecnologia da interface web (a definir; sem preferência registrada).

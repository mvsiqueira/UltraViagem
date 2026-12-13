using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using System.Globalization;
using UltraViagem.Core;

namespace UltraViagem.App;

public static class TripPdfExporter
{
    private static readonly CultureInfo Ptbr = new("pt-BR");

    private const string Accent      = "#0F766E";
    private const string AccentLight = "#CCFBF1";
    private const string TextDefault = "#111827";
    private const string TextMuted   = "#6B7280";
    private const string RowAlt      = "#F9FAFB";
    private const string BorderColor = "#E5E7EB";
    private const string PendingRed  = "#DC2626";
    private const string LinkBlue    = "#0563C1"; // azul padrão de hyperlink

    public static void Export(Trip trip, string outputPath)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        Document.Create(container =>
        {
            // ── 1. Roteiro (landscape, uma página por versão) ────────────
            foreach (var version in trip.ItineraryVersions)
            {
                container.Page(page =>
                {
                    page.Size(new PageSize(297, 210, Unit.Millimetre)); // A4 landscape
                    page.MarginHorizontal(1.5f, Unit.Centimetre);
                    page.MarginVertical(1.5f, Unit.Centimetre);
                    page.DefaultTextStyle(ts => ts.FontFamily("Calibri").FontSize(10).FontColor(TextDefault));

                    SetupHeader(page, trip, $"Roteiro — {version.Name}");
                    page.Content().PaddingTop(8).Element(c => ItineraryDiagram(c, version, trip));
                });
            }

            // ── 2. Gastos (landscape) ────────────────────────────────────
            if (trip.Expenses.Count > 0)
            {
                container.Page(page =>
                {
                    page.Size(new PageSize(297, 210, Unit.Millimetre));
                    page.MarginHorizontal(1.5f, Unit.Centimetre);
                    page.MarginVertical(1.5f, Unit.Centimetre);
                    page.DefaultTextStyle(ts => ts.FontFamily("Calibri").FontSize(10).FontColor(TextDefault));
                    SetupHeader(page, trip, "Gastos");
                    page.Content().PaddingTop(8).Element(c => DetailedBudgetTable(c, trip));
                });
            }

            // ── 3. Dicas ─────────────────────────────────────────────────
            if (trip.Links.Count > 0)
            {
                container.Page(page =>
                {
                    ConfigurePortraitPage(page, trip, "Dicas");
                    page.Content().PaddingTop(10).Column(col =>
                    {
                        // Com categorias, agrupa como na tela; sem nenhuma, lista simples.
                        var grouped = trip.Links.Any(l => !string.IsNullOrWhiteSpace(l.Category));
                        foreach (var group in LinkItem.GroupByCategory(trip.Links))
                        {
                            if (grouped)
                                col.Item().PaddingTop(4).PaddingBottom(6).Element(c => GroupHeader(c, group.Key));
                            foreach (var link in group)
                                col.Item().PaddingBottom(8).Element(c => TipRow(c, link));
                        }
                    });
                });
            }

            // ── 4. Tarefas ────────────────────────────────────────────────
            if (trip.Tasks.Count > 0)
            {
                container.Page(page =>
                {
                    ConfigurePortraitPage(page, trip, "Tarefas");
                    page.Content().PaddingTop(10).Column(col =>
                    {
                        // Com categorias, agrupa como na tela (cabeçalho por categoria); sem nenhuma, lista simples.
                        var grouped = trip.Tasks.Any(t => !string.IsNullOrWhiteSpace(t.Category));
                        foreach (var group in TaskItem.GroupByCategory(trip.Tasks))
                        {
                            if (grouped)
                                col.Item().PaddingTop(6).PaddingBottom(5).Element(c => GroupHeader(c, group.Key));
                            foreach (var task in group)
                                col.Item().PaddingBottom(4).Element(c => TaskRow(c, task));
                        }
                    });
                });
            }

        }).GeneratePdf(outputPath);
    }

    // ─────────────────────────────────────────────────────────────────────
    // Page setup
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Header e footer padronizados (portrait e landscape).</summary>
    private static void SetupHeader(PageDescriptor page, Trip trip, string sectionTitle)
    {
        page.Header().Column(col =>
        {
            col.Item().Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text(trip.Title).FontSize(15).SemiBold().FontColor(Accent);
                    c.Item().Text(sectionTitle).FontSize(9).FontColor(TextMuted);
                });
                row.ConstantItem(80).AlignRight().AlignBottom()
                   .Text("UltraViagem").FontSize(9).Italic().FontColor(TextMuted);
            });
            col.Item().PaddingTop(5).LineHorizontal(1).LineColor(Accent);
        });

        page.Footer().AlignCenter().Text(text =>
        {
            text.Span("Página ").FontSize(8).FontColor(TextMuted);
            text.CurrentPageNumber().FontSize(8).FontColor(TextMuted);
            text.Span(" de ").FontSize(8).FontColor(TextMuted);
            text.TotalPages().FontSize(8).FontColor(TextMuted);
        });
    }

    private static void ConfigurePortraitPage(PageDescriptor page, Trip trip, string sectionTitle)
    {
        page.Size(PageSizes.A4);
        page.MarginHorizontal(2.2f, Unit.Centimetre);
        page.MarginVertical(2f, Unit.Centimetre);
        page.DefaultTextStyle(ts => ts.FontFamily("Calibri").FontSize(10).FontColor(TextDefault));
        SetupHeader(page, trip, sectionTitle);
    }

    // ─────────────────────────────────────────────────────────────────────
    // Itinerary diagram — pivotado: dias = linhas, slots = eixo horizontal
    // ─────────────────────────────────────────────────────────────────────

    private static void ItineraryDiagram(IContainer container, ItineraryVersion version, Trip trip)
    {
        var days = version.Itinerary;
        if (days.Count == 0)
        {
            container.AlignCenter().AlignMiddle()
                     .Text("Nenhum dia nesta versão.").FontColor(TextMuted);
            return;
        }

        const float DayLabelPt = 62f;  // largura fixa da célula do dia
        const float MinRowPt   = 28f;  // altura mínima de cada linha (cresce se o texto quebrar)
        int slotsPerDay        = trip.ItinerarySlotsPerDay;

        // Reduz fonte levemente quando há muitos slots (blocos mais estreitos).
        // Trips com ≤ 8 slots ficam com o tamanho padrão; acima disso diminui 0.3pt por slot extra.
        float actFontSize    = Math.Clamp(7.5f - Math.Max(0, slotsPerDay - 8) * 0.3f, 6f, 7.5f);
        float detailFontSize = Math.Clamp(actFontSize - 1.5f, 4.5f, 6f);

        container.Column(col =>
        {
            foreach (var (day, idx) in days.Select((d, i) => (d, i)))
            {
                var dayTitle = $"Dia {idx + 1}";
                var dayDate  = trip.StartDate?.AddDays(idx);
                col.Item().BorderBottom(0.5f).BorderColor(BorderColor)
                   .MinHeight(MinRowPt).Row(row =>
                   {
                       // Rótulo do dia
                       row.ConstantItem(DayLabelPt)
                          .Background(Accent)
                          .PaddingHorizontal(4).AlignMiddle()
                          .Text(dayDate.HasValue
                              ? $"{dayTitle} · {dayDate.Value.ToString("dd/MM", Ptbr)}"
                              : dayTitle)
                          .FontSize(7.5f).SemiBold().FontColor("#FFFFFF");

                       // Linha do tempo horizontal
                       int slot = 0;
                       foreach (var act in day.Activities.OrderBy(a => a.StartSlot))
                       {
                           int start = Math.Max(act.StartSlot, slot);
                           if (start > slot)
                               row.RelativeItem(start - slot).Background("#F3F4F6");

                           int dur = Math.Max(1, act.DurationSlots);
                           row.RelativeItem(dur)
                              .Background(act.Color)
                              .BorderLeft(0.5f).BorderColor(BorderColor)
                              .Layers(layers =>
                              {
                                  layers.PrimaryLayer()
                                        .Padding(2).AlignCenter().AlignMiddle()
                                        .Column(c =>
                                        {
                                            c.Item().AlignCenter()
                                                    .Text(act.Title).FontSize(actFontSize)
                                                    .FontColor(ContrastColor(act.Color));
                                            if (!string.IsNullOrWhiteSpace(act.Details))
                                                c.Item().AlignCenter()
                                                        .Text(act.Details).FontSize(detailFontSize)
                                                        .FontColor(ContrastColor(act.Color));
                                        });

                                  // Selo de pendência no canto superior esquerdo (como no app)
                                  if (act.HasPending)
                                      layers.Layer().AlignLeft().AlignTop().Padding(1.5f)
                                            .Element(b => PendingBadge(b, 8f));
                              });

                           slot = start + dur;
                       }

                       // Slots restantes vazios
                       if (slot < slotsPerDay)
                           row.RelativeItem(slotsPerDay - slot).Background("#F3F4F6");
                   });
            }
        });
    }

    // ─────────────────────────────────────────────────────────────────────
    // Section renderers
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Selo de pendência: círculo vermelho com "!" branco (mesmo visual do bloco no app).</summary>
    private static void PendingBadge(IContainer container, float size)
    {
        container.Width(size).Height(size)
                 .CornerRadius(size / 2).Background(PendingRed)
                 .Border(0.5f).BorderColor("#FFFFFF")
                 .AlignCenter().AlignMiddle()
                 .Text("!").FontSize(size * 0.72f).Bold().FontColor("#FFFFFF").LineHeight(1f);
    }

    /// <summary>Subtítulo de categoria nas listas agrupadas (Dicas e Tarefas).</summary>
    private static void GroupHeader(IContainer container, string name) =>
        container.Text(name).FontSize(11).SemiBold().FontColor(Accent);

    private static void TaskRow(IContainer container, TaskItem task)
    {
        var done = task.Status == "done";
        container.Row(row =>
        {
            Checkbox(row.ConstantItem(18), done);
            row.RelativeItem().PaddingLeft(7).Column(col =>
            {
                col.Item().Text(task.Title).FontSize(10)
                   .FontColor(done ? TextMuted : TextDefault)
                   .Strikethrough(done);
                if (!string.IsNullOrWhiteSpace(task.Notes))
                    col.Item().Element(l => LinkText(l, task.Notes, 8f));
            });
        });
    }

    private static void Checkbox(IContainer container, bool done)
    {
        var box = container.AlignTop().PaddingTop(1).Width(12).Height(12);
        if (done)
            box.Background(Accent).Border(1).BorderColor(Accent)
               .AlignCenter().AlignMiddle()
               .Text("✓").FontSize(6.5f).SemiBold().FontColor("#FFFFFF");
        else
            box.Border(1).BorderColor("#9CA3AF")
               .AlignCenter().AlignMiddle()
               .Text(" ").FontSize(1f);
    }

    private static void DetailedBudgetTable(IContainer container, Trip trip)
    {
        decimal totalBase = trip.Expenses.Where(e => e.IsActive).Sum(e => e.SubtotalBase);
        decimal totalPaid = trip.Expenses.Where(e => e.IsActive).Sum(e => e.PaidAmount);

        container.Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                cols.ConstantColumn(18);    // #
                cols.RelativeColumn(3.5f);  // Item
                cols.RelativeColumn(1.5f);  // Tipo
                cols.RelativeColumn(1.5f);  // Fornecedor
                cols.RelativeColumn(0.8f);  // Moeda
                cols.RelativeColumn(1.5f);  // Preço unit.
                cols.RelativeColumn(1f);    // Pes.×Qtd
                cols.RelativeColumn(1.2f);  // Câmbio
                cols.RelativeColumn(1.8f);  // Total base
                cols.RelativeColumn(1.8f);  // Pago base
            });

            table.Header(h =>
            {
                void HCell(string label, bool right = false)
                {
                    var cell = h.Cell().Background(AccentLight).Padding(3);
                    (right ? cell.AlignRight() : cell)
                        .Text(label).FontSize(7.5f).SemiBold().FontColor(Accent);
                }
                HCell("#",                        right: true);
                HCell("Item");
                HCell("Tipo");
                HCell("Fornecedor");
                HCell("Moeda");
                HCell("Preço unit.",               right: true);
                HCell("Pes.×Qtd",                  right: true);
                HCell("Câmbio",                    right: true);
                HCell($"Total ({trip.BaseCurrency})",right: true);
                HCell($"Pago ({trip.BaseCurrency})", right: true);
            });

            for (var i = 0; i < trip.Expenses.Count; i++)
            {
                var exp = trip.Expenses[i];
                var bg  = i % 2 == 0 ? "#FFFFFF" : RowAlt;
                var fg  = exp.IsActive ? TextDefault : TextMuted;

                decimal unitPrice = exp.Price + exp.Taxes;
                string  rateStr   = string.Equals(exp.Currency, trip.BaseCurrency,
                                        StringComparison.OrdinalIgnoreCase)
                                  ? "—"
                                  : exp.ExchangeRateToBase.ToString($"N{trip.RateDecimalDigits}", Ptbr);

                table.Cell().Background(bg).Padding(3).AlignRight()
                     .Text($"{i + 1}").FontSize(7.5f).FontColor(TextMuted);

                table.Cell().Background(bg).Padding(3).Column(c =>
                {
                    c.Item().Text(exp.IsActive ? exp.Title : $"[inativo] {exp.Title}")
                            .FontSize(8f).FontColor(fg);
                    if (!string.IsNullOrWhiteSpace(exp.Notes))
                        c.Item().Element(l => LinkText(l, exp.Notes, 6.5f));
                    if (!string.IsNullOrWhiteSpace(exp.Link))
                        c.Item().Element(l => LinkText(l, exp.Link, 6.5f));
                });

                table.Cell().Background(bg).Padding(3)
                     .Text(exp.Type ?? "").FontSize(7.5f).FontColor(TextMuted);
                table.Cell().Background(bg).Padding(3)
                     .Text(exp.Company ?? "").FontSize(7.5f).FontColor(TextMuted);
                table.Cell().Background(bg).Padding(3)
                     .Text(exp.Currency).FontSize(7.5f).FontColor(TextMuted);
                table.Cell().Background(bg).Padding(3).AlignRight()
                     .Text(unitPrice.ToString("N2", Ptbr)).FontSize(7.5f).FontColor(fg);
                table.Cell().Background(bg).Padding(3).AlignRight()
                     .Text($"{exp.People}×{exp.Quantity}").FontSize(7.5f).FontColor(fg);
                table.Cell().Background(bg).Padding(3).AlignRight()
                     .Text(rateStr).FontSize(7.5f).FontColor(TextMuted);
                table.Cell().Background(bg).Padding(3).AlignRight()
                     .Text(exp.IsActive ? Fmt(exp.SubtotalBase, trip.BaseCurrency) : "—")
                     .FontSize(7.5f).FontColor(fg);
                table.Cell().Background(bg).Padding(3).AlignRight()
                     .Text(exp.IsActive && exp.PaidAmount > 0
                           ? Fmt(exp.PaidAmount, trip.BaseCurrency) : "—")
                     .FontSize(7.5f).FontColor(fg);
            }

            // Linha de totais
            table.Cell().ColumnSpan(8).BorderTop(1).BorderColor(BorderColor).Padding(3)
                 .Text("Total").FontSize(8).SemiBold();
            table.Cell().BorderTop(1).BorderColor(BorderColor).Padding(3).AlignRight()
                 .Text(Fmt(totalBase, trip.BaseCurrency)).FontSize(8).SemiBold().FontColor(Accent);
            table.Cell().BorderTop(1).BorderColor(BorderColor).Padding(3).AlignRight()
                 .Text(Fmt(totalPaid, trip.BaseCurrency)).FontSize(8).SemiBold().FontColor(Accent);
        });
    }

    private static void TipRow(IContainer container, LinkItem link)
    {
        container.Column(col =>
        {
            col.Item().Text(link.Title).FontSize(10).SemiBold();
            if (!string.IsNullOrWhiteSpace(link.Url))
                col.Item().Element(l => LinkText(l, link.Url, 8f));
        });
    }

    /// <summary>
    /// Texto secundário (cinza) em que cada endereço web (http/https), sozinho ou no meio do texto, sai no estilo
    /// padrão de link: azul, sublinhado e clicável no PDF.
    /// </summary>
    private static void LinkText(IContainer container, string text, float size)
    {
        container.Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(size).FontColor(TextMuted));
            foreach (var (part, isUrl) in PdfLinks.Split(text))
            {
                if (isUrl) t.Hyperlink(part, part).FontColor(LinkBlue).Underline();
                else t.Span(part);
            }
        });
    }

    // ─────────────────────────────────────────────────────────────────────
    // Utilities
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>Retorna preto ou branco conforme o brilho percebido do fundo hex.</summary>
    private static string ContrastColor(string hexColor)
    {
        hexColor = hexColor.TrimStart('#');
        if (hexColor.Length < 6) return TextDefault;
        int r = Convert.ToInt32(hexColor[0..2], 16);
        int g = Convert.ToInt32(hexColor[2..4], 16);
        int b = Convert.ToInt32(hexColor[4..6], 16);
        double brightness = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
        return brightness > 0.55 ? TextDefault : "#FFFFFF";
    }

    private static string Fmt(decimal value, string currency) =>
        currency == "BRL" ? value.ToString("C2", Ptbr) : $"{currency} {value:N2}";
}

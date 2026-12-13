using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using UltraViagem.Core;
using Cell  = MigraDoc.DocumentObjectModel.Tables.Cell;
using Color = MigraDoc.DocumentObjectModel.Color;
using VerticalAlignment = MigraDoc.DocumentObjectModel.Tables.VerticalAlignment;

namespace UltraViagem.Android.Services;

/// <summary>
/// Geração de PDF no Android via MigraDoc/PDFsharp (o QuestPDF usado no Windows não roda
/// no Android). Reproduz de perto o layout do <c>TripPdfExporter</c> do app desktop.
/// </summary>
public static class AndroidPdfExporter
{
    private static readonly CultureInfo Ptbr = new("pt-BR");
    private static bool _fontReady;

    private const string Accent      = "0F766E";
    private const string AccentLight = "CCFBF1";
    private const string TextDefault = "111827";
    private const string TextMuted   = "6B7280";
    private const string RowAlt      = "F9FAFB";
    private const string BorderHex   = "E5E7EB";
    private const string SlotEmpty   = "F3F4F6";
    private const string LinkBlue    = "0563C1"; // azul padrão de hyperlink

    private const string Font = "Calibri";

    public static void Export(Trip trip, string outputPath)
    {
        if (!_fontReady)
        {
            GlobalFontSettings.FontResolver = CalibriFontResolver.Instance;
            _fontReady = true;
        }

        var doc = new Document();
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = Font;
        normal.Font.Size = 10;
        normal.Font.Color = C(TextDefault);
        normal.ParagraphFormat.SpaceAfter = 0;
        normal.ParagraphFormat.LineSpacingRule = LineSpacingRule.Single;

        // 1. Roteiro (landscape, uma seção por versão)
        foreach (var version in trip.ItineraryVersions)
        {
            var s = NewSection(doc, trip, $"Roteiro — {version.Name}", landscape: true);
            ItineraryDiagram(s, version, trip);
        }

        // 2. Gastos (landscape)
        if (trip.Expenses.Count > 0)
        {
            var s = NewSection(doc, trip, "Gastos", landscape: true);
            DetailedBudgetTable(s, trip);
        }

        // 3. Dicas
        if (trip.Links.Count > 0)
        {
            var s = NewSection(doc, trip, "Dicas", landscape: false);
            // Com categorias, agrupa como no app Windows; sem nenhuma, lista simples.
            var groupedLinks = trip.Links.Any(l => !string.IsNullOrWhiteSpace(l.Category));
            foreach (var group in LinkItem.GroupByCategory(trip.Links))
            {
                if (groupedLinks) GroupHeader(s, group.Key);
                foreach (var link in group) TipRow(s, link);
            }
        }

        // 4. Tarefas
        if (trip.Tasks.Count > 0)
        {
            var s = NewSection(doc, trip, "Tarefas", landscape: false);
            // Com categorias, agrupa como no app Windows (cabeçalho por categoria); sem nenhuma, lista simples.
            var grouped = trip.Tasks.Any(t => !string.IsNullOrWhiteSpace(t.Category));
            foreach (var group in TaskItem.GroupByCategory(trip.Tasks))
            {
                if (grouped) GroupHeader(s, group.Key);
                foreach (var task in group) TaskRow(s, task);
            }
        }

        var renderer = new PdfDocumentRenderer { Document = doc };
        renderer.RenderDocument();
        renderer.PdfDocument.Save(outputPath);
    }

    // ── Setup de seção (header + footer + margens) ───────────────────────

    private static Section NewSection(Document doc, Trip trip, string sectionTitle, bool landscape)
    {
        var section = doc.AddSection();
        var ps = section.PageSetup;
        ps.PageFormat = PageFormat.A4;
        if (landscape)
        {
            ps.Orientation = Orientation.Landscape;
            ps.LeftMargin = ps.RightMargin = Unit.FromCentimeter(1.5);
            ps.TopMargin    = Unit.FromCentimeter(2.8);   // cabeçalho (título + seção + linha) ocupa ~1,6 cm abaixo dos 0,8 cm
            ps.BottomMargin = Unit.FromCentimeter(1.8);
            ps.HeaderDistance = Unit.FromCentimeter(0.8);
            ps.FooterDistance = Unit.FromCentimeter(0.8);
        }
        else
        {
            ps.Orientation = Orientation.Portrait;
            ps.LeftMargin = ps.RightMargin = Unit.FromCentimeter(2.2);
            ps.TopMargin    = Unit.FromCentimeter(2.8);
            ps.BottomMargin = Unit.FromCentimeter(2.0);
            ps.HeaderDistance = Unit.FromCentimeter(1.0);
            ps.FooterDistance = Unit.FromCentimeter(1.0);
        }

        // Header: título + seção (esq) / "UltraViagem" (dir) + linha accent
        var header = section.Headers.Primary;
        var ht = header.AddTable();
        ht.Borders.Width = 0;
        ht.AddColumn(Unit.FromCentimeter(landscape ? 24.7 : 14.6));
        ht.AddColumn(Unit.FromCentimeter(2.0));
        var hr = ht.AddRow();

        var left = hr.Cells[0];
        var pTitle = left.AddParagraph(trip.Title);
        pTitle.Format.Font.Size = 15; pTitle.Format.Font.Bold = true; pTitle.Format.Font.Color = C(Accent);
        var pSec = left.AddParagraph(sectionTitle);
        pSec.Format.Font.Size = 9; pSec.Format.Font.Color = C(TextMuted);

        var right = hr.Cells[1];
        right.VerticalAlignment = VerticalAlignment.Bottom;
        var pApp = right.AddParagraph("UltraViagem");
        pApp.Format.Alignment = ParagraphAlignment.Right;
        pApp.Format.Font.Size = 9; pApp.Format.Font.Italic = true; pApp.Format.Font.Color = C(TextMuted);

        var line = header.AddParagraph();
        line.Format.SpaceBefore = Unit.FromPoint(5);
        line.Format.Borders.Bottom.Width = 1;
        line.Format.Borders.Bottom.Color = C(Accent);
        line.Format.SpaceAfter = Unit.FromPoint(8);

        // Footer: "Página X de Y"
        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.Alignment = ParagraphAlignment.Center;
        footer.Format.Font.Size = 8; footer.Format.Font.Color = C(TextMuted);
        footer.AddText("Página ");
        footer.AddPageField();
        footer.AddText(" de ");
        footer.AddNumPagesField();

        return section;
    }

    // ── Roteiro (diagrama horizontal por slots) ──────────────────────────

    private static void ItineraryDiagram(Section section, ItineraryVersion version, Trip trip)
    {
        var days = version.Itinerary;
        if (days.Count == 0)
        {
            Muted(section.AddParagraph("Nenhum dia nesta versão."));
            return;
        }

        int slots = Math.Max(1, trip.ItinerarySlotsPerDay);
        float actFont    = Math.Clamp(7.5f - Math.Max(0, slots - 8) * 0.3f, 6f, 7.5f);
        float detailFont = Math.Clamp(actFont - 1.5f, 4.5f, 6f);

        double labelCm = Unit.FromPoint(62).Centimeter;
        double slotCm  = (26.7 - labelCm) / slots;

        var table = section.AddTable();
        table.Borders.Width = 0;
        table.AddColumn(Unit.FromPoint(62));
        for (int i = 0; i < slots; i++)
            table.AddColumn(Unit.FromCentimeter(slotCm));

        for (int idx = 0; idx < days.Count; idx++)
        {
            var day = days[idx];

            // O MigraDoc não sobrepõe elementos numa célula. Para o selo de pendência ficar no canto superior esquerdo
            // do bloco, o dia com pendência usa duas linhas: uma faixa fina em cima (selo) e a linha do título embaixo.
            // As demais células mesclam as duas linhas, e o dia continua com a altura normal.
            bool hasBadge = day.Activities.Any(a => a.HasPending);
            var row = table.AddRow();
            row.Height = Unit.FromPoint(hasBadge ? BadgeRowPt : 28);
            row.HeightRule = RowHeightRule.AtLeast;
            row.VerticalAlignment = VerticalAlignment.Center;

            var titleRow = row;
            if (hasBadge)
            {
                row.KeepWith = 1;
                titleRow = table.AddRow();
                titleRow.Height = Unit.FromPoint(28 - BadgeRowPt);
                titleRow.HeightRule = RowHeightRule.AtLeast;
                titleRow.VerticalAlignment = VerticalAlignment.Center;
                row.Cells[0].MergeDown = 1;
            }

            // borda inferior em toda a linha
            for (int c = 0; c <= slots; c++)
            {
                titleRow.Cells[c].Borders.Bottom.Width = 0.5;
                titleRow.Cells[c].Borders.Bottom.Color = C(BorderHex);
            }
            if (hasBadge) BottomBorder(row.Cells[0]);

            // rótulo do dia
            var dayDate = trip.StartDate?.AddDays(idx);
            row.Cells[0].Shading.Color = C(Accent);
            var lbl = row.Cells[0].AddParagraph(dayDate.HasValue
                ? $"Dia {idx + 1} · {dayDate.Value.ToString("dd/MM", Ptbr)}"
                : $"Dia {idx + 1}");
            lbl.Format.Font.Size = 7.5; lbl.Format.Font.Bold = true; lbl.Format.Font.Color = C("FFFFFF");

            int slot = 0;
            foreach (var act in day.Activities.OrderBy(a => a.StartSlot))
            {
                int start = Math.Max(act.StartSlot, slot);
                if (start >= slots) break;
                for (int g = slot; g < start; g++) EmptySlot(row.Cells[1 + g], hasBadge);

                int dur = Math.Max(1, act.DurationSlots);
                int end = Math.Min(start + dur, slots);
                int span = end - start;

                var cell = row.Cells[1 + start];
                ActivityCell(cell, act.Color, span);
                if (act.HasPending)
                {
                    PendingBadge(cell);
                    cell.Borders.Bottom.Width = 0.25;            // cobre a emenda entre as duas linhas
                    cell.Borders.Bottom.Color = C(act.Color);
                    cell = titleRow.Cells[1 + start];
                    ActivityCell(cell, act.Color, span);
                }
                else if (hasBadge)
                {
                    cell.MergeDown = 1;
                    BottomBorder(cell);
                }

                var fg = C(ContrastColor(act.Color));
                var pa = cell.AddParagraph(act.Title);
                pa.Format.Alignment = ParagraphAlignment.Center;
                pa.Format.Font.Size = actFont; pa.Format.Font.Color = fg;
                if (!string.IsNullOrWhiteSpace(act.Details))
                {
                    var pd = cell.AddParagraph(act.Details);
                    pd.Format.Alignment = ParagraphAlignment.Center;
                    pd.Format.Font.Size = detailFont; pd.Format.Font.Color = fg;
                }

                slot = end;
            }

            for (int g = slot; g < slots; g++) EmptySlot(row.Cells[1 + g], hasBadge);
        }
    }

    private const double BadgeRowPt  = 9;   // faixa do selo, dentro dos 28 pt da linha do dia
    private const double BadgeSizePt = 8;

    private static void ActivityCell(Cell cell, string color, int span)
    {
        cell.Shading.Color = C(color);
        if (span > 1) cell.MergeRight = span - 1;
        cell.Borders.Left.Width = 0.5;
        cell.Borders.Left.Color = C(BorderHex);
    }

    private static void EmptySlot(Cell cell, bool mergeDown)
    {
        cell.Shading.Color = C(SlotEmpty);
        if (!mergeDown) return;
        cell.MergeDown = 1;
        BottomBorder(cell);
    }

    private static void BottomBorder(Cell cell)
    {
        cell.Borders.Bottom.Width = 0.5;
        cell.Borders.Bottom.Color = C(BorderHex);
    }

    /// <summary>Selo de pendência (círculo vermelho com "!") no canto superior esquerdo do bloco.</summary>
    private static void PendingBadge(Cell cell)
    {
        cell.VerticalAlignment = VerticalAlignment.Top;
        var p = cell.AddParagraph();
        p.Format.Alignment = ParagraphAlignment.Left;
        p.Format.LeftIndent = Unit.FromPoint(-2);   // aproxima da borda (a célula tem recuo padrão)
        p.Format.Font.Size = 1;                     // a altura da faixa vem só da imagem
        var img = p.AddImage(BadgeImage.Value);
        img.LockAspectRatio = true;
        img.Height = Unit.FromPoint(BadgeSizePt);
    }

    private static readonly Lazy<string> BadgeImage = new(() =>
    {
        const string name = "UltraViagem.Android.Pdf.pending-badge.png";
        using var s = typeof(AndroidPdfExporter).Assembly.GetManifestResourceStream(name)
                      ?? throw new FileNotFoundException($"Imagem embutida não encontrada: {name}");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return "base64:" + Convert.ToBase64String(ms.ToArray());
    });

    // ── Dicas ─────────────────────────────────────────────────────────────

    private static void TipRow(Section section, LinkItem link)
    {
        var pt = section.AddParagraph(link.Title);
        pt.Format.Font.Size = 10; pt.Format.Font.Bold = true;
        if (!string.IsNullOrWhiteSpace(link.Url))
        {
            LinkText(section.AddParagraph(), link.Url, 8);
        }
        section.AddParagraph().Format.SpaceAfter = Unit.FromPoint(8);
    }

    // ── Tarefas ─────────────────────────────────────────────────────────

    /// <summary>Subtítulo de categoria nas listas agrupadas (Dicas e Tarefas).</summary>
    private static void GroupHeader(Section section, string name)
    {
        var p = section.AddParagraph(name);
        p.Format.Font.Size = 11; p.Format.Font.Bold = true;
        p.Format.Font.Color = C(Accent);
        p.Format.SpaceBefore = Unit.FromPoint(6);
        p.Format.SpaceAfter = Unit.FromPoint(5);
        p.Format.KeepWithNext = true;
    }

    private static void TaskRow(Section section, TaskItem task)
    {
        bool done = task.Status == "done";

        var t = section.AddTable();
        t.Borders.Width = 0;
        t.AddColumn(Unit.FromPoint(18));
        t.AddColumn(Unit.FromCentimeter(15.5));
        var r = t.AddRow();

        var box = r.Cells[0];
        var pb = box.AddParagraph(done ? "✓" : "");
        pb.Format.Alignment = ParagraphAlignment.Center;
        pb.Format.Font.Size = done ? 7 : 1;
        if (done)
        {
            box.Shading.Color = C(Accent);
            pb.Format.Font.Bold = true; pb.Format.Font.Color = C("FFFFFF");
        }
        else
        {
            box.Borders.Width = 1; box.Borders.Color = C("9CA3AF");
        }

        var pTitle = r.Cells[1].AddParagraph(task.Title);
        pTitle.Format.LeftIndent = Unit.FromPoint(7);
        pTitle.Format.Font.Size = 10;
        pTitle.Format.Font.Color = done ? C(TextMuted) : C(TextDefault);
        if (!string.IsNullOrWhiteSpace(task.Notes))
        {
            var pn = r.Cells[1].AddParagraph();
            pn.Format.LeftIndent = Unit.FromPoint(7);
            LinkText(pn, task.Notes, 8);
        }

        section.AddParagraph().Format.SpaceAfter = Unit.FromPoint(4);
    }

    // ── Gastos (tabela completa) ─────────────────────────────────────────

    private static void DetailedBudgetTable(Section section, Trip trip)
    {
        decimal totalBase = trip.Expenses.Where(e => e.IsActive).Sum(e => e.SubtotalBase);
        decimal totalPaid = trip.Expenses.Where(e => e.IsActive).Sum(e => e.PaidAmount);

        double u = (26.7 - Unit.FromPoint(18).Centimeter) / 14.6;
        var table = section.AddTable();
        table.Borders.Width = 0;
        table.AddColumn(Unit.FromPoint(18));          // #
        foreach (var f in new[] { 3.5, 1.5, 1.5, 0.8, 1.5, 1.0, 1.2, 1.8, 1.8 })
            table.AddColumn(Unit.FromCentimeter(u * f));

        var h = table.AddRow();
        HeaderCell(h.Cells[0], "#", true);
        HeaderCell(h.Cells[1], "Item", false);
        HeaderCell(h.Cells[2], "Tipo", false);
        HeaderCell(h.Cells[3], "Fornecedor", false);
        HeaderCell(h.Cells[4], "Moeda", false);
        HeaderCell(h.Cells[5], "Preço unit.", true);
        HeaderCell(h.Cells[6], "Pes.×Qtd", true);
        HeaderCell(h.Cells[7], "Câmbio", true);
        HeaderCell(h.Cells[8], $"Total ({trip.BaseCurrency})", true);
        HeaderCell(h.Cells[9], $"Pago ({trip.BaseCurrency})", true);
        foreach (Cell c in h.Cells) c.Format.Font.Size = 7.5;

        for (int i = 0; i < trip.Expenses.Count; i++)
        {
            var exp = trip.Expenses[i];
            var bg = i % 2 == 0 ? "FFFFFF" : RowAlt;
            var fg = exp.IsActive ? TextDefault : TextMuted;
            decimal unitPrice = exp.Price + exp.Taxes;
            string rateStr = string.Equals(exp.Currency, trip.BaseCurrency, StringComparison.OrdinalIgnoreCase)
                ? "—" : exp.ExchangeRateToBase.ToString($"N{trip.RateDecimalDigits}", Ptbr);

            var row = table.AddRow();
            Cell(row.Cells[0], $"{i + 1}", 7.5, TextMuted, bg, right: true);

            var item = row.Cells[1]; item.Shading.Color = C(bg);
            var pi = item.AddParagraph(exp.IsActive ? exp.Title : $"[inativo] {exp.Title}");
            pi.Format.Font.Size = 8; pi.Format.Font.Color = C(fg);
            if (!string.IsNullOrWhiteSpace(exp.Notes))
            {
                LinkText(item.AddParagraph(), exp.Notes, 6.5);
            }
            if (!string.IsNullOrWhiteSpace(exp.Link))
            {
                LinkText(item.AddParagraph(), exp.Link, 6.5);
            }

            Cell(row.Cells[2], exp.Type ?? "", 7.5, TextMuted, bg);
            Cell(row.Cells[3], exp.Company ?? "", 7.5, TextMuted, bg);
            Cell(row.Cells[4], exp.Currency, 7.5, TextMuted, bg);
            Cell(row.Cells[5], unitPrice.ToString("N2", Ptbr), 7.5, fg, bg, right: true);
            Cell(row.Cells[6], $"{exp.People}×{exp.Quantity}", 7.5, fg, bg, right: true);
            Cell(row.Cells[7], rateStr, 7.5, TextMuted, bg, right: true);
            Cell(row.Cells[8], exp.IsActive ? Fmt(exp.SubtotalBase, trip.BaseCurrency) : "—", 7.5, fg, bg, right: true);
            Cell(row.Cells[9], exp.IsActive && exp.PaidAmount > 0 ? Fmt(exp.PaidAmount, trip.BaseCurrency) : "—", 7.5, fg, bg, right: true);
        }

        var tr = table.AddRow();
        var c0 = tr.Cells[0]; c0.MergeRight = 7;
        TotalCell(c0, "Total", false, TextDefault, 8);
        TotalCell(tr.Cells[8], Fmt(totalBase, trip.BaseCurrency), true, Accent, 8);
        TotalCell(tr.Cells[9], Fmt(totalPaid, trip.BaseCurrency), true, Accent, 8);
    }

    // ── Helpers de célula ────────────────────────────────────────────────

    private static void HeaderCell(Cell cell, string label, bool right)
    {
        cell.Shading.Color = C(AccentLight);
        var p = cell.AddParagraph(label);
        if (right) p.Format.Alignment = ParagraphAlignment.Right;
        p.Format.Font.Size = 8; p.Format.Font.Bold = true; p.Format.Font.Color = C(Accent);
    }

    private static void Cell(Cell cell, string text, double size, string colorHex, string bgHex, bool right = false)
    {
        cell.Shading.Color = C(bgHex);
        var p = cell.AddParagraph(text);
        if (right) p.Format.Alignment = ParagraphAlignment.Right;
        p.Format.Font.Size = size; p.Format.Font.Color = C(colorHex);
    }

    private static void TotalCell(Cell cell, string text, bool right, string colorHex, double size = 9)
    {
        cell.Borders.Top.Width = 1; cell.Borders.Top.Color = C(BorderHex);
        var p = cell.AddParagraph(text);
        if (right) p.Format.Alignment = ParagraphAlignment.Right;
        p.Format.Font.Size = size; p.Format.Font.Bold = true; p.Format.Font.Color = C(colorHex);
    }

    private static void Muted(Paragraph p) { p.Format.Font.Color = C(TextMuted); }

    /// <summary>
    /// Texto secundário (cinza) em que cada endereço web (http/https), sozinho ou no meio do texto, sai no estilo
    /// padrão de link: azul, sublinhado e clicável no PDF.
    /// </summary>
    private static void LinkText(Paragraph p, string text, double size)
    {
        p.Format.Font.Size = size;
        Muted(p);
        foreach (var (part, isUrl) in PdfLinks.Split(text))
        {
            if (isUrl)
            {
                var ft = p.AddHyperlink(part, HyperlinkType.Web).AddFormattedText(part);
                ft.Font.Color = C(LinkBlue);
                ft.Font.Underline = Underline.Single;
            }
            else p.AddText(part);
        }
    }

    // ── Utilidades ───────────────────────────────────────────────────────

    private static Color C(string hex)
    {
        hex = hex.TrimStart('#');
        return new Color(
            Convert.ToByte(hex[0..2], 16),
            Convert.ToByte(hex[2..4], 16),
            Convert.ToByte(hex[4..6], 16));
    }

    private static string ContrastColor(string hexColor)
    {
        hexColor = hexColor.TrimStart('#');
        if (hexColor.Length < 6) return TextDefault;
        int r = Convert.ToInt32(hexColor[0..2], 16);
        int g = Convert.ToInt32(hexColor[2..4], 16);
        int b = Convert.ToInt32(hexColor[4..6], 16);
        double brightness = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
        return brightness > 0.55 ? TextDefault : "FFFFFF";
    }

    private static string Fmt(decimal value, string currency) =>
        currency == "BRL" ? value.ToString("C2", Ptbr) : $"{currency} {value.ToString("N2", Ptbr)}";
}

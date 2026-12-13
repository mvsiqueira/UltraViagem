using System.Text.Json.Serialization;

namespace UltraViagem.Core;

public sealed class Trip
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public string BaseCurrency { get; set; } = "BRL";
    public int People { get; set; } = 1;
    public int RateDecimalDigits { get; set; } = 2;
    public string? MyMapsUrl { get; set; }
    public int ItinerarySlotsPerDay { get; set; } = 16;
    public int ItineraryBlockHeight { get; set; } = 44;
    public int ItineraryFontSize { get; set; } = 11;
    public bool ShowItineraryGrid { get; set; } = false;
    public List<ItineraryVersion> ItineraryVersions { get; set; } = [];
    public string ActiveVersionId { get; set; } = "";
    public List<TaskItem> Tasks { get; set; } = [];
    public List<LinkItem> Links { get; set; } = [];
    public List<ExpenseItem> Expenses { get; set; } = [];
    public List<CurrencyRateItem> CurrencyRates { get; set; } = [];
    public List<AttachmentItem> Attachments { get; set; } = [];

    /// <summary>
    /// Nome de arquivo sugerido ao exportar o PDF: o nome (título) atual da viagem, trocando por espaço os caracteres
    /// proibidos em nomes de arquivo (Windows/Android). Não usa o Id, que é fixado na criação e não acompanha
    /// renomeações. Sem título, cai para o Id e, por fim, "viagem".
    /// </summary>
    public string SuggestedPdfFileName()
    {
        const string invalid = "\\/:*?\"<>|";
        var invalidOs = Path.GetInvalidFileNameChars();
        var chars = (Title ?? "")
            .Select(c => invalid.Contains(c) || invalidOs.Contains(c) || char.IsControl(c) ? ' ' : c)
            .ToArray();
        var name = string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(name)) name = string.IsNullOrWhiteSpace(Id) ? "viagem" : Id;
        return name + ".pdf";
    }
}

public sealed class ItineraryVersion
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "Versão 1";
    public List<ItineraryDay> Itinerary { get; set; } = [];
    public int BankRows { get; set; } = 2;
    public List<ItineraryActivity> BankActivities { get; set; } = [];
}

public sealed class ItineraryDay
{
    public string Id { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<ItineraryActivity> Activities { get; set; } = [];
}

public sealed class ItineraryActivity
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Type { get; set; } = "Atividade";
    public string Color { get; set; } = "#DBEAFE";
    public string Icon { get; set; } = "";
    public int StartSlot { get; set; } = 0;
    public int DurationSlots { get; set; } = 2;
    public int BankRow { get; set; } = 0;
    public string? Details { get; set; }
    public string? AdditionalData { get; set; }

    /// <summary>Atividade com algo a resolver (reserva, confirmação etc.). Omitido do JSON quando false.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasPending { get; set; }
}

public sealed class TaskItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Status { get; set; } = "pending";
    public string? Category { get; set; }
    public string? Notes { get; set; }

    /// <summary>Nome do grupo da tarefa: a categoria, ou "Outros" quando vazia (mesma regra dos gastos).</summary>
    public static string CategoryName(string? category) => Categories.Name(category);

    /// <summary>Agrupa as tarefas por categoria, na ordem em que cada categoria aparece na lista.</summary>
    public static IEnumerable<IGrouping<string, TaskItem>> GroupByCategory(IEnumerable<TaskItem> tasks) =>
        Categories.Group(tasks, task => task.Category);
}

/// <summary>Regra comum de agrupamento por categoria (tarefas, dicas e arquivos; os gastos usam a mesma ideia).</summary>
public static class Categories
{
    public const string Default = "Outros";

    /// <summary>Nome do grupo: a categoria sem espaços nas pontas, ou "Outros" quando vazia.</summary>
    public static string Name(string? category) =>
        string.IsNullOrWhiteSpace(category) ? Default : category.Trim();

    /// <summary>Agrupa pela categoria (sem diferenciar maiúsculas), na ordem em que cada uma aparece na lista.</summary>
    public static IEnumerable<IGrouping<string, T>> Group<T>(IEnumerable<T> items, Func<T, string?> category) =>
        items.GroupBy(item => Name(category(item)), StringComparer.OrdinalIgnoreCase);
}

public sealed class LinkItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Category { get; set; }

    /// <summary>Agrupa as dicas por categoria (vazia = "Outros"), na ordem em que cada categoria aparece.</summary>
    public static IEnumerable<IGrouping<string, LinkItem>> GroupByCategory(IEnumerable<LinkItem> links) =>
        Categories.Group(links, link => link.Category);
}

public sealed class ExpenseItem
{
    public string Id { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public string Title { get; set; } = "";
    public string? Type { get; set; }
    public string? Company { get; set; }
    public string? Link { get; set; }
    public string? Notes { get; set; }
    public decimal Price { get; set; }
    public decimal Taxes { get; set; }
    public int People { get; set; } = 1;
    public int Quantity { get; set; } = 1;
    public string Currency { get; set; } = "BRL";
    public decimal ExchangeRateToBase { get; set; } = 1m;
    public bool UseFixedRate { get; set; } = false;
    public decimal PaidAmount { get; set; }

    public decimal Subtotal => (Price + Taxes) * People * Quantity;
    public decimal SubtotalBase => IsActive ? Subtotal * ExchangeRateToBase : 0m;
}

public sealed class CurrencyRateItem
{
    public string Currency { get; set; } = "BRL";
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public int DecimalDigits { get; set; } = 2;
    public decimal RateToBase { get; set; } = 1m;
    public DateTime? UpdatedAt { get; set; }
}

public sealed class AttachmentItem
{
    public string Id { get; set; } = "";
    public string File { get; set; } = "";
    /// <summary>Categoria só no cadastro: o arquivo continua na pasta da viagem, sem subpastas.</summary>
    public string? Category { get; set; }
}

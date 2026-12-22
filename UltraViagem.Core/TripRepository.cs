using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UltraViagem.Core;

public sealed class TripRepository
{
    private const string ConfigFileName = "config.json";
    private const string TripFileName = "trip.json";
    private const int DefaultAttempts = 4;

    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public string RootPath { get; }

    public TripRepository(string rootPath)
    {
        RootPath = rootPath;
    }

    // Último conteúdo do config.json lido ou gravado com sucesso, usado quando o arquivo está ocupado.
    private string? _lastConfigJson;

    /// <summary>
    /// False quando a última leitura ou gravação do <c>config.json</c> falhou (arquivo ocupado pelo sincronizador do
    /// Drive ou por outra cópia do app, sem acesso ou com conteúdo inválido).
    /// </summary>
    public bool IsConfigAvailable { get; private set; } = true;

    /// <summary>
    /// Lê o <c>config.json</c>, criando-o se não existir. Não lança se o arquivo estiver ocupado: depois de algumas
    /// tentativas, devolve o último conteúdo conhecido (ou o padrão) e marca <see cref="IsConfigAvailable"/> como false.
    /// Para alterar, use <see cref="TryUpdateConfig"/>: o que vem daqui pode não ser o que está no arquivo.
    /// </summary>
    public AppConfig LoadOrCreateConfig()
    {
        if (TryReadConfig(out var config)) return config;
        return _lastConfigJson is null
            ? new AppConfig()
            : JsonSerializer.Deserialize<AppConfig>(_lastConfigJson, _jsonOptions) ?? new AppConfig();
    }

    /// <summary>
    /// Lê, altera e grava o <c>config.json</c>. Devolve false, sem lançar, se não conseguir ler ou gravar. Sem uma
    /// leitura válida não grava nada: gravar o padrão por cima apagaria os favoritos e as viagens recentes.
    /// </summary>
    public bool TryUpdateConfig(Action<AppConfig> change)
    {
        if (!TryReadConfig(out var config)) return false;
        change(config);
        return TryWriteConfig(config);
    }

    private bool TryReadConfig(out AppConfig config)
    {
        var path = Path.Combine(RootPath, ConfigFileName);
        var loaded = new AppConfig();
        var exists = true;
        IsConfigAvailable = TryFileAccess(path, () =>
        {
            exists = File.Exists(path);
            if (!exists) return;
            var json = File.ReadAllText(path);
            loaded = JsonSerializer.Deserialize<AppConfig>(json, _jsonOptions) ?? new AppConfig();
            _lastConfigJson = json;
        });
        config = loaded;
        return IsConfigAvailable && (exists || TryWriteConfig(config));
    }

    private bool TryWriteConfig(AppConfig config)
    {
        var path = Path.Combine(RootPath, ConfigFileName);
        var json = JsonSerializer.Serialize(config, _jsonOptions);
        IsConfigAvailable = TryFileAccess(path, () =>
        {
            Directory.CreateDirectory(RootPath);
            File.WriteAllText(path, json);
            _lastConfigJson = json;
        });
        return IsConfigAvailable;
    }

    /// <summary>
    /// Executa um acesso a arquivo com novas tentativas curtas (o bloqueio do sincronizador costuma durar pouco).
    /// JSON inválido também é tentado de novo: pode ser uma leitura no meio da gravação de outro processo.
    /// </summary>
    private static bool TryFileAccess(string path, Action access, int attempts = DefaultAttempts)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                access();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                if (attempt == attempts)
                {
                    Debug.WriteLine($"[TripRepository] Sem acesso a '{path}' após {attempts} tentativas: {ex.Message}");
                    return false;
                }
                Thread.Sleep(100);
            }
        }
    }

    public IReadOnlyList<string> GetTripIds()
    {
        if (!Directory.Exists(RootPath))
        {
            return [];
        }

        return Directory
            .EnumerateDirectories(RootPath)
            .Where(directory => File.Exists(Path.Combine(directory, TripFileName)))
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Cast<string>()
            .OrderBy(name => name)
            .ToList();
    }

    /// <summary>
    /// Lê uma viagem. Devolve null, sem lançar, se não existir, for inválida ou continuar ocupada depois de
    /// <paramref name="attempts"/> tentativas (use 1 ao ler muitas viagens em sequência).
    /// </summary>
    public Trip? LoadTrip(string tripId, int attempts = DefaultAttempts)
    {
        var path = Path.Combine(RootPath, tripId, TripFileName);
        if (!File.Exists(path)) return null;

        Trip? trip = null;
        var loaded = TryFileAccess(path, () => trip = JsonSerializer.Deserialize<Trip>(File.ReadAllText(path), _jsonOptions), attempts);
        return loaded && trip is not null ? ValidateAndRepair(trip, path) : null;
    }

    /// <summary>
    /// Garante que o trip desserializado está em estado consistente.
    /// Corrige problemas silenciosamente em vez de propagar exceções.
    /// </summary>
    private static Trip ValidateAndRepair(Trip trip, string sourcePath)
    {
        // Garante que todas as coleções existem
        trip.ItineraryVersions ??= [];
        trip.Tasks                ??= [];
        trip.Links                ??= [];
        trip.Expenses             ??= [];
        trip.CurrencyRates        ??= [];
        trip.Attachments          ??= [];

        // Garante integridade interna de cada versão do itinerário
        foreach (var version in trip.ItineraryVersions)
        {
            version.Itinerary      ??= [];
            version.BankActivities ??= [];
            foreach (var day in version.Itinerary)
                day.Activities ??= [];
        }

        // Corrige ActiveVersionId se aponta para uma versão que não existe
        if (trip.ItineraryVersions.Count > 0 &&
            !trip.ItineraryVersions.Any(v => v.Id == trip.ActiveVersionId))
        {
            var fixed_id = trip.ItineraryVersions[0].Id;
            Debug.WriteLine($"[TripRepository] ActiveVersionId '{trip.ActiveVersionId}' não encontrado em '{sourcePath}' — corrigido para '{fixed_id}'.");
            trip.ActiveVersionId = fixed_id;
        }

        // Remove entradas sem identificador (corrupção parcial)
        var removedAttachments = trip.Attachments.RemoveAll(a => string.IsNullOrWhiteSpace(a.File) || string.IsNullOrWhiteSpace(a.Id));
        var removedTasks       = trip.Tasks.RemoveAll(t => string.IsNullOrWhiteSpace(t.Id));
        var removedExpenses    = trip.Expenses.RemoveAll(e => string.IsNullOrWhiteSpace(e.Id));

        if (removedAttachments + removedTasks + removedExpenses > 0)
            Debug.WriteLine($"[TripRepository] Removidos em '{sourcePath}': {removedAttachments} anexo(s), {removedTasks} tarefa(s), {removedExpenses} gasto(s) com dados inválidos.");

        return trip;
    }

    /// <summary>
    /// Grava a viagem. Devolve false, sem lançar, se o arquivo continuar ocupado ou inacessível: quem chama precisa
    /// guardar a viagem e tentar de novo, ou a edição se perde.
    /// </summary>
    public bool TrySaveTrip(Trip trip, string folderPath, int attempts = DefaultAttempts)
    {
        var path = Path.Combine(folderPath, TripFileName);
        var json = JsonSerializer.Serialize(trip, _jsonOptions);
        return TryFileAccess(path, () =>
        {
            Directory.CreateDirectory(folderPath);
            File.WriteAllText(path, json);
        }, attempts);
    }

    public void CopyTripFolder(string sourceFolderPath, string destFolderName)
    {
        var sourceDir = sourceFolderPath;
        var destDir = Path.Combine(RootPath, destFolderName);
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite: true);
        }
    }
}

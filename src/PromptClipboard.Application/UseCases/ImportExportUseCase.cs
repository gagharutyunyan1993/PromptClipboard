namespace PromptClipboard.Application.UseCases;

using PromptClipboard.Domain.Entities;
using PromptClipboard.Domain.Interfaces;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class ImportExportUseCase
{
    // Prompts in any language stay readable in the file
    private static readonly ExportJsonContext Json = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });

    private readonly IPromptRepository _repository;

    public ImportExportUseCase(IPromptRepository repository)
    {
        _repository = repository;
    }

    public async Task<string> ExportAsync(CancellationToken ct = default)
    {
        var prompts = await _repository.GetAllAsync(ct);
        var export = new ExportData
        {
            SchemaVersion = "1.0",
            ExportedAt = DateTime.UtcNow,
            Prompts = prompts.Select(p => new ExportPrompt
            {
                Title = p.Title,
                Body = p.Body,
                Tags = p.GetTags(),
                Folder = p.Folder,
                IsPinned = p.IsPinned,
                Lang = p.Lang,
                ModelHint = p.ModelHint
            }).ToList()
        };

        return JsonSerializer.Serialize(export, Json.ExportData);
    }

    /// <summary>
    /// Adds the prompts of an export. A prompt with the same title and text as an existing one is skipped,
    /// so importing a file twice changes nothing. Throws <see cref="JsonException"/> if it is not an export.
    /// </summary>
    public async Task<ImportResult> ImportAsync(string json, CancellationToken ct = default)
    {
        var data = JsonSerializer.Deserialize(json, Json.ExportData)
            ?? throw new JsonException("The file is empty");

        var known = (await _repository.GetAllAsync(ct)).Select(p => (p.Title, p.Body)).ToHashSet();
        var imported = 0;
        foreach (var ep in data.Prompts)
        {
            if (!known.Add((ep.Title, ep.Body))) continue;

            var prompt = new Prompt
            {
                Title = ep.Title,
                Body = ep.Body,
                Folder = ep.Folder,
                IsPinned = ep.IsPinned,
                Lang = ep.Lang,
                ModelHint = ep.ModelHint
            };
            prompt.SetTags(ep.Tags);
            await _repository.CreateAsync(prompt, ct);
            imported++;
        }

        return new ImportResult(imported, data.Prompts.Count - imported);
    }
}

public sealed record ImportResult(int Imported, int Skipped);

public sealed class ExportData
{
    public string SchemaVersion { get; set; } = "1.0";
    public DateTime ExportedAt { get; set; }
    [JsonRequired]
    public List<ExportPrompt> Prompts { get; set; } = [];
}

public sealed class ExportPrompt
{
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = [];
    public string Folder { get; set; } = string.Empty;
    public bool IsPinned { get; set; }
    public string Lang { get; set; } = string.Empty;
    public string ModelHint { get; set; } = string.Empty;
}

[JsonSerializable(typeof(ExportData))]
internal partial class ExportJsonContext : JsonSerializerContext;

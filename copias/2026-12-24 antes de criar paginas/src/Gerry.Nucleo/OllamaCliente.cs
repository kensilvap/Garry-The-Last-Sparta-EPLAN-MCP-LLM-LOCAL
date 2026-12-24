using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gerry.Contratos;

namespace Gerry.Nucleo;

public sealed record MensagemIA(string Role, string Content, [property: JsonPropertyName("tool_calls")] List<ChamadaIA>? ToolCalls = null);
public sealed record ChamadaIA(FuncaoIA Function);
public sealed record FuncaoIA(string Name, JsonElement Arguments);
public sealed record FerramentaIA(string Nome, string Descricao, JsonElement Parametros);

public sealed class IaIndisponivelException(string mensagem, Exception? causa = null) : Exception(mensagem, causa);

public interface IModeloLocal
{
    Task<MensagemIA> ConversarAsync(IEnumerable<MensagemIA> mensagens, IReadOnlyList<FerramentaIA> ferramentas, CancellationToken ct = default);
    /// <summary>Nulo quando está tudo certo; senão, o que fazer.</summary>
    Task<string?> ConferirAsync(CancellationToken ct = default);
}

/// <summary>Fala só com o Ollama deste computador; nenhum dado do projeto sai da máquina.</summary>
public sealed class OllamaCliente(HttpClient http, string modelo = OllamaCliente.ModeloPadrao) : IModeloLocal
{
    public const string ModeloPadrao = "qwen3:4b-instruct";
    public const string EnderecoPadrao = "http://127.0.0.1:11434/";

    private sealed record Retorno(MensagemIA? Message, string? Error);
    private sealed record Lista(List<Item>? Models);
    private sealed record Item(string Name);

    public static OllamaCliente Local() => new(new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new(EnderecoPadrao), Timeout = TimeSpan.FromMinutes(3) });

    public async Task<MensagemIA> ConversarAsync(IEnumerable<MensagemIA> mensagens, IReadOnlyList<FerramentaIA> ferramentas, CancellationToken ct = default)
    {
        var corpo = new
        {
            model = modelo, stream = false, messages = mensagens, keep_alive = "30m",
            options = new { temperature = 0, num_ctx = 4096, num_predict = 500 },
            tools = ferramentas.Count == 0 ? null : ferramentas.Select(f => new { type = "function", function = new { name = f.Nome, description = f.Descricao, parameters = f.Parametros } }),
        };
        try
        {
            using var r = await http.PostAsJsonAsync("api/chat", corpo, JsonGerry.Opcoes, ct);
            var dados = await r.Content.ReadFromJsonAsync<Retorno>(JsonGerry.Opcoes, ct);
            if (!r.IsSuccessStatusCode || dados?.Message is null) throw new IaIndisponivelException("A inteligência local não conseguiu responder. " + dados?.Error);
            return dados.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new IaIndisponivelException("A inteligência local (Ollama) não respondeu. Confira se o Ollama está aberto. Os botões da tela continuam funcionando.", ex);
        }
    }

    public async Task<string?> ConferirAsync(CancellationToken ct = default)
    {
        try
        {
            var l = await http.GetFromJsonAsync<Lista>("api/tags", JsonGerry.Opcoes, ct);
            return l?.Models?.Any(m => m.Name == modelo) == true ? null : $"O modelo {modelo} não está instalado no Ollama.";
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is TaskCanceledException && !ct.IsCancellationRequested) { return "O Ollama não está aberto."; }
    }
}

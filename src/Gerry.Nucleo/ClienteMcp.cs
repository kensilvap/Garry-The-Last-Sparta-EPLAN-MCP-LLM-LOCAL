using System.Text.Json;
using Gerry.Contratos;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Gerry.Nucleo;

public interface IConector : IAsyncDisposable
{
    Task<IReadOnlyList<FerramentaIA>> ListarAsync(CancellationToken ct = default);
    Task<Resposta<T>> ChamarAsync<T>(string ferramenta, IReadOnlyDictionary<string, object?>? argumentos = null, CancellationToken ct = default);
}

/// <summary>Cliente MCP por stdio. Abre o servidor quando precisa e o reabre se ele cair.</summary>
public sealed class ClienteMcp(string executavel, params string[] argumentos) : IConector
{
    /// <summary>Projeto exportado para consulta. Vai por variável de ambiente: como argumento, um caminho com espaços impede o servidor de abrir.</summary>
    public string? Arquivo { get; init; }

    private readonly SemaphoreSlim _trava = new(1, 1);
    private McpClient? _cliente;

    private async Task<McpClient> ObterAsync(CancellationToken ct)
    {
        await _trava.WaitAsync(ct);
        try
        {
            return _cliente ??= await McpClient.CreateAsync(
                new StdioClientTransport(new StdioClientTransportOptions { Name = "gerry", Command = executavel, Arguments = argumentos, WorkingDirectory = Path.GetDirectoryName(executavel),
                    EnvironmentVariables = new Dictionary<string, string?> { ["GERRY_ARQUIVO"] = Arquivo } }),
                cancellationToken: ct);
        }
        finally { _trava.Release(); }
    }

    public async Task<IReadOnlyList<FerramentaIA>> ListarAsync(CancellationToken ct = default) =>
        (await (await ObterAsync(ct)).ListToolsAsync(cancellationToken: ct)).Select(f => new FerramentaIA(f.Name, f.Description, f.JsonSchema)).ToList();

    public async Task<Resposta<T>> ChamarAsync<T>(string ferramenta, IReadOnlyDictionary<string, object?>? args = null, CancellationToken ct = default)
    {
        try
        {
            var r = await (await ObterAsync(ct)).CallToolAsync(ferramenta, args ?? new Dictionary<string, object?>(), cancellationToken: ct);
            var texto = string.Concat(r.Content.OfType<TextContentBlock>().Select(c => c.Text));
            return r.IsError == true ? new(StatusResposta.Erro, "O conector não conseguiu executar o pedido. " + texto)
                : JsonSerializer.Deserialize<Resposta<T>>(texto, JsonGerry.Opcoes) ?? new(StatusResposta.Erro, "O conector respondeu vazio.");
        }
        catch (Exception ex) when (ex is IOException or McpException or JsonException or InvalidOperationException or System.ComponentModel.Win32Exception or ObjectDisposedException)
        {
            // Não repete o pedido: se era uma correção, ela pode ter sido aplicada.
            await DescartarAsync();
            return new(StatusResposta.Erro, "O conector da Gerry parou. Ele será reaberto no próximo pedido. " + ex.Message);
        }
    }

    private async Task DescartarAsync()
    {
        var c = Interlocked.Exchange(ref _cliente, null);
        if (c is not null) try { await c.DisposeAsync(); } catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
    }

    public async ValueTask DisposeAsync() { await DescartarAsync(); _trava.Dispose(); }
}

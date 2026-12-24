using Gerry.Contratos;

namespace Gerry.Eplan;

/// <summary>Única porta de entrada para o EPLAN. Tudo acima dela funciona igual com dados simulados.</summary>
public interface IEplanGateway : IDisposable
{
    Task<EstadoConexao> ObterEstadoAsync(CancellationToken ct = default);
    /// <param name="pagina">Nome completo da página, ou nulo para o projeto inteiro.</param>
    Task<ProjetoLido> LerAsync(Leitura partes, string? pagina = null, CancellationToken ct = default);
    Task<ResultadoCorrecao> CorrigirAsync(Correcao correcao, CancellationToken ct = default);
}

public sealed class EplanIndisponivelException(EstadoConexao estado) : Exception(estado.Mensagem)
{
    public EstadoConexao Estado { get; } = estado;
}

using Gerry.Contratos;

namespace Gerry.Eplan;

/// <summary>Única porta de entrada para o EPLAN. Tudo acima dela funciona igual com dados simulados.</summary>
public interface IEplanGateway : IDisposable
{
    Task<EstadoConexao> ObterEstadoAsync(CancellationToken ct = default);
    /// <param name="pagina">Nome completo da página, ou nulo para o projeto inteiro.</param>
    Task<ProjetoLido> LerAsync(Leitura partes, string? pagina = null, CancellationToken ct = default);
    Task<ResultadoCorrecao> CorrigirAsync(Correcao correcao, CancellationToken ct = default);
    /// <summary>Faz todas ou nenhuma, com um único passo para desfazer.</summary>
    Task<ResultadoCorrecao> CorrigirLoteAsync(IReadOnlyList<Correcao> correcoes, CancellationToken ct = default);
    /// <summary>Materiais da base do EPLAN que contêm alguma das pistas (só letras maiúsculas e números).</summary>
    Task<(List<Material> Materiais, List<string> Falhas)> MateriaisAsync(IReadOnlyList<string> pistas, CancellationToken ct = default);
    /// <summary>Lugares que contêm o texto, sem diferenciar maiúsculas.</summary>
    Task<(List<CampoTexto> Campos, List<string> Falhas)> TextosAsync(string procurar, IReadOnlyCollection<OndeTrocar> onde, CancellationToken ct = default);
}

public sealed class EplanIndisponivelException(EstadoConexao estado) : Exception(estado.Mensagem)
{
    public EstadoConexao Estado { get; } = estado;
}

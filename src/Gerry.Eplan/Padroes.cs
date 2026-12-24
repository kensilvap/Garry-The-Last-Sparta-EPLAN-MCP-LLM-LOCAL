using System.Text.Json;
using Gerry.Contratos;

namespace Gerry.Eplan;

/// <summary>Limites das regras, lidos de Conhecimento/padroes.json.</summary>
public sealed record Padroes
{
    public List<string> CategoriasSemDescricao { get; init; } = [];
    public List<string> CategoriasSemPeca { get; init; } = [];
    public List<int> TiposDePaginaDesenhados { get; init; } = [1, 2, 3, 7, 8, 34, 38, 43];
    public int MinimoParaPadrao { get; init; } = 3;
    public double MaioriaParaPadrao { get; init; } = 0.7;
    public int MinimoParaResumir { get; init; } = 6;
    public int MaximoPorPagina { get; init; } = 10;
    public double ToleranciaFolhaMm { get; init; } = 5;
    public double LinhaMinimaMm { get; init; } = 0.1;
    public double LinhaCurtaMm { get; init; } = 2;
    public double DistanciaIsoladaMm { get; init; } = 5;
    public List<string> TextosProvisorios { get; init; } = [];

    public static Padroes Carregar(string? arquivo = null)
    {
        arquivo ??= Path.Combine(AppContext.BaseDirectory, "Conhecimento", "padroes.json");
        return JsonSerializer.Deserialize<Padroes>(File.ReadAllText(arquivo), JsonGerry.Opcoes)
               ?? throw new InvalidDataException("O arquivo de padrões está vazio: " + arquivo);
    }
}

using System.Xml.Linq;

namespace Gerry.Paginas;

public enum TipoColuna { Saida, Reserva, ServicoAuxiliar, Fonte, Outra }

/// <summary>Linha de alimentação que atravessa a folha, como L+ ou F.</summary>
/// <param name="Saida">A mesma linha seguindo para a próxima página, à direita.</param>
public sealed record Barra(string Nome, double Y, XElement Entrada, XElement? Saida, XElement? Rotulo, double DistanciaDoRotulo);

/// <summary>Um disjuntor e tudo o que está ligado e escrito na coluna dele.</summary>
public sealed record Coluna(double X, double Largura, XElement Disjuntor, List<XElement> Pecas, TipoColuna Tipo)
{
    public List<XElement> Titulos => Pecas.Where(Pxf.Texto).Where(t => Pxf.Posicao(t)!.Value.Y > Pxf.Posicao(Disjuntor)!.Value.Y + 40)
        .OrderByDescending(t => Pxf.Posicao(t)!.Value.Y).ToList();
    public XElement? SaidaComNome => Pecas.FirstOrDefault(Pxf.Interrupcao);
    public List<XElement> Bornes => Pecas.Where(Pxf.Borne).OrderBy(b => Pxf.Posicao(b)!.Value.X).ToList();
    public int Tomadas => Pecas.Count(p => p.Name == "O17" && Pxf.Categoria(p) == "106");
}

/// <summary>Página de distribuição lida como: barras de alimentação + colunas de disjuntor + desenho fixo.</summary>
public sealed class PaginaEmColunas
{
    internal const double Folga = 8.5; // o que está até aqui à esquerda do disjuntor pertence a ele
    private const double Perto = 0.6;

    public required XElement Pagina { get; init; }
    public required List<Barra> Barras { get; init; }
    public required List<Coluna> Colunas { get; init; }
    public required List<XElement> Fixas { get; init; }
    public double Altura => Pxf.Posicao(Colunas[0].Disjuntor)!.Value.Y;
    public bool Continua => Barras.Any(b => b.Saida is not null);
    /// <summary>Distância mais comum entre dois disjuntores vizinhos.</summary>
    public double Passo { get; init; }

    public static PaginaEmColunas? Ler(XElement pagina)
    {
        var pecas = pagina.Elements().Where(Pxf.Peca).Where(e => e.Name != "O26" || e.Descendants().Any(d => Pxf.Peca(d) && d.Name != "O26")).ToList();
        var pos = pecas.Select(e => (e, p: Pxf.Posicao(e))).Where(x => x.p is not null).ToDictionary(x => x.e, x => x.p!.Value);
        var disjuntores = pos.Where(x => Pxf.Disjuntor(x.Key)).GroupBy(x => Math.Round(x.Value.Y)).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key)
            .FirstOrDefault()?.OrderBy(x => x.Value.X).ToList();
        if (disjuntores is null) return null;
        var altura = disjuntores[0].Value.Y;

        var interrupcoes = pos.Where(x => Pxf.Interrupcao(x.Key) && x.Value.Y > altura).ToList();
        var primeira = disjuntores[0].Value.X - Folga;
        var barras = new List<Barra>(); var usadas = new HashSet<XElement>();
        foreach (var (e, p) in interrupcoes.Where(x => x.Value.X < primeira).OrderByDescending(x => x.Value.Y))
        {
            var saida = interrupcoes.Where(x => x.Value.X > disjuntores[^1].Value.X && Math.Abs(x.Value.Y - p.Y) < Perto && Pxf.Nome(x.Key) == Pxf.Nome(e)).Select(x => x.Key).FirstOrDefault();
            var ultimo = pos.Where(x => Pxf.No(x.Key) && Math.Abs(x.Value.Y - p.Y) < Perto).Select(x => x.Value.X).DefaultIfEmpty(p.X).Max();
            var rotulo = pos.Where(x => Pxf.Texto(x.Key) && Math.Abs(x.Value.Y - p.Y) < Perto && x.Value.X > primeira).OrderByDescending(x => x.Value.X).Select(x => x.Key).FirstOrDefault();
            var ancora = saida is null ? ultimo : pos[saida].X;
            barras.Add(new(Pxf.Nome(e), p.Y, e, saida, rotulo, rotulo is null ? 0 : pos[rotulo].X - ancora));
            foreach (var u in new[] { e, saida, rotulo }) if (u is not null) usadas.Add(u);
        }
        if (barras.Count == 0) return null;

        var x = disjuntores.Select(d => d.Value.X).ToList();
        var vaos = x.Zip(x.Skip(1), (a, b) => Math.Round(b - a, 1)).ToList();
        var passo = vaos.Count > 0 ? vaos.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key : 0;
        var fim = barras.Where(b => b.Saida is not null).Select(b => pos[b.Saida!].X - 1).DefaultIfEmpty(double.MaxValue).Min();
        var colunas = new List<Coluna>();
        for (var i = 0; i < x.Count; i++)
        {
            var (de, ate) = (x[i] - Folga, i + 1 < x.Count ? x[i + 1] - Folga : fim);
            // Linhas de título atravessam a folha: não pertencem a coluna nenhuma.
            var dela = pos.Where(p => !usadas.Contains(p.Key) && p.Value.X >= de && p.Value.X < ate && p.Key.Name != "O53" && !Comprida(p.Key)).Select(p => p.Key).ToList();
            foreach (var d in dela) usadas.Add(d);
            var largura = i + 1 < x.Count ? x[i + 1] - x[i] : Math.Max(passo, dela.Max(d => pos[d].X) - x[i] + Folga);
            colunas.Add(new(x[i], largura, disjuntores[i].Key, dela, Classificar(dela)));
        }
        return new() { Pagina = pagina, Barras = barras, Colunas = colunas, Fixas = pos.Keys.Where(p => !usadas.Contains(p)).ToList(), Passo = passo };
    }

    private static bool Comprida(XElement e) => e.Name == "O31" && Pxf.Ponto(Pxf.A(e, "A531")) is { } a && Pxf.Ponto(Pxf.A(e, "A532")) is { } b && Math.Abs(a.X - b.X) > 150;

    private static TipoColuna Classificar(List<XElement> pecas)
    {
        var categorias = pecas.Where(p => p.Name == "O17").Select(Pxf.Categoria).ToHashSet();
        if (categorias.Contains("106") || categorias.Contains("1001")) return TipoColuna.ServicoAuxiliar;
        if (categorias.Contains("1303")) return TipoColuna.Fonte;
        if (pecas.Any(Pxf.Interrupcao)) return TipoColuna.Saida;
        return categorias.Contains("100") ? TipoColuna.Reserva : TipoColuna.Outra;
    }
}

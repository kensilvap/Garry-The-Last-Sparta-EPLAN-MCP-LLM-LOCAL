using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Gerry.Paginas;

/// <summary>Uma coluna pedida. Os nomes já vêm decididos: aqui só se desenha.</summary>
/// <param name="Titulos">Linhas escritas acima do disjuntor, de cima para baixo.</param>
/// <param name="Saida">Nome da saída, como "L3+". Só para colunas de saída.</param>
/// <param name="Material">Nulo mantém o do exemplo.</param>
public sealed record ColunaPedida(TipoColuna Tipo, string[] Titulos, string Disjuntor, string? Saida = null, string? Material = null, string? Corrente = null, int Tomadas = 0);

public sealed record PaginaMontada(XElement Pagina, List<string> Avisos);

public sealed class ModeloInsuficienteException(string mensagem) : Exception(mensagem);

/// <summary>Monta uma página de distribuição nova com as colunas pedidas, copiando o desenho das páginas de exemplo.</summary>
public sealed partial class MontadorDeDistribuicao(Modelo principal, IEnumerable<Modelo>? irmas = null)
{
    private static readonly string[] Ordem = ["O31", "O32", "O34", "O30", "O53", "O42", "O26", "O17", "O59", "O70", "O93"];
    private readonly PaginaEmColunas _base = PaginaEmColunas.Ler(principal.Pagina) ?? throw new ModeloInsuficienteException("A página de exemplo não é de distribuição.");
    private readonly List<PaginaEmColunas> _irmas = (irmas ?? []).Where(m => m.Id != principal.Id).Select(m => PaginaEmColunas.Ler(m.Pagina)).OfType<PaginaEmColunas>().ToList();

    /// <param name="continua">Verdadeiro quando a alimentação segue para outra página.</param>
    /// <param name="passo">Distância entre disjuntores; nulo usa a do exemplo.</param>
    public PaginaMontada Montar(IReadOnlyList<ColunaPedida> pedidas, bool continua, int primeiroBorne = 1, double? passo = null)
    {
        if (pedidas.Count == 0) throw new ArgumentException("Peça ao menos uma coluna.");
        var avisos = new List<string>(); var numerador = new Numerador([_base.Pagina, .. _irmas.Select(i => i.Pagina)]);
        var pagina = new XElement(_base.Pagina.Name, _base.Pagina.Attributes(), _base.Pagina.Elements().Where(e => !Pxf.Peca(e)));
        // Fixas e colunas são copiadas juntas para a definição de cabo continuar ligada aos fios de cada coluna.
        var fixas = _base.Fixas.Concat(_base.Barras.SelectMany(b => new[] { b.Entrada, b.Rotulo, b.Saida }).OfType<XElement>()).ToList();
        var cabos = fixas.Where(f => f.Name == "O17" && Pxf.Categoria(f) == "400").ToList();
        var copias = numerador.Copiar(fixas); var de = fixas.Zip(copias).ToDictionary(p => p.First, p => p.Second);
        var pecas = new List<XElement>(copias);

        var x = _base.Colunas[0].X; var borne = primeiroBorne; var reservas = 0; var ultimaX = x;
        foreach (var c in pedidas)
        {
            var (exemplo, dona) = Exemplo(c, reservas == 0);
            var novas = numerador.Copiar(exemplo.Pecas);
            foreach (var n in novas) Pxf.Mover(n, x - exemplo.X, _base.Altura - dona.Altura);
            if (dona != _base) Religar(novas, dona, cabos, de);
            var limite = _base.Barras.Min(b => b.Saida is null ? 400 : Pxf.Posicao(b.Saida)!.Value.X);
            ultimaX = novas.Where(n => Pxf.Posicao(n) is not null).Max(n => Pxf.Posicao(n)!.Value.X);
            if (ultimaX > limite) throw new ModeloInsuficienteException($"As colunas pedidas não cabem na folha: a de {c.Disjuntor} passaria do limite.");
            var coluna = new Coluna(x, exemplo.Largura, novas[exemplo.Pecas.IndexOf(exemplo.Disjuntor)], novas, exemplo.Tipo);
            Preencher(coluna, c, avisos, numerador);
            if (coluna.Tipo == TipoColuna.Reserva) { reservas++; foreach (var b in coluna.Bornes) b.Element("P11")!.SetAttributeValue("P20030", borne++); }
            pecas.AddRange(novas);
            x += coluna.Tipo is TipoColuna.Saida or TipoColuna.Reserva or TipoColuna.Outra ? passo ?? (_base.Passo > 0 ? _base.Passo : exemplo.Largura) : exemplo.Largura;
        }
        foreach (var b in _base.Barras) Terminar(b, pecas, de, continua, numerador);
        AjustarCabos(pecas, cabos.Select(c => (c, de[c])));

        pagina.Add(pecas.OrderBy(p => Array.IndexOf(Ordem, p.Name.LocalName)));
        return new(pagina, avisos);
    }

    /// <summary>Acha uma coluna do tipo pedido na própria página de exemplo ou em outra da mesma família.</summary>
    private (Coluna, PaginaEmColunas) Exemplo(ColunaPedida c, bool primeira)
    {
        bool Serve(Coluna k) => k.Tipo == c.Tipo && (c.Tipo != TipoColuna.ServicoAuxiliar || c.Tomadas == 0 || k.Tomadas == c.Tomadas);
        foreach (var p in _irmas.Prepend(_base))
        {
            var boas = p.Colunas.Where(Serve).ToList();
            if (boas.Count == 0) continue;
            // O primeiro borne da régua leva as peças de fechamento; os demais, não.
            if (c.Tipo == TipoColuna.Reserva) return ((primeira ? boas[0] : boas.Skip(1).FirstOrDefault() ?? boas[0]), p);
            return (boas.OrderByDescending(k => k.Titulos.Count == c.Titulos.Length).ThenBy(k => Math.Abs(k.Titulos.Count - c.Titulos.Length)).First(), p);
        }
        throw new ModeloInsuficienteException($"Ainda não tenho um exemplo de {NomeDoTipo(c.Tipo)} nesta família de projeto.");
    }

    public static string NomeDoTipo(TipoColuna t) => t switch
    {
        TipoColuna.Saida => "disjuntor com saída", TipoColuna.Reserva => "disjuntor reserva com bornes", TipoColuna.ServicoAuxiliar => "serviço auxiliar", TipoColuna.Fonte => "fonte", _ => "coluna",
    };

    /// <summary>Coluna trazida de outra página: os fios dela passam a pertencer ao cabo equivalente desta.</summary>
    private static void Religar(List<XElement> novas, PaginaEmColunas dona, List<XElement> cabos, Dictionary<XElement, XElement> de)
    {
        foreach (var p in novas.Where(p => p.Name == "O59"))
        {
            var cabo = dona.Fixas.FirstOrDefault(f => Pxf.A(f, "A1") == Pxf.A(p, "R1031"));
            var igual = cabo is null ? null : cabos.FirstOrDefault(c => Pxf.Fio(c) == Pxf.Fio(cabo) && Vertical(c) == Vertical(cabo)) ?? cabos.FirstOrDefault(c => Vertical(c) == Vertical(cabo));
            if (igual is not null) { p.SetAttributeValue("R1031", Pxf.A(de[igual], "A1")); if (Pxf.Posicao(igual) is { } a && Pxf.Posicao(p) is { } b && !Vertical(igual)) Pxf.Mover(p, 0, a.Y - b.Y); }
        }
    }

    private static void Preencher(Coluna c, ColunaPedida p, List<string> avisos, Numerador numerador)
    {
        Nomear(c.Disjuntor, p.Disjuntor);
        if (p.Material is { } m && m != Pxf.Material(c.Disjuntor)) TrocarMaterial(c.Disjuntor, m, p.Corrente, p.Disjuntor, avisos);
        if (p.Saida is { } s && c.SaidaComNome is { } i) Nomear(i, s);
        var titulos = c.Titulos;
        for (var n = 0; n < p.Titulos.Length; n++)
        {
            if (n >= titulos.Count)
            {
                if (titulos.Count == 0) { avisos.Add($"O exemplo não tem lugar para o título de {p.Disjuntor}."); break; }
                var passo = titulos.Count > 1 ? Pxf.Posicao(titulos[^2])!.Value.Y - Pxf.Posicao(titulos[^1])!.Value.Y : 4;
                var extra = numerador.Copiar([titulos[^1]])[0];
                Pxf.Mover(extra, 0, -passo); c.Pecas.Add(extra); titulos.Add(extra);
            }
            titulos[n].SetAttributeValue("A511", $"??_??@{p.Titulos[n]};");
        }
        foreach (var sobra in titulos.Skip(p.Titulos.Length)) c.Pecas.Remove(sobra);
    }

    /// <summary>Muda letra e número sem mexer no local, que o EPLAN completa pela página.</summary>
    internal static void Nomear(XElement e, string nome)
    {
        var m = PartesDoNome().Match(nome);
        foreach (var n in new[] { e.Element("P144"), e.Element("P150") }.OfType<XElement>())
        {
            var separado = n.Attribute("P20014") is not null || Pxf.A(e, "A145").Contains("20014");
            n.Attribute("P20018")?.Remove(); n.Attribute("P20012")?.Remove();
            if (separado && m.Success) { n.SetAttributeValue("P20013", m.Groups[1].Value); n.SetAttributeValue("P20014", m.Groups[2].Value + m.Groups[3].Value); }
            else { n.SetAttributeValue("P20013", nome); n.Attribute("P20014")?.Remove(); }
        }
    }
    [GeneratedRegex(@"^(\D*)(\d+)(.*)$")] private static partial Regex PartesDoNome();

    internal static void TrocarMaterial(XElement e, string material, string? corrente, string nome, List<string> avisos)
    {
        var p = e.Element("P11")!;
        foreach (var a in p.Attributes().Where(a => Regex.IsMatch(a.Name.LocalName, @"^P20(100|101|102|920)_\d+$")).ToList()) a.Remove();
        var n = 1;
        foreach (var c in material.Split("; ", StringSplitOptions.RemoveEmptyEntries))
        { p.SetAttributeValue("P20100_" + n, c); p.SetAttributeValue("P20101_" + n, "1"); p.SetAttributeValue("P20102_" + n, "1"); n++; }
        p.Attribute("P20057")?.Remove();
        if (corrente is not null) p.SetAttributeValue("P20027", corrente);
        else { p.Attribute("P20027")?.Remove(); avisos.Add($"Não sei a corrente do material {material}. Preencha em {nome}."); }
    }

    /// <summary>A última derivação da linha vira canto quando ela termina na página; se continua, a saída vai na ponta direita.</summary>
    private void Terminar(Barra b, List<XElement> pecas, Dictionary<XElement, XElement> de, bool continua, Numerador numerador)
    {
        var entrada = de[b.Entrada]; var rotulo = b.Rotulo is null ? null : de[b.Rotulo]; var saida = b.Saida is null ? null : de[b.Saida];
        var nos = pecas.Where(p => Pxf.No(p) && Math.Abs(Pxf.Posicao(p)!.Value.Y - b.Y) < 0.6).OrderBy(p => Pxf.Posicao(p)!.Value.X).ToList();
        foreach (var n in nos) { n.SetAttributeValue("A1262", "64"); n.SetAttributeValue("A1263", "0"); }
        if (continua)
        {
            const double ponta = 368.1;
            if (saida is null)
            {
                saida = numerador.Copiar([b.Entrada])[0]; Pxf.Mover(saida, ponta - Pxf.Posicao(saida)!.Value.X, 0);
                var outra = _irmas.Prepend(_base).SelectMany(i => i.Barras).FirstOrDefault(o => o.Saida is not null);
                if (outra is not null) { saida.SetAttributeValue("A1262", Pxf.A(outra.Saida, "A1262")); saida.SetAttributeValue("A1263", Pxf.A(outra.Saida, "A1263")); saida.SetAttributeValue("A792", Pxf.A(outra.Saida, "A792")); }
                pecas.Add(saida);
            }
            Levar(rotulo, Pxf.Posicao(saida)!.Value.X + (b.Saida is null ? -2 : b.DistanciaDoRotulo));
            return;
        }
        if (saida is not null) pecas.Remove(saida);
        if (nos.Count == 0)
        {
            // Ninguém usa esta linha aqui e ela não segue adiante.
            pecas.Remove(entrada); if (rotulo is not null) pecas.Remove(rotulo);
            pecas.RemoveAll(p => p.Name.LocalName is "O59" or "O93" && Pxf.Posicao(p) is { } q && Math.Abs(q.Y - b.Y) < 0.6 && q.X < _base.Colunas[0].X - PaginaEmColunas.Folga);
            return;
        }
        nos[^1].SetAttributeValue("A1262", "70"); nos[^1].SetAttributeValue("A1263", "3");
        Levar(rotulo, Pxf.Posicao(nos[^1])!.Value.X + (b.Saida is null ? b.DistanciaDoRotulo : b.Rotulo is not null && Pxf.Conteudo(b.Rotulo).StartsWith('0') ? -3 : -6));

        static void Levar(XElement? t, double x) { if (t is not null) Pxf.Mover(t, x - Pxf.Posicao(t)!.Value.X, 0); }
    }

    private static bool Vertical(XElement cabo) => cabo.Elements("S31x5").Select(s => Pxf.Ponto(Pxf.A(s, "A532"))).FirstOrDefault() is { } f && Math.Abs(f.Y) > Math.Abs(f.X);

    /// <summary>O traço do cabo termina um pouco depois do último fio.</summary>
    private static void AjustarCabos(List<XElement> pecas, IEnumerable<(XElement Antigo, XElement Novo)> cabos)
    {
        foreach (var (antigo, novo) in cabos)
        {
            var id = Pxf.A(novo, "A1"); var fios = pecas.Where(p => p.Name == "O59" && Pxf.A(p, "R1031") == id).Select(p => Pxf.Posicao(p)!.Value.X).ToList();
            if (fios.Count == 0) { pecas.Remove(novo); continue; }
            if (Vertical(antigo) || antigo.Element("S31x5") is not { } traco || Pxf.Ponto(Pxf.A(traco, "A532")) is not { } fim) continue;
            var x0 = Pxf.Posicao(antigo)!.Value.X;
            var antes = antigo.Parent!.Elements("O59").Where(p => Pxf.A(p, "R1031") == Pxf.A(antigo, "A1")).Select(p => Pxf.Posicao(p)!.Value.X).DefaultIfEmpty(x0 + fim.X).Max();
            var tamanho = Pxf.Txt(Math.Round(fios.Max() - x0 + (x0 + fim.X - antes), 3)) + "/0";
            novo.Element("S31x5")!.SetAttributeValue("A532", tamanho); novo.SetAttributeValue("A191", tamanho);
        }
    }
}

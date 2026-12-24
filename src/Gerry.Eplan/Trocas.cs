using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Gerry.Contratos;

namespace Gerry.Eplan;

/// <summary>Acha materiais pelo jeito que a pessoa escreve: "5sl6 110" encontra "SIE.5SL6110-7".</summary>
public static class BuscaDeMaterial
{
    public enum Certeza { Nenhuma, Parecido, Descricao, Contem, Exato }

    private static readonly Regex Genericos = new(@"^(todos?|todas?|os?|as?|d[oae]s?|de|um|uma|disjuntor(es)?|contator(es)?|rel[ée]s?|bornes?|fus[íi]ve(l|is)|fontes?|material|materiais|pe[çc]as?|c[óo]digos?|artigos?|itens|item|dispositivos?|componentes?|modelos?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Só letras e números, sem acento e em maiúsculas.</summary>
    public static string Normal(string s)
    {
        var b = new StringBuilder();
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(char.ToUpperInvariant(c));
        return b.ToString();
    }

    /// <summary>Tira "todos os disjuntores" e deixa o código. Se só houver palavras comuns, devolve o texto original.</summary>
    public static string Limpar(string s)
    {
        var p = s.Trim().Trim('"', '\'', '“', '”').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var util = p.Where(x => !Genericos.IsMatch(x)).ToArray();
        return string.Join(' ', util.Length > 0 ? util : p);
    }

    /// <summary>O pedaço usado para filtrar a base do EPLAN: a primeira palavra com pelo menos 3 letras ou números.</summary>
    public static string Pista(string pedido) =>
        pedido.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Normal).FirstOrDefault(x => x.Length >= 3) ?? Normal(pedido);

    public static (Certeza Certeza, List<Material> Achados) Procurar(IReadOnlyCollection<Material> materiais, string pedido)
    {
        var igual = materiais.Where(m => m.Codigo.Equals(pedido.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        if (igual.Count > 0) return (Certeza.Exato, igual);
        var n = Normal(pedido);
        if (n.Length < 3) return (Certeza.Nenhuma, []);
        // Nome igual em Tipo ou Pedido vem junto de quem só contém: "5SL6110" vale para as versões -6 e -7.
        var contem = materiais.Where(m => new[] { m.Codigo, m.Tipo, m.Pedido }.Any(c => Normal(c).Contains(n))).ToList();
        if (contem.Count > 0) return (Certeza.Contem, contem);
        var palavras = pedido.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Normal).Where(x => x.Length > 0).ToList();
        string Tudo(Material m) => string.Join(' ', new[] { m.Codigo, m.Tipo, m.Pedido, m.Fabricante, m.Descricao }.Select(Normal));
        var descricao = materiais.Where(m => { var t = Tudo(m); return palavras.All(t.Contains); }).ToList();
        if (descricao.Count > 0) return (Certeza.Descricao, descricao);
        var pista = Pista(pedido);
        var parecido = pista.Length < 3 ? [] : materiais.Where(m => Tudo(m).Contains(pista)).ToList();
        return parecido.Count > 0 ? (Certeza.Parecido, parecido) : (Certeza.Nenhuma, []);
    }
}

/// <summary>Troca um texto dentro de um valor do EPLAN, sem estragar as marcas de idioma ("pt_BR@…;en_US@…;").</summary>
public static class TrocaDeTexto
{
    private static readonly Regex Marca = new(@"(^|;)([a-z?#]{2}_[A-Z?#]{2}@)", RegexOptions.CultureInvariant);

    /// <summary>Nulo quando o texto não aparece inteiro: "SW-01" não mexe em "SW-011".</summary>
    public static string? Trocar(string valor, string de, string para)
    {
        var busca = new Regex(@"(?<![\p{L}\d])" + Regex.Escape(de) + @"(?![\p{L}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var saida = new StringBuilder(); var inicio = 0; var trocou = false;
        void Trecho(int fim) => saida.Append(busca.Replace(valor[inicio..fim], _ => { trocou = true; return para; }));
        foreach (Match m in Marca.Matches(valor)) { Trecho(m.Index); saida.Append(m.Value); inicio = m.Index + m.Length; }
        Trecho(valor.Length);
        return trocou ? saida.ToString() : null;
    }

    /// <summary>O novo texto não pode criar uma marca de idioma falsa.</summary>
    public static bool Aceito(string para) => para.Length <= 250 && !para.Any(char.IsControl) && !para.Contains('@') && !para.Contains(';');
}

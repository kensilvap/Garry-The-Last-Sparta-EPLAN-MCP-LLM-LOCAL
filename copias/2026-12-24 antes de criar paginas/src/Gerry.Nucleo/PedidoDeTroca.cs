using System.Text.RegularExpressions;
using Gerry.Contratos;

namespace Gerry.Nucleo;

/// <summary>Confere o que o modelo entendeu de "troque X por Y" com o que a pessoa realmente escreveu.</summary>
public static class PedidoDeTroca
{
    private const RegexOptions Op = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Verbo = new(@"\b(tro[cq]\w*|substitu\w*|mud[ae]\w*|alter[ae]\w*|renome\w*|atualiz[ae]\w*|coloc\w*|coloqu\w*|p[õo]e|bot[ae])\b", Op);
    private static readonly Regex Ordem = new(@"\b(?:tro[cq]\w*|substitu\w*|mud\w*|alter\w*|renome\w*|atualiz\w*)\s+(?<de>.+?)\s+(?:por|pelo|pela|pelos|pelas|para|pro|pra)\s+(?<para>.+)$", Op);

    public const string NaoEntendi = "Não entendi o que trocar. Escreva, por exemplo: \"troque todos os disjuntores 5SL6110 por MDW-C10\" ou \"troque nas propriedades do projeto DES-01 por DES-02\".";

    public static bool EhPedido(string texto) => Verbo.IsMatch(texto);

    /// <summary>Nulo quando algum dos dois valores não foi escrito pela pessoa.</summary>
    public static (string De, string Para)? Conferir(string? de, string? para, string texto)
    {
        if (de is null || para is null || Original(de, texto) is not { } a || Original(para, texto) is not { } b || Igual(a) == Igual(b) && a == b) return null;
        (de, para) = (a, b);
        // O modelo às vezes inverte os dois. "Troque A por B" não deixa dúvida de quem sai.
        var m = Ordem.Match(texto[(texto.LastIndexOf('\n') + 1)..]);
        return m.Success && Original(para, m.Groups["de"].Value) is not null && Original(de, m.Groups["de"].Value) is null && Original(de, m.Groups["para"].Value) is not null ? (para, de) : (de, para);
    }

    /// <summary>Onde trocar vem das palavras da pessoa, não do modelo. Nulo = projeto inteiro.</summary>
    public static string[]? Onde(string texto, string de, string para)
    {
        var t = texto[(texto.LastIndexOf('\n') + 1)..].Replace(de, " ", StringComparison.OrdinalIgnoreCase).Replace(para, " ", StringComparison.OrdinalIgnoreCase);
        var onde = new List<OndeTrocar>();
        if (Regex.IsMatch(t, @"\b(propriedades?|dados|campos?|capa)\b", Op) && !Regex.IsMatch(t, @"\b(propriedades?|campos?)\s+d[ae]s?\s+(p[áa]g|folha)", Op)) onde.Add(OndeTrocar.PropriedadesProjeto);
        if (Regex.IsMatch(t, @"\b(p[áa]g\w*|folhas?)\b", Op)) onde.Add(OndeTrocar.Paginas);
        var descricao = Regex.IsMatch(t, @"\bdescri\w+", Op);
        if (Regex.IsMatch(t, @"\b(dispositivos?|componentes?|equipamentos?)\b", Op) || descricao && onde.Count == 0) onde.Add(OndeTrocar.Dispositivos);
        if (descricao && onde is [OndeTrocar.Dispositivos] && !Regex.IsMatch(t, @"\b(dispositivos?|componentes?|equipamentos?)\b", Op)) onde.Insert(0, OndeTrocar.Paginas);
        if (Regex.IsMatch(t, @"\b(textos?\s+(do|dos|no|nos)\s+desenhos?|textos?\s+livres?|desenhos?)\b", Op)) onde.Add(OndeTrocar.TextosDesenho);
        return onde.Count == 0 ? null : onde.Select(o => o.ToString()).ToArray();
    }

    /// <summary>O valor com as letras e os sinais que a pessoa usou: é isso que será gravado no projeto.</summary>
    private static string? Original(string valor, string texto)
    {
        valor = valor.Trim().Trim('"', '\'', '“', '”');
        if (Igual(valor).Length == 0) return null;
        const string antes = @"(?<![\p{L}\d])", depois = @"(?![\p{L}\d])", solto = @"[^\p{L}\d\n]*";
        var m = Regex.Match(texto, antes + Regex.Escape(valor) + depois, Op | RegexOptions.RightToLeft);
        if (!m.Success) m = Regex.Match(texto, antes + string.Join(solto, Igual(valor).Select(c => Regex.Escape(c.ToString()))) + depois, Op | RegexOptions.RightToLeft);
        return m.Success ? m.Value : null;
    }
    private static string Igual(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToUpperInvariant();
}

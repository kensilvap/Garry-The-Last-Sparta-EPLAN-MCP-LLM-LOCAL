using System.Text.RegularExpressions;
using Gerry.Contratos;

namespace Gerry.Eplan;

/// <summary>Transforma "10", "página 10" ou "=A1+Q1/10" em uma página do projeto. Nunca escolhe entre empates.</summary>
public static partial class LocalizadorDePagina
{
    [GeneratedRegex(@"^\s*(p[áa]g(ina)?|folha|fl)\.?\s*(n[ºo°.]*\s*)?(?=[\d=+/])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Prefixo();

    public static List<Pagina> Localizar(IEnumerable<Pagina> paginas, string pedido)
    {
        var lista = paginas.ToList();
        var texto = Prefixo().Replace(pedido ?? "", "").Trim();
        if (texto.Length == 0) return [];

        var exata = lista.Where(p => Igual(p.Nome, texto)).ToList();
        if (exata.Count > 0) return exata;

        var numero = lista.Where(p => Normalizar(p.Numero) == Normalizar(texto)).ToList();
        if (numero.Count > 0) return numero;

        // Trecho da estrutura ("+Q1/10") só vale no fim do nome: "/1" não pode achar "/10".
        if (texto.IndexOfAny(['=', '+', '/', '&']) >= 0)
            return lista.Where(p => p.Nome.EndsWith(texto, StringComparison.OrdinalIgnoreCase)).ToList();

        // Um número que não existe não pode virar busca por descrição.
        return texto.Any(char.IsLetter) && !char.IsDigit(texto[0])
            ? lista.Where(p => p.Descricao.Contains(texto, StringComparison.OrdinalIgnoreCase)).ToList()
            : [];
    }

    private static bool Igual(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>"010" = "10"; "10.a" = "10a".</summary>
    private static string Normalizar(string n)
    {
        n = n.Trim().ToUpperInvariant();
        var sub = Regex.Match(n, @"^0*(\d+)\.?([A-Z]\w*)?$");
        return sub.Success ? sub.Groups[1].Value + sub.Groups[2].Value : n;
    }
}

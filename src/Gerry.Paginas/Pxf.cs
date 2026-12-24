using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Gerry.Paginas;

/// <summary>Leitura e movimento das peças de desenho no formato de troca do EPLAN (.epj, .ema).</summary>
public static partial class Pxf
{
    public static string A(XElement? e, string nome) => (string?)e?.Attribute(nome) ?? "";
    public static double? Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    public static string Txt(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    public static (double X, double Y)? Ponto(string s) =>
        s.Split('/') is [var a, var b, ..] && Num(a) is { } x && Num(b) is { } y && Math.Abs(x) < 1e6 && Math.Abs(y) < 1e6 ? (x, y) : null;

    public static bool Peca(XElement e) => e.Name.LocalName is ['O', >= '0' and <= '9', ..];

    /// <summary>Onde a peça está na folha. Nulo para grupos vazios e dados da página.</summary>
    public static (double X, double Y)? Posicao(XElement e)
    {
        if (e.Element("S40x1201") is { } s && Ponto(A(s, "A762")) is { } p) return p;
        foreach (var n in (string[])["A501", "A531", "A555", "A621"])
            if (A(e, n) is { Length: > 0 } v && Ponto(v.Split(';')[0]) is { } q) return q;
        return e.Elements().Where(Peca).Select(Posicao).FirstOrDefault(x => x is not null);
    }

    /// <summary>Move a peça e o que ela contém. Recusa tipos que não sabe mover, em vez de deixar algo para trás.</summary>
    public static void Mover(XElement e, double dx, double dy)
    {
        if (dx == 0 && dy == 0) return;
        void Somar(XElement x, string atributo)
        {
            if (A(x, atributo) is not { Length: > 0 } v) return;
            x.SetAttributeValue(atributo, string.Join(';', v.Split(';').Select(p =>
            {
                var c = p.Split('/');
                if (c.Length < 2 || Num(c[0]) is not { } px || Num(c[1]) is not { } py) return p;
                (c[0], c[1]) = (Txt(px + dx), Txt(py + dy));
                return string.Join('/', c);
            })));
        }
        if (e.Element("S40x1201") is { } s) Somar(s, "A762");
        switch (e.Name.LocalName)
        {
            // Texto preso a outro (A502) tem posição relativa; ele acompanha sozinho.
            case "O30" or "O53": if (A(e, "A502").Length == 0) Somar(e, "A501"); break;
            case "O31": Somar(e, "A531"); Somar(e, "A532"); break;
            case "O32": Somar(e, "A555"); break;
            case "O34": Somar(e, "A621"); break;
            case "O17" or "O26" or "O37" or "O42" or "O59" or "O70" or "O93": break;
            default: throw new NotSupportedException("Ainda não sei mover esta peça de desenho: " + e.Name.LocalName);
        }
        foreach (var f in e.Elements().Where(Peca)) Mover(f, dx, dy);
    }

    public static bool TemNumero(XElement e) => NumeroDeObjeto().IsMatch(A(e, "A1"));
    [GeneratedRegex(@"^\d+/\d+$")] private static partial Regex NumeroDeObjeto();

    /// <summary>"pt_BR@Texto;" → "Texto".</summary>
    public static string Idioma(string s)
    {
        var p = Idiomas().Matches(s);
        return p.Count == 0 ? s : (p.FirstOrDefault(m => m.Groups[1].Value == "pt_BR") ?? p.FirstOrDefault(m => m.Groups[1].Value == "??_??") ?? p[0]).Groups[2].Value;
    }
    [GeneratedRegex(@"(?:^|;)([a-z?#]{2}_[A-Z?#]{2})@(.*?)(?=;[a-z?#]{2}_[A-Z?#]{2}@|;?$)", RegexOptions.Singleline)] private static partial Regex Idiomas();

    // ------------------------------------------------------------- significado

    public static string Categoria(XElement e) => A(e, "A1381");
    public static bool Principal(XElement e) => A(e, "A182") == "1";
    public static bool Disjuntor(XElement e) => e.Name == "O17" && Principal(e) && Categoria(e) is "502" or "503" or "504" or "505" or "506";
    public static bool Interrupcao(XElement e) => e.Name == "O70";
    public static bool Texto(XElement e) => e.Name == "O30";
    public static bool Borne(XElement e) => e.Name == "O17" && Categoria(e) == "100";
    public static bool No(XElement e) => e.Name == "O42";

    /// <summary>Letra + número + final: "Q14", "L12+".</summary>
    public static string Nome(XElement e)
    {
        var n = e.Element("P150") ?? e.Element("P144");
        return A(n, "P20012") + A(n, "P20013") + A(n, "P20014") + A(n, "P20018");
    }

    public static string Material(XElement e) => string.Join("; ", Materiais(e));
    public static IEnumerable<string> Materiais(XElement e) =>
        e.Element("P11")?.Attributes().Where(a => a.Name.LocalName.StartsWith("P20100_") && a.Value.Length > 0).Select(a => a.Value) ?? [];

    public static string Conteudo(XElement e) => e.Name == "O30" ? Idioma(A(e, "A511")) : Idioma(A(e.Element("P11"), "P20011"));

    /// <summary>Cor e bitola desenhadas no fio.</summary>
    public static string Fio(XElement e) => A(e.Element("P11"), "P20040") + A(e.Element("P11"), "P31004");
}

/// <summary>Dá números novos às peças copiadas, mantendo as ligações entre elas.</summary>
public sealed class Numerador
{
    private long _ultimo;
    public Numerador(params XElement[] existentes) =>
        _ultimo = existentes.SelectMany(e => e.DescendantsAndSelf()).Select(e => Pxf.A(e, "A1").Split('/')).Where(p => p.Length == 2)
            .Select(p => long.TryParse(p[1], out var n) ? n : 0).DefaultIfEmpty().Max();

    public List<XElement> Copiar(IEnumerable<XElement> pecas)
    {
        var copias = pecas.Select(p => new XElement(p)).ToList();
        var novo = new Dictionary<string, string>();
        foreach (var e in copias.SelectMany(c => c.DescendantsAndSelf()).Where(Pxf.TemNumero))
        {
            var velho = Pxf.A(e, "A1");
            novo[velho] = velho.Split('/')[0] + "/" + ++_ultimo;
            e.SetAttributeValue("A1", novo[velho]);
        }
        foreach (var a in copias.SelectMany(c => c.DescendantsAndSelf()).SelectMany(e => e.Attributes()).Where(Liga))
        {
            var p = a.Value.Split('/');
            if (p.Length >= 2 && novo.TryGetValue(p[0] + "/" + p[1], out var n)) a.Value = p.Length == 2 ? n : n + "/" + string.Join('/', p.Skip(2));
        }
        return copias;
    }

    /// <summary>Atributos que apontam para outra peça.</summary>
    public static bool Liga(XAttribute a) => a.Name.LocalName is ['R', ..] or "A502" or "A683";
}

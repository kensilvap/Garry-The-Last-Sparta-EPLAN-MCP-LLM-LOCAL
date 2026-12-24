using System.Xml.Linq;

namespace Gerry.Paginas;

/// <summary>Compara duas páginas peça por peça: tipo, lugar, nome, material, texto e fio.</summary>
public static class Comparador
{
    public sealed record Resultado(int Total, int Iguais, List<string> Faltam, List<string> Sobram) { public double Semelhanca => Total == 0 ? 0 : (double)Iguais / Total; }

    public static Resultado Comparar(XElement feita, XElement real)
    {
        var (a, b) = (Pecas(feita), Pecas(real)); var iguais = 0; var faltam = new List<string>();
        foreach (var p in b) if (a.Remove(p)) iguais++; else faltam.Add(p);
        return new(b.Count + a.Count, iguais, faltam, a);
    }

    private static List<string> Pecas(XElement pagina) => pagina.Descendants().Where(e => Pxf.Peca(e) && e.Name.LocalName is not ("O26" or "O37" or "O4")).Select(Descrever).ToList();

    private static string Descrever(XElement e)
    {
        var p = Pxf.Posicao(e) ?? (0, 0);
        // A categoria 4/1/1 do O59 é igual em todas; o que importa nela é o lugar.
        return $"{e.Name.LocalName} {Pxf.A(e, "A1262")}/{Pxf.A(e, "A1263")} {Pxf.Categoria(e)} @{Math.Round(p.X)}/{Math.Round(p.Y)} {Pxf.Nome(e)}{(Pxf.A(e.Element("P11"), "P20030") is { Length: > 0 } b ? ":" + b : "")} [{Pxf.Material(e)}] \"{(e.Name == "O30" ? Pxf.Conteudo(e).Trim() : "")}\" {Pxf.Fio(e)} {Pxf.A(e.Element("P11"), "P20027")}{(e.Name == "O31" ? Pxf.A(e, "A532") : "")}{(Pxf.Categoria(e) == "400" ? Pxf.A(e.Element("S31x5"), "A532") : "")}".Trim();
    }
}

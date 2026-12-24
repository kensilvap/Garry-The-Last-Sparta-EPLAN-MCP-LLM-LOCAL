using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Gerry.Paginas;

/// <summary>Uma página pronta que serve de exemplo. O desenho fica como o EPLAN guardou.</summary>
public sealed record Modelo
{
    public required string Projeto { get; init; }
    public required string Numero { get; init; }
    public required string Titulo { get; init; }
    public string Quadro { get; init; } = "";
    /// <summary>Começo do nome do projeto; páginas da mesma família seguem o mesmo padrão.</summary>
    public string Familia => Projeto.Split('-')[0];
    public required XElement Pagina { get; init; }
    /// <summary>Bibliotecas de símbolos, camadas usadas e regras de nome.</summary>
    public required XElement Apoio { get; init; }
    /// <summary>Quantas páginas dos projetos são praticamente iguais a esta.</summary>
    public int Vezes { get; init; } = 1;

    public string Id => $"{Projeto}_{Numero}";

    public void Gravar(string arquivo)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        new XElement("GerryModelo", new XAttribute("Projeto", Projeto), new XAttribute("Numero", Numero), new XAttribute("Titulo", Titulo),
            new XAttribute("Quadro", Quadro), new XAttribute("Vezes", Vezes), Apoio, Pagina).Save(arquivo, SaveOptions.DisableFormatting);
    }

    public static Modelo Abrir(string arquivo)
    {
        var r = XElement.Load(arquivo);
        return new()
        {
            Projeto = Pxf.A(r, "Projeto"), Numero = Pxf.A(r, "Numero"), Titulo = Pxf.A(r, "Titulo"), Quadro = Pxf.A(r, "Quadro"),
            Vezes = int.TryParse(Pxf.A(r, "Vezes"), out var v) ? v : 1, Apoio = r.Element("Apoio")!, Pagina = r.Element("O4")!,
        };
    }
}

/// <summary>Lê páginas de projetos exportados (.epj) e de macros (.ema, .emp). Nunca escreve neles.</summary>
public static class LeitorDeProjeto
{
    // Regras de nome e de estrutura. Os dados do cliente e de quem desenhou ficam de fora.
    private static bool Estrutural(string p) => int.TryParse(p[1..].Split('_')[0], out var n) && n is >= 10001 and <= 10005 or 10018 or 10019 or 10029 or >= 10050 and <= 10097 or >= 10400 and <= 10517;

    public static List<Modelo> Ler(string arquivo, bool soEsquemas = true)
    {
        var paginas = new List<XElement>(); var libs = new List<XElement>(); var camadas = new Dictionary<string, XElement>(); XElement raiz, projeto = new("O14");
        using (var r = XmlReader.Create(arquivo, new XmlReaderSettings { IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Ignore }))
        {
            if (r.MoveToContent() != XmlNodeType.Element || r.Name != "EplanPxfRoot") throw new InvalidDataException("O arquivo não é do EPLAN.");
            raiz = Casca(r); r.Read();
            while (!r.EOF)
            {
                if (r.NodeType != XmlNodeType.Element) { r.Read(); continue; }
                switch (r.Name)
                {
                    case "ESymLib": var l = (XElement)XNode.ReadFrom(r); if (libs.All(x => Pxf.A(x, "ID") != Pxf.A(l, "ID"))) libs.Add(l); break;
                    case "O76": var c = (XElement)XNode.ReadFrom(r); camadas.TryAdd(Pxf.A(c, "A1426"), c); break;
                    case "O4": paginas.Add((XElement)XNode.ReadFrom(r)); break;
                    case "O14": projeto = Casca(r); r.Read(); if (r.NodeType == XmlNodeType.Element && r.Name == "P11") projeto.Add(XNode.ReadFrom(r)); break;
                    case "MacroVariant": r.Read(); break;
                    default: r.Skip(); break;
                }
            }
        }
        foreach (var a in projeto.Element("P11")?.Attributes().Where(a => !Estrutural(a.Name.LocalName)).ToList() ?? []) a.Remove();
        projeto.SetAttributeValue("A133", "Gerry");
        var nome = Path.GetFileNameWithoutExtension(arquivo);
        return paginas.Where(p => !soEsquemas || Pxf.A(p, "A47") == "1").Select(p =>
        {
            var usadas = p.DescendantsAndSelf().Select(e => Pxf.A(e, "A411")).Where(x => x.Length > 0).ToHashSet();
            foreach (var n in (string[])["P11020", "P11021", "P11022", "P11024", "P11056", "P11067"]) p.Element("P11")?.Attribute(n)?.Remove();
            return new Modelo
            {
                Projeto = nome, Numero = Pxf.A(p.Element("P49"), "P11012"), Titulo = Pxf.Idioma(Pxf.A(p.Element("P11"), "P11011")), Quadro = Pxf.A(p.Element("P11"), "P11016"), Pagina = p,
                Apoio = new XElement("Apoio", new XElement("Raiz", raiz.Attributes()), libs, camadas.Where(c => usadas.Contains(c.Key)).Select(c => c.Value), projeto),
            };
        }).ToList();
    }

    private static XElement Casca(XmlReader r)
    {
        var e = new XElement(r.Name);
        if (r.MoveToFirstAttribute()) { do e.SetAttributeValue(r.Name, r.Value); while (r.MoveToNextAttribute()); r.MoveToElement(); }
        return e;
    }
}

/// <summary>Grava uma página como macro de janela, no mesmo formato que o EPLAN usa.</summary>
public static class EscritorDeMacro
{
    public static XElement Montar(XElement pagina, XElement apoio, string nome)
    {
        var r = apoio.Element("Raiz")!;
        XAttribute V(string n) => new(n, Pxf.A(r, n));
        var p = new XElement(pagina);
        Caixa(p);
        return new XElement("EplanPxfRoot",
            new XAttribute("Name", nome), new XAttribute("Type", "WindowMacro"), V("Version"), V("PxfVersion"), V("SchemaVersion"), new XAttribute("Source", ""), new XAttribute("SourceProject", ""),
            new XAttribute("Description", ""), new XAttribute("ConfigurationFlags", "0"), new XAttribute("NumMainObjects", "1"), new XAttribute("NumProjectSteps", "1"), new XAttribute("NumMDSteps", "0"),
            new XAttribute("Custompagescaleused", "true"), V("StreamSchema"),
            new XElement("EplPxfDir", new XElement("EplPxfDirEntry", new XAttribute("MacroFuncType", "1"), new XAttribute("VariantId", "0"))),
            new XElement("MacroVariant", new XAttribute("MacroFuncType", "1"), new XAttribute("VariantId", "0"), new XAttribute("ReferencePoint", "0/0/0"), V("Version"), V("PxfVersion"), V("SchemaVersion"),
                new XAttribute("Source", ""), new XAttribute("SourceProject", ""), new XAttribute("Description", ""), new XAttribute("ConfigurationFlags", "0"), new XAttribute("DocumentType", "1"), new XAttribute("Customgost", "0"),
                apoio.Elements("ESymLib").Select(e => new XElement(e)), apoio.Elements("O76").Select(e => new XElement(e)), apoio.Elements("O14").Select(e => new XElement(e)), p));
    }

    public static void Gravar(XElement macro, string arquivo)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        using var w = XmlWriter.Create(arquivo, new XmlWriterSettings { Indent = true, IndentChars = " ", Encoding = new UTF8Encoding(true) });
        new XDocument(new XDeclaration("1.0", "utf-8", null), macro).Save(w);
    }

    /// <summary>Toda macro gravada pelo EPLAN tem uma caixa que lista as peças dela.</summary>
    private static void Caixa(XElement pagina)
    {
        if (pagina.Elements("O37").Any()) return;
        var pecas = pagina.Elements().Where(e => Pxf.Peca(e) && Pxf.TemNumero(e)).ToList();
        var pontos = pecas.Select(Pxf.Posicao).OfType<(double X, double Y)>().ToList();
        if (pontos.Count == 0) return;
        var (x0, x1, y0, y1) = (pontos.Min(p => p.X), pontos.Max(p => p.X), pontos.Min(p => p.Y), pontos.Max(p => p.Y));
        var build = Pxf.A(pagina, "Build"); var id = "37/" + (pagina.DescendantsAndSelf().Select(e => Pxf.A(e, "A1").Split('/')).Where(p => p.Length == 2).Max(p => long.Parse(p[1])) + 1);
        XElement Com(string nome, string valores) => new(nome, valores.Split(' ').Select(v => v.Split('=')).Select(v => new XAttribute(v[0], v[1])));
        var (baixo, direita) = ("0/" + Pxf.Txt(y0 - y1), Pxf.Txt(x1 - x0) + "/0");
        var caixa = Com("O37", $"Build={build} A1={id} A3=1 A13=0 A14=0 A404=1 A405=64 A406=0 A407=0 A682=1 A683={Pxf.A(pecas[0], "A1")} A684=0 A685=0/0 A687=8 A688=2 A689=-1 A690=-1 A691=0 A693=1 A695=0 A699=00000000000000000000000000000000 A702=0 A792=0 A793=0 A794=0 A1261=0 A1262=44 A1263=0 A1631={baixo} A1632={direita}");
        caixa.Add(pecas.Select(e => new XElement("S109x692", new XAttribute("R1906", Pxf.A(e, "A1")), new XAttribute("A1907", "0"))));
        var lugar = Com("S40x1201", $"A762={Pxf.Txt(x0)}/{Pxf.Txt(y1)}"); lugar.Add(Com("S39x761", "A751=1 A752=0 A753=0 A754=1"));
        caixa.Add(lugar, Com("S89x5", $"Build={build} A3=0 A4=1 R7={id} A13=0 A14=0 A189=0 A404=9 A405=64 A406=0 A407=0 A411=308 A412=L A413=L A414=L A415=L A416=0 A417=-10 A1651={baixo} A1652={direita} A1653=0 A1654=0 A1655=0 A1656=0"));
        pagina.Add(caixa);
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Gerry.Contratos;

namespace Gerry.Eplan;

/// <summary>Projeto exportado pelo EPLAN em .epj. Só leitura: serve para analisar sem o EPLAN aberto.</summary>
public sealed class EplanArquivo(string arquivo) : IEplanGateway
{
    private ProjetoLido? _lido;
    private string _versao = "";

    public Task<EstadoConexao> ObterEstadoAsync(CancellationToken ct = default) => Task.Run(() =>
    {
        try
        {
            var p = Projeto();
            return new EstadoConexao(true, Situacoes.Conectado, "Lendo um arquivo exportado, só para consulta.", _versao + " (arquivo exportado)", null, p.Projeto, arquivo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or InvalidDataException)
        {
            return new EstadoConexao(false, Situacoes.Erro, "Não consegui ler o arquivo do projeto. " + ex.Message);
        }
    }, ct);

    public async Task<ProjetoLido> LerAsync(Leitura partes, string? pagina = null, CancellationToken ct = default)
    {
        var e = await ObterEstadoAsync(ct);
        if (!e.Conectado) throw new EplanIndisponivelException(e);
        var p = Projeto();
        return p with
        {
            Dispositivos = partes.HasFlag(Leitura.Dispositivos) ? p.Dispositivos.Where(d => pagina is null || d.Pagina == pagina).ToList() : [],
            Objetos = partes.HasFlag(Leitura.Objetos) ? p.Objetos.Where(o => pagina is null || o.Pagina == pagina).ToList() : [],
            Falhas = partes.HasFlag(Leitura.Avisos) ? ["Os avisos do EPLAN não vêm no arquivo exportado; só com o EPLAN aberto."] : [],
        };
    }

    private const string SoConsulta = "Este é um arquivo exportado, só para consulta. Para alterar, abra o projeto no EPLAN.";
    public Task<ResultadoCorrecao> CorrigirAsync(Correcao correcao, CancellationToken ct = default) => Task.FromResult(new ResultadoCorrecao(false, SoConsulta));
    public Task<ResultadoCorrecao> CorrigirLoteAsync(IReadOnlyList<Correcao> lote, CancellationToken ct = default) => Task.FromResult(new ResultadoCorrecao(false, SoConsulta));

    /// <summary>O arquivo só traz os materiais guardados no projeto, não a base inteira do EPLAN.</summary>
    public async Task<(List<Material>, List<string>)> MateriaisAsync(IReadOnlyList<string> pistas, CancellationToken ct = default)
    {
        await LerAsync(Leitura.Paginas, null, ct);
        return (_materiais.Where(m => pistas.Any(p => BuscaDeMaterial.Normal(m.Codigo + m.Tipo + m.Pedido + m.Descricao).Contains(p))).ToList(),
            ["no arquivo exportado só vejo os materiais guardados no projeto, não a base inteira do EPLAN."]);
    }

    public async Task<(List<CampoTexto>, List<string>)> TextosAsync(string procurar, IReadOnlyCollection<OndeTrocar> onde, CancellationToken ct = default)
    {
        var p = await LerAsync(Leitura.Tudo & ~Leitura.Avisos, null, ct);
        List<CampoTexto> todos =
        [
            .. _doProjeto,
            .. p.Paginas.Select(x => new CampoTexto(x.Id, OndeTrocar.Paginas, x.Nome, "", "11011", "Descrição da página", x.Descricao)),
            .. p.Dispositivos.Select(x => new CampoTexto(x.Id, OndeTrocar.Dispositivos, x.Identificacao, x.Pagina, "FUNC_TEXT", "Descrição", x.Descricao)),
            .. p.Objetos.Where(x => x.Tipo == "Text").Select(x => new CampoTexto(x.Id, OndeTrocar.TextosDesenho, "Texto", x.Pagina, "", "Texto", x.Texto)),
        ];
        return (todos.Where(c => onde.Contains(c.Onde) && c.Valor.Contains(procurar, StringComparison.OrdinalIgnoreCase)).ToList(), []);
    }

    private List<Material> _materiais = [];
    private List<CampoTexto> _doProjeto = [];

    /// <summary>Só os campos que a pessoa preenche; os demais são controlados pelo EPLAN.</summary>
    private static CampoTexto Propriedade(XAttribute a)
    {
        var partes = a.Name.LocalName[1..].Split('_'); var n = int.TryParse(partes[0], out var v) ? v : 0;
        var nome = n switch { 10013 => "Número do trabalho", 10901 => "Campo adicional " + partes.ElementAtOrDefault(1), > 40000 and < 40200 => $"Campo do cliente {n - 40000}", _ => $"Propriedade {n}" };
        return new("projeto", OndeTrocar.PropriedadesProjeto, "", "", string.Join(':', partes), nome, a.Value, n is not (10013 or 10901 or > 40000 and < 40200 or > 59000 and < 60000));
    }

    public void Dispose() { }

    private ProjetoLido Projeto()
    {
        lock (this) return _lido ??= Ler();
    }

    private ProjetoLido Ler()
    {
        var raiz = XDocument.Load(arquivo).Root!;
        if (raiz.Name != "EplanPxfRoot" || A(raiz, "Type") != "Project") throw new InvalidDataException("O arquivo não é um projeto exportado do EPLAN.");
        _versao = string.Join('.', A(raiz, "Version").Split('.').Take(2));

        _doProjeto = raiz.Element("O14")?.Element("P11")?.Attributes().Where(a => a.Name.LocalName[0] == 'P').Select(Propriedade).ToList() ?? [];
        _materiais = raiz.Descendants("O117").Select(o => (o, p: o.Element("P11"))).Where(x => A(x.o, "A2041").Length > 0)
            .Select(x => new Material(A(x.o, "A2041"), A(x.o, "A2042"), Idioma(A(x.p, "P22004")), A(x.p, "P22007"), A(x.p, "P22002"), A(x.p, "P22003"))).ToList();

        // Texto com altura "L" usa a altura da camada.
        var camadas = raiz.Descendants("O76").GroupBy(c => A(c, "A1426"))
            .ToDictionary(g => g.Key, g => (Nome: A(g.First(), "A1424"), Altura: Num(A(g.First().Element("S54x1432"), "A961"))));

        var paginas = new List<Pagina>(); var dispositivos = new List<Dispositivo>(); var objetos = new List<ObjetoGrafico>();
        foreach (var pg in raiz.Descendants("O4"))
        {
            var pr = pg.Element("P11"); var id = pg.Element("P49");
            var numero = A(id, "P11012"); var nome = Estrutura(id) is { Length: > 0 } e ? e + "/" + numero : numero;
            var quadro = A(pr, "P11016");
            var a3 = quadro.Contains("A3", StringComparison.OrdinalIgnoreCase);
            paginas.Add(new(A(pg, "A1"), nome, numero, Idioma(A(pr, "P11011")), "", (int)(Num(A(pg, "A47")) ?? 0), A(pr, "P11015"), quadro,
                Num(A(pr, "P11024")) is { } s ? DateTimeOffset.FromUnixTimeSeconds((long)s).LocalDateTime : null, a3 ? 420 : null, a3 ? 297 : null));
            foreach (var o in pg.Descendants())
                if (o.Name == "O17") Dispositivo(o, nome);
                else if (o.Name == "O31" && Ponto(A(o, "A531")) is { } i && Ponto(A(o, "A532")) is { } f)
                    objetos.Add(new(A(o, "A1"), "Line", nome, i.X, i.Y, f.X, f.Y, Camada: camadas.GetValueOrDefault(A(o, "A411")).Nome ?? ""));
                else if (o.Name == "O30" && Ponto(A(o, "A501")) is { } t)
                {
                    var camada = camadas.GetValueOrDefault(A(o, "A411"));
                    objetos.Add(new(A(o, "A1"), "Text", nome, t.X, t.Y, t.X, t.Y, Idioma(A(o, "A511")), Num(A(o.Element("S54x505"), "A961")) ?? camada.Altura, camada.Nome ?? ""));
                }
        }
        foreach (var o in raiz.Descendants("O17").Where(o => !o.Ancestors("O4").Any())) Dispositivo(o, "");
        return new() { Projeto = A(raiz, "Name"), Paginas = [.. paginas.OrderBy(p => p.Nome, StringComparer.OrdinalIgnoreCase)], Dispositivos = dispositivos, Objetos = objetos };

        void Dispositivo(XElement o, string pagina)
        {
            var id = o.Element("P150") ?? o.Element("P144"); var pr = o.Element("P11");
            var letra = A(id, "P20013") + A(id, "P20014");
            if (letra.Length == 0) return; // ligação ou cabo sem nome próprio
            var ponto = pagina.Length > 0 ? Ponto(A(o.Element("S40x1201"), "A762")) : null;
            var pecas = pr?.Attributes().Where(a => a.Name.LocalName.StartsWith("P20100_") && a.Value.Length > 0).Select(a => a.Value) ?? [];
            var principal = A(o, "A182") == "1";
            dispositivos.Add(new(A(o, "A1"), Estrutura(id) + "-" + A(id, "P20012") + letra + A(id, "P20018"), Idioma(A(pr, "P20011")), string.Join("; ", pecas), pagina,
                principal, pagina.Length > 0, principal, Categoria(A(o, "A1381")), $"{A(o, "A1381")}/{A(o, "A1382")}/{A(o, "A1383")}", ponto?.X, ponto?.Y));
        }
    }

    private static string Estrutura(XElement? id) =>
        (A(id, "P1100") is { Length: > 0 } f ? "=" + f : "") + (A(id, "P1200") is { Length: > 0 } l ? "+" + l : "");

    private static string Categoria(string n) => n switch
    {
        "100" => "Terminal", "200" => "Coil", "203" => "Contact", "300" => "PLCConnectionPoint", "301" => "PLCBox",
        "506" => "CircuitBreaker", "1302" => "DeviceConnectionPoint", "1303" => "DeviceBox", _ => n,
    };

    private static string A(XElement? e, string nome) => (string?)e?.Attribute(nome) ?? "";
    private static double? Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    private static (double X, double Y)? Ponto(string s) =>
        s.Split('/') is [var a, var b, ..] && Num(a) is { } x && Num(b) is { } y && Math.Abs(x) < 1e6 && Math.Abs(y) < 1e6 ? (x, y) : null;

    /// <summary>"pt_BR@Texto;en_US@Text;" → "Texto".</summary>
    public static string Idioma(string s)
    {
        var partes = Regex.Matches(s, @"(?:^|;)([a-z?#]{2}_[A-Z?#]{2})@(.*?)(?=;[a-z?#]{2}_[A-Z?#]{2}@|;?$)", RegexOptions.Singleline);
        if (partes.Count == 0) return s;
        return (partes.FirstOrDefault(m => m.Groups[1].Value == "pt_BR") ?? partes.FirstOrDefault(m => m.Groups[1].Value == "??_??") ?? partes[0]).Groups[2].Value;
    }
}

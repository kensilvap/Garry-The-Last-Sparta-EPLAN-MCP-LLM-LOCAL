using System.Text.Json;
using System.Text.RegularExpressions;
using Gerry.Contratos;

namespace Gerry.Nucleo;

public sealed record ChamadaValidada(string? Ferramenta, Dictionary<string, object?> Argumentos, string? Motivo)
{
    public bool Aceita => Ferramenta is not null;
}

/// <summary>
/// O modelo sugere; este código decide. Só passam consultas e trocas ainda não confirmadas, com parâmetros conhecidos
/// e páginas que a pessoa realmente citou.
/// </summary>
public static class ValidadorDeChamada
{
    /// <summary>Aplicar fica de fora: depende do clique da pessoa.</summary>
    public static readonly IReadOnlySet<string> Permitidas = new HashSet<string>
        { Ferramentas.Conectar, Ferramentas.ProjetoAtivo, Ferramentas.ListarPaginas, Ferramentas.DispositivosPagina, Ferramentas.Verificar, Ferramentas.TrocarMaterial, Ferramentas.TrocarTexto };

    public static ChamadaValidada Validar(FuncaoIA f, string textoDaPessoa)
    {
        static ChamadaValidada Nao(string m) => new(null, [], m);
        if (!Permitidas.Contains(f.Name)) return Nao("Não consigo fazer isso pela conversa. Posso listar páginas, mostrar dispositivos, procurar problemas e trocar materiais ou textos.");

        var json = f.Arguments;
        if (json.ValueKind == JsonValueKind.String) // alguns modelos mandam os parâmetros como texto
            try { json = JsonDocument.Parse(json.GetString()!).RootElement; } catch (JsonException) { return Nao("Não entendi o pedido. Pode escrever de outro jeito?"); }
        var recebidos = json.ValueKind == JsonValueKind.Object ? json.EnumerateObject().ToDictionary(p => p.Name, p => p.Value) : [];
        var args = new Dictionary<string, object?>();

        string? Texto(string nome) => recebidos.TryGetValue(nome, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString()!.Trim(), JsonValueKind.Number => v.GetRawText(), _ => null } is { Length: > 0 and <= 120 } s ? s : null
            : null;

        switch (f.Name)
        {
            case Ferramentas.ListarPaginas:
                if (Texto("filtro") is { } filtro && Citado(filtro, textoDaPessoa)) args["filtro"] = filtro;
                break;
            case Ferramentas.DispositivosPagina:
                if (Texto("pagina") is not { } pg || !Citado(pg, textoDaPessoa)) return Nao("De qual página? Escreva o número ou o nome, por exemplo: página 10.");
                args["pagina"] = pg;
                break;
            case Ferramentas.Verificar:
                if (recebidos.TryGetValue("tipos", out var t) && t.ValueKind == JsonValueKind.Array)
                {
                    var tipos = t.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                        .Select(x => Enum.TryParse<TipoProblema>(x.GetString(), true, out var v) && Enum.IsDefined(v) ? v : (TipoProblema?)null)
                        .OfType<TipoProblema>().Distinct().Select(x => x.ToString()).ToArray();
                    // Ninguém cita cinco tipos numa frase: lista longa é pedido geral que o modelo escreveu incompleto.
                    if (tipos.Length is > 0 and < 5) args["tipos"] = tipos;
                }
                // Página inventada aqui restringiria a busca sem a pessoa saber: melhor verificar tudo.
                if (Texto("pagina") is { } pv && Citado(pv, textoDaPessoa)) args["pagina"] = pv;
                // O modelo às vezes esquece a página citada; a pessoa receberia o projeto inteiro no lugar dela.
                else if (PaginasCitadas(textoDaPessoa) is [var unica]) args["pagina"] = unica;
                break;
            case Ferramentas.TrocarMaterial or Ferramentas.TrocarTexto:
                if (!PedidoDeTroca.EhPedido(textoDaPessoa) || PedidoDeTroca.Conferir(Texto("de"), Texto("para"), textoDaPessoa) is not var (de, para)) return Nao(PedidoDeTroca.NaoEntendi);
                (args["de"], args["para"]) = (de, para);
                if (f.Name == Ferramentas.TrocarTexto && PedidoDeTroca.Onde(textoDaPessoa, de, para) is { } onde) args["onde"] = onde;
                break;
        }
        return new(f.Name, args, null);
    }

    /// <summary>"10" é citado em "página 10", mas não em "100 bombas".</summary>
    private static bool Citado(string valor, string texto) =>
        Regex.IsMatch(texto, @"(?<![\p{L}\d])" + Regex.Escape(valor) + @"(?![\p{L}\d])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"na página 10?" → "10". Só a última linha: é a pergunta atual.</summary>
    private static string[] PaginasCitadas(string texto) =>
        Regex.Matches(texto[(texto.LastIndexOf('\n') + 1)..], @"\b(?:p[áa]g(?:ina)?|folha)s?\b\.?\s*(?:n[ºo°]\.?\s*)?([^\s,;?!]*\d[^\s,;?!]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Select(m => m.Groups[1].Value.TrimEnd('.', ')')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>O modelo pequeno às vezes escreve 'verificar_projeto {...}' como texto. Vale como pedido e passa pela mesma validação.</summary>
    public static FuncaoIA? PedidoEscrito(string? conteudo)
    {
        var nomes = string.Join('|', Permitidas);
        var m = Regex.Match(conteudo ?? "", @"^\W*(" + nomes + @")\W*$");
        if (!m.Success) m = Regex.Match(conteudo ?? "", @"\b(" + nomes + @")\W*?(\{[^{}]*\})");
        if (!m.Success) return null;
        try { return new(m.Groups[1].Value, JsonDocument.Parse(m.Groups[2].Success ? m.Groups[2].Value : "{}").RootElement); }
        catch (JsonException) { return null; }
    }
}

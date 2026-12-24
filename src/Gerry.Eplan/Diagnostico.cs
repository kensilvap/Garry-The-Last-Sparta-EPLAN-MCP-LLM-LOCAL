using System.Globalization;
using System.Text.RegularExpressions;
using Gerry.Contratos;

namespace Gerry.Eplan;

/// <summary>As regras que acham problemas. Só lê dados já coletados: não conversa com o EPLAN nem altera nada.</summary>
public sealed class Diagnostico(Padroes padroes)
{
    private sealed record Achado(TipoProblema Tipo, Gravidade Gravidade, string Pagina, string Alvo, string Descricao, string Sugestao, Correcao? Correcao = null);

    public static Leitura LeituraPara(IReadOnlyCollection<TipoProblema> tipos)
    {
        var l = Leitura.Paginas;
        foreach (var t in tipos)
            l |= t switch
            {
                TipoProblema.AvisoEplan => Leitura.Avisos,
                TipoProblema.FormularioDesatualizado => Leitura.Formularios,
                TipoProblema.LinhaOuTextoPerdido => Leitura.Objetos | Leitura.Dispositivos,
                TipoProblema.ForaDoPadrao => Leitura.Objetos | Leitura.Dispositivos,
                _ => Leitura.Dispositivos,
            };
        return l;
    }

    /// <param name="somentePagina">Filtra o resultado; a comparação continua usando o projeto inteiro.</param>
    public List<Problema> Verificar(ProjetoLido p, IReadOnlyCollection<TipoProblema> tipos, string? somentePagina = null)
    {
        IEnumerable<Achado> Regra(TipoProblema t) => t switch
        {
            TipoProblema.IdentificacaoRepetida => Repetidas(p),
            TipoProblema.SemPeca => SemPeca(p),
            TipoProblema.SemDescricao => SemDescricao(p),
            TipoProblema.AvisoEplan => Avisos(p),
            TipoProblema.FormularioDesatualizado => Formularios(p),
            TipoProblema.LinhaOuTextoPerdido => LinhasETextos(p),
            TipoProblema.ObjetoPerdido => Objetos(p),
            TipoProblema.ForaDoPadrao => ForaDoPadrao(p),
            _ => [],
        };

        return tipos.Distinct().SelectMany(Regra)
            .Where(a => somentePagina is null || a.Pagina == somentePagina)
            .OrderBy(a => a.Gravidade).ThenBy(a => a.Tipo).ThenBy(a => a.Pagina, StringComparer.OrdinalIgnoreCase)
            .Select((a, i) => new Problema("P" + (i + 1), a.Tipo, a.Gravidade, a.Pagina, a.Alvo, a.Descricao, a.Sugestao, a.Correcao))
            .ToList();
    }

    private static IEnumerable<Dispositivo> Principais(ProjetoLido p) =>
        p.Dispositivos.Where(d => d.Principal && d.Identificacao.Length > 0);

    private static bool Contem(IEnumerable<string> lista, string categoria) =>
        lista.Any(c => categoria.Contains(c, StringComparison.OrdinalIgnoreCase));

    // Bobina e contatos usam a mesma identificação de propósito. Só há repetição
    // quando dois itens PRINCIPAIS têm o mesmo nome.
    private static IEnumerable<Achado> Repetidas(ProjetoLido p)
    {
        var usados = p.Dispositivos.Select(d => d.Identificacao).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var g in Principais(p).GroupBy(d => d.Identificacao, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            var itens = g.OrderBy(d => d.Pagina, StringComparer.OrdinalIgnoreCase).ToList();
            var onde = string.Join(", ", itens.Select(d => Local(d.Pagina)).Distinct());
            foreach (var d in itens.Skip(1))
            {
                var novo = ProximoNome(d.Identificacao, usados);
                yield return new(TipoProblema.IdentificacaoRepetida, Gravidade.Alta, d.Pagina, d.Identificacao,
                    $"{itens.Count} dispositivos principais usam o nome {d.Identificacao} ({onde}).",
                    novo is null ? "Escolha outro nome para este dispositivo." : $"Renomear este para {novo}, o próximo nome livre.",
                    new(Operacoes.Renomear, d.Id, d.Identificacao, novo, novo is null,
                        "Se este dispositivo tiver contatos em outras páginas, eles continuam com o nome antigo. Confira antes de confirmar."));
            }
        }
    }

    private static string? ProximoNome(string nome, HashSet<string> usados)
    {
        var m = Regex.Match(nome, @"^(.*?)(\d+)$");
        if (!m.Success) return null;
        for (var n = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) + 1; n < 100000; n++)
        {
            var c = m.Groups[1].Value + n.ToString("D" + m.Groups[2].Length, CultureInfo.InvariantCulture);
            if (usados.Add(c)) return c;
        }
        return null;
    }

    private IEnumerable<Achado> SemPeca(ProjetoLido p)
    {
        var comPeca = Principais(p).Where(d => d.Peca.Length > 0).ToList();
        foreach (var d in Principais(p).Where(d => d.PodeTerPeca && d.Peca.Length == 0 && !Contem(padroes.CategoriasSemPeca, d.Categoria)))
        {
            var parecidos = comPeca.Where(o => o.Simbolo == d.Simbolo && o.Simbolo.Length > 0 && Letras(o.Identificacao) == Letras(d.Identificacao)).ToList();
            var peca = Maioria(parecidos.Select(o => o.Peca));
            yield return new(TipoProblema.SemPeca, Gravidade.Alta, d.Pagina, d.Identificacao,
                $"{d.Identificacao} não tem código de material e vai faltar na lista de compras.",
                peca is null ? "Informe o código do material." : $"Usar {peca}, como nos dispositivos parecidos deste projeto.",
                new(Operacoes.AdicionarPeca, d.Id, "", peca, peca is null, peca is null ? "" : "Confirme se o modelo é mesmo este."));
        }
    }

    private IEnumerable<Achado> SemDescricao(ProjetoLido p) =>
        Principais(p).Where(d => d.Colocado && d.Descricao.Trim().Length == 0 && !Contem(padroes.CategoriasSemDescricao, d.Categoria))
            .Select(d => new Achado(TipoProblema.SemDescricao, Gravidade.Media, d.Pagina, d.Identificacao,
                $"{d.Identificacao} não tem texto dizendo para que serve.", "Informe a descrição, por exemplo \"Bomba 1 ligada\".",
                new(Operacoes.DefinirDescricao, d.Id, "", null, true)));

    private static IEnumerable<Achado> Avisos(ProjetoLido p) =>
        p.Avisos.Where(a => !a.Resolvido).Select(a => new Achado(TipoProblema.AvisoEplan,
            a.Gravidade switch { "erro" => Gravidade.Alta, "aviso" => Gravidade.Media, _ => Gravidade.Baixa },
            a.Pagina, a.Objeto.Length > 0 ? a.Objeto : "Mensagem " + a.Numero, a.Texto,
            "Clique em Explicar para entender o aviso em linguagem simples."));

    private static IEnumerable<Achado> Formularios(ProjetoLido p)
    {
        var biblioteca = p.ArquivosPadrao.GroupBy(a => (a.Tipo, a.Nome.ToUpperInvariant()))
            .ToDictionary(g => g.Key, g => g.Max(a => a.AlteradoEm));
        foreach (var pg in p.Paginas)
            foreach (var (tipo, nome) in new[] { ("formulario", pg.Formulario), ("quadro", pg.Quadro) })
            {
                if (nome.Length == 0 || !p.ArquivosPadrao.Any(a => a.Tipo == tipo)) continue;
                var rotulo = tipo == "quadro" ? "quadro (folha)" : "formulário";
                if (!biblioteca.TryGetValue((tipo, nome.ToUpperInvariant()), out var data))
                    yield return new(TipoProblema.FormularioDesatualizado, Gravidade.Media, pg.Nome, nome,
                        $"O {rotulo} {nome} não existe mais na biblioteca da empresa.", "Escolha um modelo atual nas propriedades da página, no EPLAN.");
                else if (pg.AlteradaEm is { } alterada && data.Date > alterada.Date)
                    yield return new(TipoProblema.FormularioDesatualizado, Gravidade.Media, pg.Nome, nome,
                        $"O {rotulo} {nome} mudou na biblioteca em {data:dd/MM/yyyy}, depois da última alteração desta página ({alterada:dd/MM/yyyy}). Pode estar desatualizado.",
                        "Atualizar os modelos do projeto com os da biblioteca.",
                        new(Operacoes.AtualizarFormularios, "projeto", "modelos guardados no projeto", "modelos atuais da biblioteca", false,
                            "Atualiza TODOS os formulários, quadros e símbolos do projeto e pode não ter como desfazer. Faça uma cópia do projeto antes."));
            }
    }

    private bool Desenhada(Pagina pg) => padroes.TiposDePaginaDesenhados.Contains(pg.TipoNumero);

    private bool ForaDaFolha(Pagina pg, double x1, double y1, double x2, double y2)
    {
        if (pg.Largura is not { } l || pg.Altura is not { } a) return false;
        var t = padroes.ToleranciaFolhaMm;
        return Math.Max(x1, x2) < -t || Math.Min(x1, x2) > l + t || Math.Max(y1, y2) < -t || Math.Min(y1, y2) > a + t;
    }

    private IEnumerable<Achado> LinhasETextos(ProjetoLido p)
    {
        foreach (var pg in p.Paginas.Where(Desenhada))
        {
            var objetos = p.Objetos.Where(o => o.Pagina == pg.Nome).ToList();
            var pontos = p.Dispositivos.Where(d => d.Pagina == pg.Nome && d.X is not null && d.Y is not null).Select(d => (X: d.X!.Value, Y: d.Y!.Value)).ToList();
            var vistos = new HashSet<string>();
            foreach (var o in objetos.Where(o => o.Tipo is "Line" or "Text"))
            {
                var linha = o.Tipo == "Line";
                var comprimento = Math.Sqrt(Math.Pow(o.X2 - o.X1, 2) + Math.Pow(o.Y2 - o.Y1, 2));
                var chave = FormattableString.Invariant($"{o.Tipo}|{Ponta(o, true)}|{Ponta(o, false)}|{o.Texto}|{o.Camada}");
                var (motivo, gravidade) =
                    ForaDaFolha(pg, o.X1, o.Y1, o.X2, o.Y2) ? ("está fora da área da folha", Gravidade.Media)
                    : linha && comprimento < padroes.LinhaMinimaMm ? ("tem tamanho zero e não aparece no desenho", Gravidade.Baixa)
                    : !linha && o.Texto.Trim().Length == 0 ? ("está vazio", Gravidade.Baixa)
                    : !linha && padroes.TextosProvisorios.Contains(o.Texto.Trim(), StringComparer.OrdinalIgnoreCase) ? ("parece provisório", Gravidade.Media)
                    : !vistos.Add(chave) ? ("está repetido exatamente em cima de outro igual", Gravidade.Baixa)
                    : linha && comprimento < padroes.LinhaCurtaMm && Isolada(o, objetos, pontos) ? ("é muito curta e não encosta em nada", Gravidade.Baixa)
                    : (null, Gravidade.Baixa);
                if (motivo is null) continue;
                var alvo = linha ? "Linha" : o.Texto.Trim().Length == 0 ? "Texto vazio" : $"Texto \"{Curto(o.Texto)}\"";
                yield return new(TipoProblema.LinhaOuTextoPerdido, gravidade, pg.Nome, alvo,
                    FormattableString.Invariant($"{alvo} {motivo} (posição {o.X1:0.#} x {o.Y1:0.#} mm)."), "Remover do desenho.",
                    new(Operacoes.RemoverObjeto, o.Id, alvo, "removido", false));
            }
        }
    }

    private static string Ponta(ObjetoGrafico o, bool primeira)
    {
        var a = FormattableString.Invariant($"{o.X1:0.00};{o.Y1:0.00}");
        var b = FormattableString.Invariant($"{o.X2:0.00};{o.Y2:0.00}");
        return string.CompareOrdinal(a, b) <= 0 == primeira ? a : b;
    }

    private bool Isolada(ObjetoGrafico o, List<ObjetoGrafico> todos, List<(double X, double Y)> pontos)
    {
        var d = padroes.DistanciaIsoladaMm;
        double x1 = Math.Min(o.X1, o.X2) - d, x2 = Math.Max(o.X1, o.X2) + d, y1 = Math.Min(o.Y1, o.Y2) - d, y2 = Math.Max(o.Y1, o.Y2) + d;
        return !pontos.Any(q => q.X >= x1 && q.X <= x2 && q.Y >= y1 && q.Y <= y2)
            && !todos.Any(q => q.Id != o.Id && Math.Max(q.X1, q.X2) >= x1 && Math.Min(q.X1, q.X2) <= x2 && Math.Max(q.Y1, q.Y2) >= y1 && Math.Min(q.Y1, q.Y2) <= y2);
    }

    private IEnumerable<Achado> Objetos(ProjetoLido p)
    {
        var paginas = p.Paginas.ToDictionary(x => x.Nome, StringComparer.OrdinalIgnoreCase);
        var colocados = p.Dispositivos.Where(d => d.Colocado).Select(d => d.Identificacao).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var d in p.Dispositivos.Where(d => d.Identificacao.Length > 0))
        {
            // Principal sem desenho mas com outras partes desenhadas é um jeito normal de trabalhar.
            if (!d.Colocado && !colocados.Contains(d.Identificacao))
                yield return new(TipoProblema.ObjetoPerdido, Gravidade.Media, "", d.Identificacao,
                    $"{d.Identificacao} existe no projeto, mas não está desenhado em nenhuma página.",
                    "No navegador de dispositivos do EPLAN, coloque na página certa ou apague se não for mais usado.");
            else if (d.Colocado && d.X is { } x && d.Y is { } y && paginas.TryGetValue(d.Pagina, out var pg) && ForaDaFolha(pg, x, y, x, y))
                yield return new(TipoProblema.ObjetoPerdido, Gravidade.Media, d.Pagina, d.Identificacao,
                    FormattableString.Invariant($"{d.Identificacao} está fora da área da folha (posição {x:0.#} x {y:0.#} mm)."),
                    "Mova para dentro da folha no EPLAN.");
        }
    }

    private IEnumerable<Achado> ForaDoPadrao(ProjetoLido p)
    {
        foreach (var g in p.Paginas.GroupBy(x => x.TipoNumero))
        {
            if (Maioria(g.Select(x => x.Quadro)) is { Length: > 0 } quadro)
                foreach (var pg in g.Where(x => x.Quadro.Length > 0 && !Igual(x.Quadro, quadro)))
                    yield return new(TipoProblema.ForaDoPadrao, Gravidade.Media, pg.Nome, "Quadro da folha",
                        $"Usa o quadro {pg.Quadro}, mas as outras páginas deste tipo usam {quadro}.", $"Trocar para {quadro}.",
                        new(Operacoes.DefinirQuadro, pg.Id, pg.Quadro, quadro, false, "Confira se o desenho continua cabendo na folha."));

            var comDescricao = g.Count(x => x.Descricao.Trim().Length > 0);
            if (g.Count() >= padroes.MinimoParaPadrao && comDescricao >= g.Count() * padroes.MaioriaParaPadrao)
                foreach (var pg in g.Where(x => x.Descricao.Trim().Length == 0))
                    yield return new(TipoProblema.ForaDoPadrao, Gravidade.Baixa, pg.Nome, "Descrição da página",
                        "Página sem descrição, enquanto as outras deste tipo têm.", "Informe a descrição da página.",
                        new(Operacoes.DescricaoPagina, pg.Id, "", null, true));
        }

        // Altura quase igual à usual (2,4 em vez de 2,5) costuma ser engano; título grande não é.
        var desenhadas = p.Paginas.Where(Desenhada).Select(x => x.Nome).ToHashSet();
        var textos = p.Objetos.Where(o => o.Tipo == "Text" && o.AlturaTexto > 0 && desenhadas.Contains(o.Pagina)).ToList();
        if (double.TryParse(Maioria(textos.Select(o => o.AlturaTexto!.Value.ToString("0.00", CultureInfo.InvariantCulture))), CultureInfo.InvariantCulture, out var usual))
            foreach (var o in textos.Where(o => Math.Abs(o.AlturaTexto!.Value - usual) is > 0.02 and var dif && dif <= usual * 0.3))
                yield return new(TipoProblema.ForaDoPadrao, Gravidade.Baixa, o.Pagina, $"Texto \"{Curto(o.Texto)}\"",
                    $"Letra com {Mm(o.AlturaTexto!.Value)}; o usual no projeto é {Mm(usual)}.", $"Ajustar para {Mm(usual)}.",
                    new(Operacoes.AlturaTexto, o.Id, Num(o.AlturaTexto.Value), Num(usual), false));

        foreach (var g in Principais(p).Where(d => d.Peca.Length > 0).GroupBy(d => d.Peca, StringComparer.OrdinalIgnoreCase))
        {
            if (Maioria(g.Select(d => d.Simbolo)) is { Length: > 0 } simbolo)
                foreach (var d in g.Where(d => d.Simbolo.Length > 0 && !Igual(d.Simbolo, simbolo)))
                    yield return new(TipoProblema.ForaDoPadrao, Gravidade.Baixa, d.Pagina, d.Identificacao,
                        $"Desenhado com o símbolo {d.Simbolo}; os outros com o material {d.Peca} usam {simbolo}.", "Confira e troque o símbolo no EPLAN, se for engano.");
            if (Maioria(g.Select(d => Letras(d.Identificacao))) is { Length: > 0 } letras)
                foreach (var d in g.Where(d => Letras(d.Identificacao) is { Length: > 0 } l && !Igual(l, letras)))
                    yield return new(TipoProblema.ForaDoPadrao, Gravidade.Baixa, d.Pagina, d.Identificacao,
                        $"O nome usa a letra {Letras(d.Identificacao)}; os outros com o material {d.Peca} usam {letras}.", "Informe o nome correto para renomear.",
                        new(Operacoes.Renomear, d.Id, d.Identificacao, null, true, "Contatos em outras páginas continuam com o nome antigo. Confira antes de confirmar."));
        }
    }

    /// <summary>Valor usado pela grande maioria, ou nulo quando não há padrão claro.</summary>
    private string? Maioria(IEnumerable<string> valores)
    {
        var l = valores.Where(v => v.Length > 0).ToList();
        if (l.Count < padroes.MinimoParaPadrao) return null;
        var maior = l.GroupBy(v => v, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).First();
        return maior.Count() >= padroes.MinimoParaPadrao && maior.Count() >= l.Count * padroes.MaioriaParaPadrao ? maior.Key : null;
    }

    /// <summary>"=A1+Q1-KM12" → "KM".</summary>
    private static string Letras(string nome) => Regex.Match(nome, @"-([A-Za-z]+)[^-]*$").Groups[1].Value.ToUpperInvariant();
    private static bool Igual(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string Local(string pagina) => pagina.Length == 0 ? "sem página" : pagina;
    private static string Curto(string t) => t.Trim() is { Length: > 30 } l ? l[..30] + "…" : t.Trim();
    private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    private static string Mm(double v) => v.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR")) + " mm";
}

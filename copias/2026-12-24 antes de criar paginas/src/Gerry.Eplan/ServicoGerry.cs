using System.Collections.Concurrent;
using System.Globalization;
using Gerry.Contratos;

namespace Gerry.Eplan;

/// <summary>As operações da Gerry, iguais para o EPLAN real e o simulado.</summary>
public sealed class ServicoGerry(IEplanGateway eplan, Diagnostico diagnostico, TimeProvider? relogio = null)
{
    private static readonly TimeSpan Validade = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ValidadeDaTroca = TimeSpan.FromMinutes(30); // listas longas levam mais tempo para conferir
    public const int MaximoDeProblemas = 500;
    private const int MaximoDeEscolhas = 12;

    private readonly TimeProvider _relogio = relogio ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, (Correcao Correcao, DateTimeOffset Ate)> _propostas = new();
    private Dictionary<string, Problema> _ultimos = [];

    public async Task<Resposta<EstadoConexao>> EstadoAsync(CancellationToken ct = default)
    {
        var e = await eplan.ObterEstadoAsync(ct);
        return new(e.Conectado ? StatusResposta.Ok : StatusResposta.Indisponivel, e.Mensagem, e);
    }

    public Task<Resposta<List<Pagina>>> PaginasAsync(string? filtro, CancellationToken ct = default) => Proteger<List<Pagina>>(async () =>
    {
        var p = (await eplan.LerAsync(Leitura.Paginas, null, ct)).Paginas;
        if (!string.IsNullOrWhiteSpace(filtro))
            p = p.Where(x => (x.Nome + " " + x.Descricao + " " + x.Tipo).Contains(filtro.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        return new(StatusResposta.Ok, p.Count switch { 0 => "Nenhuma página encontrada.", 1 => "Encontrei 1 página.", _ => $"Encontrei {p.Count} páginas." }, p);
    });

    public Task<Resposta<List<Dispositivo>>> DispositivosAsync(string pagina, CancellationToken ct = default) => Proteger<List<Dispositivo>>(async () =>
    {
        var (alvo, falha) = await AcharPaginaAsync<List<Dispositivo>>(pagina, ct);
        if (alvo is null) return falha!;
        var lidos = await eplan.LerAsync(Leitura.Paginas | Leitura.Dispositivos, alvo.Nome, ct);
        // Cada borne e ponto de ligação vem separado do EPLAN; a pessoa quer ver o dispositivo uma vez só.
        // Dois principais com o mesmo nome continuam separados: isso é um erro que ela precisa ver.
        var d = lidos.Dispositivos.Where(x => x.Identificacao.Length > 0).GroupBy(x => x.Identificacao, StringComparer.OrdinalIgnoreCase)
            .SelectMany(g => g.Any(x => x.Principal) ? g.Where(x => x.Principal) : g.OrderByDescending(x => x.Peca.Length).Take(1))
            .OrderBy(x => x.Identificacao, StringComparer.OrdinalIgnoreCase).ToList();
        var aviso = lidos.Falhas.Count > 0 ? " Atenção: parte dos dados não pôde ser lida." : "";
        return new(StatusResposta.Ok, (d.Count switch
        {
            0 => $"A página {alvo.Nome} não tem dispositivos.",
            1 => $"A página {alvo.Nome} tem 1 dispositivo.",
            _ => $"A página {alvo.Nome} tem {d.Count} dispositivos.",
        }) + aviso, d, [alvo]);
    });

    public Task<Resposta<Verificacao>> VerificarAsync(IReadOnlyCollection<TipoProblema>? tipos, string? pagina, CancellationToken ct = default) => Proteger<Verificacao>(async () =>
    {
        if (tipos is null || tipos.Count == 0) tipos = Enum.GetValues<TipoProblema>();
        Pagina? alvo = null;
        if (!string.IsNullOrWhiteSpace(pagina))
        {
            (alvo, var falha) = await AcharPaginaAsync<Verificacao>(pagina, ct);
            if (alvo is null) return falha!;
        }
        // Lê o projeto inteiro mesmo para uma página: repetição e padrão só aparecem na comparação.
        var lido = await eplan.LerAsync(Diagnostico.LeituraPara(tipos), null, ct);
        var todos = diagnostico.Verificar(lido, tipos, alvo?.Nome);
        var enviados = todos.Take(MaximoDeProblemas).ToList();
        _ultimos = enviados.ToDictionary(p => p.Id);
        _propostas.Clear();
        var onde = alvo is null ? "no projeto" : "na página " + alvo.Nome;
        var msg = todos.Count switch { 0 => $"Não encontrei problemas {onde}.", 1 => $"Encontrei 1 problema {onde}.", _ => $"Encontrei {todos.Count} problemas {onde}." };
        if (todos.Count > enviados.Count) msg += $" Mostrando os {enviados.Count} mais importantes.";
        if (tipos.Contains(TipoProblema.AvisoEplan) && lido.Avisos.Count == 0 && lido.Falhas.Count == 0) msg += " O EPLAN não tem avisos guardados; se a verificação de projeto nunca foi feita lá, execute-a no EPLAN antes.";
        if (lido.Falhas.Count > 0) msg += " Atenção: parte dos dados não pôde ser lida, então pode haver outros problemas.";
        return new(StatusResposta.Ok, msg, new(lido.Projeto, enviados, todos.Count, lido.Falhas), alvo is null ? null : [alvo]);
    });

    /// <summary>Só monta o antes e depois. Não altera nada.</summary>
    public Resposta<Proposta> Preparar(string problemaId, string? novoValor)
    {
        if (!_ultimos.TryGetValue(problemaId, out var p)) return new(StatusResposta.NaoEncontrada, "Esse problema não está na última verificação. Verifique o projeto de novo.");
        if (p.Correcao is not { } c) return new(StatusResposta.Recusada, "Este problema precisa ser resolvido direto no EPLAN. " + p.Sugestao);
        var valor = string.IsNullOrWhiteSpace(novoValor) ? c.Depois : novoValor.Trim();
        if (string.IsNullOrWhiteSpace(valor)) return new(StatusResposta.Recusada, "Informe o novo valor antes de continuar.");
        if (valor.Length > 250 || valor.Any(char.IsControl)) return new(StatusResposta.Recusada, "O valor informado é longo demais ou tem caracteres inválidos.");
        // Nestas correções o destino é calculado; aceitar outro valor mudaria o que foi mostrado.
        if (c.Operacao is Operacoes.RemoverObjeto or Operacoes.AtualizarFormularios) valor = c.Depois!;
        if (c.Operacao == Operacoes.AlturaTexto && !(double.TryParse(valor, CultureInfo.InvariantCulture, out var h) && h is > 0 and < 100)) return new(StatusResposta.Recusada, "A altura da letra precisa ser um número, por exemplo 2.5.");
        if (valor == c.Antes) return new(StatusResposta.Recusada, "O novo valor é igual ao atual.");

        var codigo = Guid.NewGuid().ToString("N");
        _propostas[codigo] = (c with { Depois = valor }, _relogio.GetUtcNow() + Validade);
        return new(StatusResposta.Ok, "Confira o antes e o depois. Nada foi alterado ainda.",
            new(codigo, p.Id, p.Alvo, p.Pagina, NomeDaAcao(c.Operacao), c.Antes.Length == 0 ? "(vazio)" : c.Antes, valor, c.Observacao));
    }

    public Task<Resposta<ResultadoCorrecao>> AplicarAsync(string codigo, CancellationToken ct = default) => Proteger<ResultadoCorrecao>(async () =>
    {
        // Remover antes de usar garante que um clique duplo não aplique duas vezes.
        if (!_propostas.TryRemove(codigo, out var p) || p.Ate < _relogio.GetUtcNow())
            return new(StatusResposta.Recusada, "Esta confirmação não vale mais. Prepare a correção de novo.");
        if (p.Correcao.Operacao == Operacoes.Renomear &&
            (await eplan.LerAsync(Leitura.Paginas | Leitura.Dispositivos, null, ct)).Dispositivos.Any(d => string.Equals(d.Identificacao, p.Correcao.Depois, StringComparison.OrdinalIgnoreCase)))
            return new(StatusResposta.Recusada, $"O nome {p.Correcao.Depois} já está em uso. Nada foi alterado.");
        var r = await eplan.CorrigirAsync(p.Correcao, ct);
        return new(r.Aplicada ? StatusResposta.Ok : StatusResposta.Recusada, r.Mensagem, r);
    });

    /// <summary>Monta a troca de um material por outro em todos os dispositivos. Não altera nada.</summary>
    public Task<Resposta<Troca>> TrocarMaterialAsync(string de, string para, CancellationToken ct = default) => Proteger<Troca>(async () =>
    {
        (de, para) = (BuscaDeMaterial.Limpar(de ?? ""), BuscaDeMaterial.Limpar(para ?? ""));
        if (de.Length == 0 || para.Length == 0) return new(StatusResposta.Recusada, "Diga o material atual e o novo. Por exemplo: troque 5SL6110 por MDW-C10.");
        var lido = await eplan.LerAsync(Leitura.Paginas | Leitura.Dispositivos, null, ct);
        var (materiais, falhas) = await eplan.MateriaisAsync([BuscaDeMaterial.Pista(de), BuscaDeMaterial.Pista(para)], ct);
        var base_ = materiais.GroupBy(m => m.Codigo, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var usados = lido.Dispositivos.SelectMany(d => Codigos(d.Peca)).Distinct(StringComparer.OrdinalIgnoreCase).Select(c => base_.GetValueOrDefault(c) ?? new Material(c)).ToList();

        var (certezaDe, origem) = BuscaDeMaterial.Procurar(usados, de);
        if (origem.Count == 0) return new(StatusResposta.NaoEncontrada, $"Nenhum dispositivo deste projeto usa o material \"{de}\". Nada foi alterado.");
        if (certezaDe < BuscaDeMaterial.Certeza.Contem) return Escolher(origem, "de", $"Não achei \"{de}\" com esse nome no projeto. Qual destes você quer trocar?");

        var (certezaPara, destino) = BuscaDeMaterial.Procurar(base_.Values, para);
        if (destino.Count == 0)
            return new(StatusResposta.NaoEncontrada, $"Não encontrei \"{para}\" na base de materiais do EPLAN. Nada foi alterado. Cadastre o material lá ou escreva o código como aparece na base." + Resumo(falhas));
        if (destino.Count > 1 || certezaPara < BuscaDeMaterial.Certeza.Contem) return Escolher(destino, "para", $"Qual destes materiais entra no lugar de \"{de}\"?");
        var novo = destino[0];
        var antigos = origem.Select(m => m.Codigo).Where(c => !c.Equals(novo.Codigo, StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (antigos.Count == 0) return new(StatusResposta.Recusada, $"Os dispositivos já usam {novo.Codigo}. Nada para trocar.");

        var itens = new List<(Correcao, Func<string, Proposta>)>();
        foreach (var d in lido.Dispositivos)
        {
            var saem = Codigos(d.Peca).Where(antigos.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (saem.Count == 0) continue;
            var depois = string.Join("; ", Codigos(d.Peca).Select(c => antigos.Contains(c) ? novo.Codigo : c));
            itens.Add((new(Operacoes.TrocarPeca, d.Id, d.Peca, depois, false, Detalhe: string.Join('\n', [novo.Codigo, novo.Variante, .. saem])),
                codigo => new(codigo, "", d.Identificacao, d.Pagina, NomeDaAcao(Operacoes.TrocarPeca), string.Join("; ", saem.Select(Descrito)), Descrito(novo.Codigo), "")));
        }
        var avisos = new List<string> { "Confira corrente, curva, número de polos e tamanho: a Gerry troca o material, não calcula se ele serve.", "Depois da troca, atualize os relatórios no EPLAN para a lista de materiais mudar." };
        if (antigos.Count > 1) avisos.Insert(0, $"\"{de}\" combina com {antigos.Count} códigos diferentes: {string.Join(", ", antigos.Order())}. Desmarque o que não quiser trocar.");
        var parecidos = usados.Select(u => u.Codigo).Where(c => !antigos.Contains(c) && !c.Equals(novo.Codigo, StringComparison.OrdinalIgnoreCase) && BuscaDeMaterial.Normal(c).Contains(BuscaDeMaterial.Normal(de))).ToList();
        if (parecidos.Count > 0) avisos.Insert(0, "Não entraram nesta troca, mas são parecidos: " + string.Join(", ", parecidos.Take(6)) + ".");
        if (materiais.Count(m => m.Codigo.Equals(novo.Codigo, StringComparison.OrdinalIgnoreCase)) > 1) avisos.Add($"{novo.Codigo} tem mais de uma variante na base. Vou usar a variante {novo.Variante}.");
        return Pronta(de, novo.Codigo, itens, avisos, [.. lido.Falhas, .. falhas], itens.Count == 1 ? $"1 dispositivo vai mudar para {novo.Codigo}." : $"{itens.Count} dispositivos vão mudar para {novo.Codigo}.");

        string Descrito(string c) => base_.GetValueOrDefault(c) is { Descricao.Length: > 0 } m ? $"{c} ({m.Descricao})" : c;
        Resposta<Troca> Escolher(List<Material> lista, string campo, string pergunta) => new(StatusResposta.MaterialAmbiguo,
            pergunta + (lista.Count > MaximoDeEscolhas ? $" Mostrando {MaximoDeEscolhas} de {lista.Count}; se não estiver aqui, escreva o código completo." : "") + Resumo(falhas),
            new(de, para, [], [], lista.OrderBy(m => m.Codigo, StringComparer.OrdinalIgnoreCase).Take(MaximoDeEscolhas).ToList(), campo));
    });

    /// <summary>Monta a troca de um texto por outro. Não altera nada.</summary>
    public Task<Resposta<Troca>> TrocarTextoAsync(string de, string para, IReadOnlyCollection<OndeTrocar>? onde, CancellationToken ct = default) => Proteger<Troca>(async () =>
    {
        (de, para) = ((de ?? "").Trim(), (para ?? "").Trim());
        if (de.Length < 2 || para.Length == 0) return new(StatusResposta.Recusada, "Diga o texto atual e o novo. Por exemplo: troque nas propriedades do projeto DES-01 por DES-02.");
        if (!TrocaDeTexto.Aceito(para)) return new(StatusResposta.Recusada, "O novo texto é longo demais ou tem um caractere que o EPLAN reserva (@ ou ;). Nada foi alterado.");
        if (de == para) return new(StatusResposta.Recusada, "O texto novo é igual ao atual.");
        var emTudo = onde is null || onde.Count == 0;
        var (campos, falhas) = await eplan.TextosAsync(de, emTudo ? Enum.GetValues<OndeTrocar>() : onde!, ct);
        var itens = new List<(Correcao, Func<string, Proposta>)>(); var colados = new List<string>();
        foreach (var c in campos.Where(c => !c.Protegido).OrderBy(c => c.Onde))
        {
            if (TrocaDeTexto.Trocar(c.Valor, de, para) is not { } novo) { colados.Add(EplanArquivo.Idioma(c.Valor)); continue; }
            if (novo == c.Valor) continue;
            var (antes, depois) = (EplanArquivo.Idioma(c.Valor), EplanArquivo.Idioma(novo));
            if (antes == depois) (antes, depois) = (c.Valor, novo); // mudou só em outro idioma
            itens.Add((new(Operacoes.TrocarTexto, c.IdAlvo, c.Valor, novo, false, Detalhe: c.Propriedade), codigo => new(codigo, "", c.Alvo.Length > 0 ? c.Alvo : c.Nome, c.Pagina, c.Onde switch
            {
                OndeTrocar.PropriedadesProjeto => "Propriedade do projeto", OndeTrocar.Paginas => $"Página, {c.Nome}", OndeTrocar.Dispositivos => "Descrição do dispositivo", _ => "Texto do desenho",
            }, antes, depois, "")));
        }
        var protegidos = campos.Count(c => c.Protegido);
        var avisos = new List<string>();
        if (colados.Count > 0) avisos.Add($"Não mexi em {colados.Count} lugar(es) em que o texto faz parte de outro maior, como \"{Curto(colados[0])}\".");
        if (protegidos > 0) avisos.Add($"{protegidos} lugar(es) são preenchidos pelo próprio EPLAN e não podem ser trocados por aqui.");
        if (itens.Count == 0)
        {
            // "Troque EZ9F56110 por X", sem dizer onde: se não é texto, pode ser material.
            if (emTudo && (await TrocarMaterialAsync(de, para, ct)) is { Status: StatusResposta.Ok or StatusResposta.MaterialAmbiguo } m) return m;
            return new(StatusResposta.NaoEncontrada, $"Não encontrei \"{de}\" {(emTudo ? "nos textos do projeto" : "onde você pediu")}. Nada foi alterado. " + string.Join(' ', avisos) + Resumo(falhas));
        }
        return Pronta(de, para, itens, avisos, falhas, itens.Count == 1 ? $"1 lugar vai mudar de \"{de}\" para \"{para}\"." : $"{itens.Count} lugares vão mudar de \"{de}\" para \"{para}\".");
    });

    /// <summary>Aplica os itens que a pessoa deixou marcados: todos ou nenhum.</summary>
    public Task<Resposta<ResultadoCorrecao>> AplicarTrocaAsync(IReadOnlyCollection<string> codigos, CancellationToken ct = default) => Proteger<ResultadoCorrecao>(async () =>
    {
        var correcoes = new List<Correcao>(); var agora = _relogio.GetUtcNow(); var vencida = codigos.Count == 0;
        foreach (var c in codigos)
            if (_propostas.TryRemove(c, out var p) && p.Ate >= agora && p.Correcao.Operacao is Operacoes.TrocarPeca or Operacoes.TrocarTexto) correcoes.Add(p.Correcao); else vencida = true;
        if (vencida) return new(StatusResposta.Recusada, "Esta confirmação não vale mais. Nada foi alterado; faça o pedido de novo.");
        var r = await eplan.CorrigirLoteAsync(correcoes, ct);
        return new(r.Aplicada ? StatusResposta.Ok : StatusResposta.Recusada, r.Mensagem, r);
    });

    private Resposta<Troca> Pronta(string de, string para, List<(Correcao Correcao, Func<string, Proposta> Mostrar)> itens, List<string> avisos, List<string> falhas, string mensagem)
    {
        _propostas.Clear();
        var ate = _relogio.GetUtcNow() + ValidadeDaTroca;
        var propostas = new List<Proposta>();
        foreach (var (c, mostrar) in itens)
        {
            var codigo = Guid.NewGuid().ToString("N");
            _propostas[codigo] = (c, ate);
            propostas.Add(mostrar(codigo));
        }
        if (falhas.Count > 0) avisos.Insert(0, "Parte dos dados não pôde ser lida, então pode faltar algum item: " + falhas[0]);
        return new(StatusResposta.Ok, mensagem + " Confira o antes e o depois; nada foi alterado ainda.", new(de, para, propostas, avisos));
    }

    private static string[] Codigos(string peca) => peca.Split("; ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    private static string Resumo(List<string> falhas) => falhas.Count > 0 ? " Atenção: " + falhas[0] : "";
    private static string Curto(string s) => s.Length > 60 ? s[..60] + "…" : s;

    private async Task<(Pagina?, Resposta<T>?)> AcharPaginaAsync<T>(string pedido, CancellationToken ct)
    {
        var achadas = LocalizadorDePagina.Localizar((await eplan.LerAsync(Leitura.Paginas, null, ct)).Paginas, pedido);
        return achadas.Count switch
        {
            1 => (achadas[0], null),
            0 => (null, new(StatusResposta.NaoEncontrada, $"Não encontrei a página \"{pedido}\" neste projeto.")),
            _ => (null, new(StatusResposta.PaginaAmbigua, $"Existem {achadas.Count} páginas que combinam com \"{pedido}\". Qual delas você quer?", default, achadas)),
        };
    }

    private static async Task<Resposta<T>> Proteger<T>(Func<Task<Resposta<T>>> acao)
    {
        try { return await acao(); }
        catch (EplanIndisponivelException ex) { return new(StatusResposta.Indisponivel, ex.Estado.Mensagem); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return new(StatusResposta.Erro, "Algo deu errado: " + ex.Message); }
    }

    private static string NomeDaAcao(string op) => op switch
    {
        Operacoes.DefinirDescricao => "Preencher a descrição do dispositivo",
        Operacoes.AdicionarPeca => "Incluir o código de material",
        Operacoes.Renomear => "Trocar o nome do dispositivo",
        Operacoes.RemoverObjeto => "Remover do desenho",
        Operacoes.DescricaoPagina => "Preencher a descrição da página",
        Operacoes.DefinirQuadro => "Trocar o quadro da folha",
        Operacoes.AlturaTexto => "Ajustar o tamanho da letra",
        Operacoes.TrocarPeca => "Trocar o material",
        Operacoes.AtualizarFormularios => "Atualizar os modelos do projeto inteiro",
        _ => op,
    };
}

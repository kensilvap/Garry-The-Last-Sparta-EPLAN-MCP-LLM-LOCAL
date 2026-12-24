using System.Globalization;
using Gerry.Contratos;

namespace Gerry.Eplan;

/// <summary>Projeto de mentira, com erros colocados de propósito. As correções alteram só a memória.</summary>
public sealed class EplanSimulado(bool disponivel = true) : IEplanGateway
{
    private readonly Lock _trava = new();
    private ProjetoLido _p = Criar();

    public Task<EstadoConexao> ObterEstadoAsync(CancellationToken ct = default) => Task.FromResult(disponivel
        ? new EstadoConexao(true, Situacoes.Conectado, "Usando dados simulados, sem o EPLAN.", "2027.0.3 (simulado)", null, _p.Projeto, null, true)
        : new EstadoConexao(false, Situacoes.EplanFechado, "O EPLAN não está aberto. Abra o EPLAN e um projeto e tente de novo.", Simulado: true));

    public async Task<ProjetoLido> LerAsync(Leitura partes, string? pagina = null, CancellationToken ct = default)
    {
        await ExigirAsync(ct);
        lock (_trava)
            return new ProjetoLido
            {
                Projeto = _p.Projeto,
                Paginas = [.. _p.Paginas],
                Dispositivos = partes.HasFlag(Leitura.Dispositivos) ? _p.Dispositivos.Where(d => pagina is null || d.Pagina == pagina).ToList() : [],
                Objetos = partes.HasFlag(Leitura.Objetos) ? _p.Objetos.Where(o => pagina is null || o.Pagina == pagina).ToList() : [],
                Avisos = partes.HasFlag(Leitura.Avisos) ? [.. _p.Avisos] : [],
                ArquivosPadrao = partes.HasFlag(Leitura.Formularios) ? [.. _p.ArquivosPadrao] : [],
            };
    }

    public async Task<ResultadoCorrecao> CorrigirAsync(Correcao c, CancellationToken ct = default)
    {
        await ExigirAsync(ct);
        if (string.IsNullOrWhiteSpace(c.Depois)) return new(false, "Faltou informar o novo valor.");
        lock (_trava)
        {
            var d = _p.Dispositivos.FindIndex(x => x.Id == c.IdAlvo);
            var o = _p.Objetos.FindIndex(x => x.Id == c.IdAlvo);
            var g = _p.Paginas.FindIndex(x => x.Id == c.IdAlvo);
            string? atual = c.Operacao switch
            {
                Operacoes.DefinirDescricao when d >= 0 => _p.Dispositivos[d].Descricao,
                Operacoes.AdicionarPeca when d >= 0 => _p.Dispositivos[d].Peca,
                Operacoes.Renomear when d >= 0 => _p.Dispositivos[d].Identificacao,
                Operacoes.DescricaoPagina when g >= 0 => _p.Paginas[g].Descricao,
                Operacoes.DefinirQuadro when g >= 0 => _p.Paginas[g].Quadro,
                Operacoes.AlturaTexto when o >= 0 => _p.Objetos[o].AlturaTexto?.ToString("0.##", CultureInfo.InvariantCulture),
                Operacoes.RemoverObjeto when o >= 0 => c.Antes,
                Operacoes.AtualizarFormularios => c.Antes,
                _ => null,
            };
            if (atual is null) return new(false, "O item não foi encontrado. Faça a verificação de novo.");
            if (atual != c.Antes) return new(false, "O item mudou depois da verificação. Nada foi alterado; faça a verificação de novo.", atual);
            switch (c.Operacao)
            {
                case Operacoes.DefinirDescricao: _p.Dispositivos[d] = _p.Dispositivos[d] with { Descricao = c.Depois }; break;
                case Operacoes.AdicionarPeca: _p.Dispositivos[d] = _p.Dispositivos[d] with { Peca = c.Depois }; break;
                case Operacoes.Renomear:
                    if (_p.Dispositivos.Any(x => x.Identificacao.Equals(c.Depois, StringComparison.OrdinalIgnoreCase)))
                        return new(false, $"O nome {c.Depois} já está em uso. Nada foi alterado.");
                    _p.Dispositivos[d] = _p.Dispositivos[d] with { Identificacao = c.Depois }; break;
                case Operacoes.DescricaoPagina: _p.Paginas[g] = _p.Paginas[g] with { Descricao = c.Depois }; break;
                case Operacoes.DefinirQuadro: _p.Paginas[g] = _p.Paginas[g] with { Quadro = c.Depois }; break;
                case Operacoes.AlturaTexto: _p.Objetos[o] = _p.Objetos[o] with { AlturaTexto = double.Parse(c.Depois, CultureInfo.InvariantCulture) }; break;
                case Operacoes.RemoverObjeto: _p.Objetos.RemoveAt(o); break;
                case Operacoes.AtualizarFormularios: _p = _p with { Paginas = _p.Paginas.Select(x => x with { AlteradaEm = new DateTime(2026, 12, 23) }).ToList() }; break;
            }
            return new(true, "Correção aplicada nos dados simulados.", c.Depois);
        }
    }

    public async Task<ResultadoCorrecao> CorrigirLoteAsync(IReadOnlyList<Correcao> lote, CancellationToken ct = default)
    {
        await ExigirAsync(ct);
        lock (_trava)
        {
            // Trabalha em cópias: se um item falhar, nada muda.
            List<Dispositivo> d = [.. _p.Dispositivos]; List<CampoTexto> t = [.. Campos()];
            foreach (var c in lote)
            {
                if (c.Operacao == Operacoes.TrocarPeca && d.FindIndex(x => x.Id == c.IdAlvo && x.Peca == c.Antes) is >= 0 and var i) d[i] = d[i] with { Peca = c.Depois! };
                else if (c.Operacao == Operacoes.TrocarTexto && t.FindIndex(x => x.IdAlvo == c.IdAlvo && x.Propriedade == c.Detalhe && x.Valor == c.Antes) is >= 0 and var j) t[j] = t[j] with { Valor = c.Depois! };
                else return new(false, "Um dos itens mudou depois da conferência. Nada foi alterado; faça o pedido de novo.");
            }
            string Valor(string id, string atual) => t.FirstOrDefault(x => x.IdAlvo == id)?.Valor ?? atual;
            _doProjeto = t.Where(x => x.Onde == OndeTrocar.PropriedadesProjeto).ToList();
            _p = _p with
            {
                Dispositivos = d.Select(x => x with { Descricao = Valor(x.Id, x.Descricao) }).ToList(),
                Paginas = _p.Paginas.Select(x => x with { Descricao = Valor(x.Id, x.Descricao) }).ToList(),
                Objetos = _p.Objetos.Select(x => x with { Texto = Valor(x.Id, x.Texto) }).ToList(),
            };
            return new(true, lote.Count == 1 ? "1 troca feita nos dados simulados." : $"{lote.Count} trocas feitas nos dados simulados.");
        }
    }

    public async Task<(List<Material>, List<string>)> MateriaisAsync(IReadOnlyList<string> pistas, CancellationToken ct = default)
    {
        await ExigirAsync(ct);
        return (Base.Where(m => pistas.Any(p => BuscaDeMaterial.Normal(m.Codigo + m.Tipo + m.Pedido + m.Descricao).Contains(p))).ToList(), []);
    }

    public async Task<(List<CampoTexto>, List<string>)> TextosAsync(string procurar, IReadOnlyCollection<OndeTrocar> onde, CancellationToken ct = default)
    {
        await ExigirAsync(ct);
        lock (_trava) return (Campos().Where(c => onde.Contains(c.Onde) && c.Valor.Contains(procurar, StringComparison.OrdinalIgnoreCase)).ToList(), []);
    }

    private IEnumerable<CampoTexto> Campos() =>
    [
        .. _doProjeto,
        .. _p.Paginas.Select(p => new CampoTexto(p.Id, OndeTrocar.Paginas, p.Nome, "", "11011", "Descrição da página", p.Descricao)),
        .. _p.Dispositivos.Select(d => new CampoTexto(d.Id, OndeTrocar.Dispositivos, d.Identificacao, d.Pagina, "FUNC_TEXT", "Descrição", d.Descricao)),
        .. _p.Objetos.Where(o => o.Tipo == "Text").Select(o => new CampoTexto(o.Id, OndeTrocar.TextosDesenho, "Texto", o.Pagina, "", "Texto", o.Texto)),
    ];

    private List<CampoTexto> _doProjeto = new[]
    {
        ("10013", "Número do desenho", "DES-0100-SW-01", false), ("40045", "Documento do cliente", "??_??@0100-SW-01;", false),
        ("10901:10", "Campo adicional 10", "pt_BR@Painel 0100-SW-01 rev. B;en_US@Panel 0100-SW-01 rev. B;", false), ("40050", "Documento anterior", "??_??@0100-SW-011;", false),
        ("10000", "Nome do projeto", "0100-SW-01", true),
    }.Select(x => new CampoTexto("prj", OndeTrocar.PropriedadesProjeto, "", "", x.Item1, x.Item2, x.Item3, x.Item4)).ToList();

    private static readonly List<Material> Base =
    [
        new("SIE.5SL6110-6", "1", "Mini disjuntor 1P 10A curva B", "SIE", "5SL6110-6"), new("SIE.5SL6110-7", "1", "Mini disjuntor 1P 10A curva C", "SIE", "5SL6110-7"),
        new("SIE.5SL6116-7", "1", "Mini disjuntor 1P 16A curva C", "SIE", "5SL6116-7"),
        new("WEG.MDW-B10", "1", "Mini disjuntor 1P 10A curva B", "WEG", "MDW-B10"), new("WEG.MDW-C10", "1", "Mini disjuntor 1P 10A curva C", "WEG", "MDW-C10"),
        new("WEG.MDW-C16", "1", "Mini disjuntor 1P 16A curva C", "WEG", "MDW-C16"), new("SCH.LC1D09", "1", "Contator 9A", "SCH", "LC1D09"), new("SCH.LC1D12", "1", "Contator 12A", "SCH", "LC1D12"),
    ];

    private async Task ExigirAsync(CancellationToken ct)
    {
        var e = await ObterEstadoAsync(ct);
        if (!e.Conectado) throw new EplanIndisponivelException(e);
    }

    public void Dispose() { }

    private static ProjetoLido Criar()
    {
        var antes = new DateTime(2026, 11, 20);
        Pagina Pg(string id, string estrutura, string num, string desc, string quadro = "APTA_A3", int tipo = 1, string form = "") =>
            new(id, estrutura + "/" + num, num, desc, tipo == 1 ? "Esquema multifilar" : "Lista de materiais", tipo, form, quadro, antes, 420, 297);
        Dispositivo D(string id, string nome, string desc, string peca, string pag, string simb, string cat, double x, double y, bool principal = true, bool colocado = true) =>
            new(id, nome, desc, peca, pag, principal, colocado, principal, cat, simb, x, y);
        const string q1 = "=PRJ+QF1", q2 = "=PRJ+QF2";
        return new ProjetoLido
        {
            Projeto = "Projeto de Demonstração",
            Paginas =
            [
                Pg("g1", q1, "8", "Alimentação geral"), Pg("g2", q1, "9", "Partida das bombas"),
                Pg("g3", q1, "10", "Comando das bombas"), Pg("g4", q1, "11", ""),
                Pg("g5", q1, "12", "Sinalização", "APTA_A3_ANTIGO"), Pg("g6", q2, "5", "Comando do ventilador"),
                Pg("g7", q2, "12", "Reserva"), Pg("g8", q1, "50", "Lista de materiais", "APTA_A3", 22, "APTA_LISTA_MAT"),
            ],
            Dispositivos =
            [
                D("d1", q1 + "-Q1", "Chave geral", "SIE.3VA1", q1 + "/8", "Q3", "CircuitBreaker", 100, 200),
                D("d12", q1 + "-F1", "Comando", "SIE.5SL6110-7", q1 + "/8", "F1", "CircuitBreaker", 160, 200),
                D("d13", q1 + "-F2", "Iluminação", "SIE.5SL6110-7", q1 + "/8", "F1", "CircuitBreaker", 200, 200),
                D("d14", q1 + "-F3", "Tomada", "SIE.5SL6116-7", q1 + "/8", "F1", "CircuitBreaker", 240, 200),
                D("d2", q1 + "-KM1", "Bomba 1", "SCH.LC1D09", q1 + "/10", "K", "Coil", 60, 80),
                D("d3", q1 + "-KM2", "Bomba 2", "SCH.LC1D09", q1 + "/10", "K", "Coil", 120, 80),
                D("d4", q1 + "-KM3", "Bomba 3", "SCH.LC1D09", q1 + "/10", "K", "Coil", 180, 80),
                D("d5", q1 + "-KM4", "Bomba reserva", "", q1 + "/10", "K", "Coil", 240, 80),
                D("d6", q1 + "-KM1", "", "", q1 + "/9", "SCHL", "NoContact", 60, 150, principal: false),
                D("d7", q1 + "-H1", "", "SCH.XB5AVB3", q1 + "/12", "P1", "Lamp", 80, 90),
                D("d8", q1 + "-H1", "Defeito geral", "SCH.XB5AVB4", q1 + "/10", "P1", "Lamp", 300, 90),
                D("d9", q2 + "-K1", "Ventilador", "SCH.LC1D09", q2 + "/5", "K", "Coil", 90, 80),
                D("d10", q1 + "-B7", "Sensor de nível", "IFM.LMT100", "", "B", "AnalogSensor", 0, 0, colocado: false),
                D("d11", q2 + "-S1", "Liga ventilador", "SCH.XB5AA31", q2 + "/5", "S", "Switch", 520, 80),
            ],
            Objetos =
            [
                new("o1", "Text", q1 + "/10", 60, 250, 60, 250, "Comando", 2.5), new("o2", "Text", q1 + "/9", 60, 250, 60, 250, "Potência", 2.5),
                new("o3", "Text", q2 + "/5", 60, 250, 60, 250, "Ventilação", 2.5), new("o4", "Text", q1 + "/12", 60, 250, 60, 250, "Sinais", 2.4),
                new("o5", "Text", q1 + "/8", 60, 250, 60, 250, "Entrada", 2.5), new("o6", "Text", q1 + "/11", 40, 40, 40, 40, "???", 2.5),
                new("o7", "Line", q1 + "/9", 600, 30, 640, 30), new("o8", "Line", q1 + "/10", 50, 60, 50, 60),
                new("o9", "Line", q1 + "/10", 50, 200, 350, 200),
            ],
            Avisos =
            [
                new(7005, "Ponto de conexão sem ligação: -KM4:A2", "aviso", q1 + "/10", q1 + "-KM4"),
                new(5012, "Referência cruzada não encontrada para -KM3", "erro", q1 + "/10", q1 + "-KM3"),
            ],
            ArquivosPadrao =
            [
                new("APTA_A3", "quadro", new DateTime(2025, 3, 1)), new("APTA_A3_ANTIGO", "quadro", new DateTime(2020, 1, 1)),
                new("APTA_LISTA_MAT", "formulario", new DateTime(2026, 12, 10)),
            ],
        };
    }
}

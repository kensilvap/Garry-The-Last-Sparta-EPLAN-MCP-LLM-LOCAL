using System.Text.Json;

namespace Gerry.Testes;

/// <summary>Trocas em massa: entender o pedido, achar os itens, mostrar antes e depois e aplicar tudo ou nada.</summary>
public sealed class TrocasTestes
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly EplanSimulado _e = new();
    private readonly ServicoGerry _s;
    public TrocasTestes() => _s = new(_e, new Diagnostico(Padroes.Carregar()));

    [Theory]
    [InlineData("0100-SW-01", "0100-SW-02")] [InlineData("??_??@Painel 0100-sw-01_r1;", "??_??@Painel 0100-SW-02_r1;")] [InlineData("pt_BR@A 0100-SW-01;en_US@B 0100-SW-01;", "pt_BR@A 0100-SW-02;en_US@B 0100-SW-02;")]
    [InlineData("0100-SW-011", null)] [InlineData("10100-SW-01", null)] [InlineData("", null)]
    public void Troca_so_o_texto_inteiro(string antes, string? depois) => Assert.Equal(depois, TrocaDeTexto.Trocar(antes, "0100-SW-01", "0100-SW-02"));

    [Fact]
    public void Marca_de_idioma_nunca_e_trocada() => Assert.Equal("pt_BR@xx;", TrocaDeTexto.Trocar("pt_BR@pt;", "pt", "xx"));

    [Theory]
    [InlineData("todos os disjuntores 5sl6 110", "5sl6 110")] [InlineData("\"MDW-C10\"", "MDW-C10")] [InlineData("disjuntor", "disjuntor")]
    public void Tira_as_palavras_comuns(string pedido, string esperado) => Assert.Equal(esperado, BuscaDeMaterial.Limpar(pedido));

    [Fact]
    public async Task Troca_material_escrito_de_qualquer_jeito_e_aplica()
    {
        var r = await _s.TrocarMaterialAsync("todos os disjuntores 5sl6 110", "mdw c10", Ct);
        Assert.Equal(StatusResposta.Ok, r.Status);
        Assert.Equal(["=PRJ+QF1-F1", "=PRJ+QF1-F2"], r.Dados!.Itens.Select(i => i.Alvo));
        Assert.All(r.Dados.Itens, i => { Assert.StartsWith("SIE.5SL6110-7", i.Antes); Assert.StartsWith("WEG.MDW-C10", i.Depois); });
        Assert.Contains(r.Dados.Avisos, a => a.Contains("corrente"));
        async Task<string[]> Pecas() => (await _e.LerAsync(Leitura.Dispositivos, null, Ct)).Dispositivos.Where(d => d.Identificacao.Contains("-F")).Select(d => d.Peca).ToArray();
        Assert.Equal(["SIE.5SL6110-7", "SIE.5SL6110-7", "SIE.5SL6116-7"], await Pecas()); // preparar não altera
        var codigos = r.Dados.Itens.Select(i => i.Codigo).ToArray();
        Assert.Equal(StatusResposta.Ok, (await _s.AplicarTrocaAsync(codigos, Ct)).Status);
        Assert.Equal(["WEG.MDW-C10", "WEG.MDW-C10", "SIE.5SL6116-7"], await Pecas());
        Assert.Equal(StatusResposta.Recusada, (await _s.AplicarTrocaAsync(codigos, Ct)).Status); // clique duplo
    }

    [Fact]
    public async Task Material_novo_duvidoso_vira_escolha_e_a_escolha_serve()
    {
        var r = await _s.TrocarMaterialAsync("5sl6 110", "mdw 110", Ct);
        Assert.Equal((StatusResposta.MaterialAmbiguo, "para"), (r.Status, r.Dados!.CampoDaEscolha));
        Assert.Equal(["WEG.MDW-B10", "WEG.MDW-C10", "WEG.MDW-C16"], r.Dados.Escolhas!.Select(m => m.Codigo)); Assert.Empty(r.Dados.Itens);
        Assert.Equal(2, (await _s.TrocarMaterialAsync("5sl6 110", "WEG.MDW-C10", Ct)).Dados!.Itens.Count);
    }

    [Theory]
    [InlineData("ABB S201", "mdw c10", StatusResposta.NaoEncontrada)] [InlineData("5sl6 110", "ZZZ999", StatusResposta.NaoEncontrada)]
    [InlineData("5sl6 110", "5SL6110-7", StatusResposta.Recusada)] [InlineData("", "mdw", StatusResposta.Recusada)] [InlineData("mini 16A", "mdw c16", StatusResposta.MaterialAmbiguo)]
    public async Task Nunca_troca_por_adivinhacao(string de, string para, string status)
    {
        var r = await _s.TrocarMaterialAsync(de, para, Ct);
        Assert.Equal(status, r.Status); Assert.Empty(r.Dados?.Itens ?? []);
    }

    [Fact]
    public async Task Troca_nas_propriedades_do_projeto_respeita_protegidas_e_parecidas()
    {
        var r = await _s.TrocarTextoAsync("0100-SW-01", "0100-SW-02", [OndeTrocar.PropriedadesProjeto], Ct);
        Assert.Equal([("Número do desenho", "DES-0100-SW-02"), ("Documento do cliente", "0100-SW-02"), ("Campo adicional 10", "Painel 0100-SW-02 rev. B")], r.Dados!.Itens.Select(i => (i.Alvo, i.Depois)));
        Assert.Contains(r.Dados.Avisos, a => a.Contains("0100-SW-011")); Assert.Contains(r.Dados.Avisos, a => a.Contains("próprio EPLAN"));
        // A pessoa desmarcou o primeiro.
        Assert.Equal(StatusResposta.Ok, (await _s.AplicarTrocaAsync(r.Dados.Itens.Skip(1).Select(i => i.Codigo).ToArray(), Ct)).Status);
        var (campos, _) = await _e.TextosAsync("0100-SW-0", [OndeTrocar.PropriedadesProjeto], Ct);
        Assert.Equal(["DES-0100-SW-01", "??_??@0100-SW-02;", "pt_BR@Painel 0100-SW-02 rev. B;en_US@Panel 0100-SW-02 rev. B;", "??_??@0100-SW-011;", "0100-SW-01"], campos.Select(c => c.Valor));
    }

    [Fact]
    public async Task Texto_no_projeto_inteiro_e_material_dito_como_texto()
    {
        Assert.Equal(["Página, Descrição da página", "Página, Descrição da página"], (await _s.TrocarTextoAsync("bombas", "motores", null, Ct)).Dados!.Itens.Select(i => i.Acao));
        Assert.Equal("Trocar o material", (await _s.TrocarTextoAsync("5SL6110", "MDW-C10", null, Ct)).Dados!.Itens[0].Acao);
        Assert.Equal(StatusResposta.NaoEncontrada, (await _s.TrocarTextoAsync("5SL6110", "MDW-C10", [OndeTrocar.Paginas], Ct)).Status);
        Assert.Equal(StatusResposta.Recusada, (await _s.TrocarTextoAsync("bombas", "a;b", null, Ct)).Status);
    }

    [Fact]
    public async Task Se_um_item_mudou_nada_e_trocado()
    {
        var r = await _s.TrocarTextoAsync("bombas", "motores", null, Ct);
        await _e.CorrigirAsync(new(Operacoes.DescricaoPagina, "g3", "Comando das bombas", "Outra", false), Ct);
        Assert.Equal(StatusResposta.Recusada, (await _s.AplicarTrocaAsync(r.Dados!.Itens.Select(i => i.Codigo).ToArray(), Ct)).Status);
        Assert.Contains((await _e.LerAsync(Leitura.Paginas, null, Ct)).Paginas, p => p.Descricao == "Partida das bombas");
    }

    private static ChamadaValidada Validar(string ferramenta, string de, string para, string texto) =>
        ValidadorDeChamada.Validar(new(ferramenta, JsonSerializer.SerializeToElement(new { de, para, onde = new[] { "Paginas" } })), texto);

    [Theory]
    [InlineData("5SL6-110", "MDW 110", "troque todos os disjuntors 5sl6 110 pelo mdw 110", "5sl6 110", "mdw 110")]
    [InlineData("mdw 110", "5sl6 110", "troque todos os disjuntors 5sl6 110 pelo mdw 110", "5sl6 110", "mdw 110")] // modelo inverteu
    [InlineData("bomba 1", "bomba PRINCIPAL", "mude Bomba 1 para Bomba principal", "Bomba 1", "Bomba principal")]
    public void Usa_as_palavras_da_pessoa(string de, string para, string texto, string esperadoDe, string esperadoPara)
    {
        var v = Validar(Ferramentas.TrocarMaterial, de, para, texto);
        Assert.Equal((esperadoDe, esperadoPara), (v.Argumentos["de"], v.Argumentos["para"]));
    }

    [Theory]
    [InlineData("troque o LC1D09", "LC1D09", "LC1D12")] [InlineData("quais usam LC1D09 e LC1D12?", "LC1D09", "LC1D12")] [InlineData("troque DES-011 por DES-02", "DES-01", "DES-02")]
    public void Recusa_o_que_a_pessoa_nao_pediu(string texto, string de, string para) => Assert.False(Validar(Ferramentas.TrocarTexto, de, para, texto).Aceita);

    [Theory]
    [InlineData("troque nas propriedades do projeto todas mencoes a A-01 para A-02", "PropriedadesProjeto")] [InlineData("troque A-01 por A-02", null)] [InlineData("mude A-01 para A-02 nas descrições das páginas", "Paginas")]
    [InlineData("mude A-01 para A-02 nas descrições", "Paginas,Dispositivos")] [InlineData("troque A-01 por A-02 na descrição dos dispositivos", "Dispositivos")] [InlineData("troque A-01 por A-02 nos textos do desenho", "TextosDesenho")]
    public void Onde_trocar_vem_das_palavras(string texto, string? onde) =>
        Assert.Equal(onde, Validar(Ferramentas.TrocarTexto, "A-01", "A-02", texto).Argumentos.GetValueOrDefault("onde") is string[] o ? string.Join(',', o) : null);

    [Fact]
    public async Task Pelo_conector_prepara_e_aplica()
    {
        await using var c = new ClienteMcp(Path.Combine(AppContext.BaseDirectory, "Gerry.ServidorMcp.exe"), "--simulado");
        var o = new Orquestrador(OllamaCliente.Local(), c, "");
        Dictionary<string, object?> args = new() { ["de"] = "0100-SW-01", ["para"] = "0100-SW-02", ["onde"] = new[] { "PropriedadesProjeto" } };
        var r = await o.ExecutarAsync(Ferramentas.TrocarTexto, args, Ct);
        Assert.Equal(3, r.Troca!.Itens.Count);
        Assert.True((await o.AplicarTrocaAsync(r.Troca.Itens.Select(i => i.Codigo), Ct)).Dados!.Aplicada);
        Assert.Equal(StatusResposta.NaoEncontrada, (await o.ExecutarAsync(Ferramentas.TrocarTexto, args, Ct)).Status);
        Assert.Equal("para", (await o.ExecutarAsync(Ferramentas.TrocarMaterial, new() { ["de"] = "5sl6 110", ["para"] = "mdw 110" }, Ct)).Troca!.CampoDaEscolha);
    }
}

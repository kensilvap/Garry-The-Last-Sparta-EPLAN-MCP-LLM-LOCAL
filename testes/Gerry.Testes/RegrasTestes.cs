using System.Text.Json;

namespace Gerry.Testes;

public sealed class RegrasTestes
{
    private static ServicoGerry Servico(IEplanGateway? g = null, TimeProvider? r = null) => new(g ?? new EplanSimulado(), new Diagnostico(Padroes.Carregar()), r);
    private static async Task<List<Problema>> Achar(ServicoGerry s, TipoProblema t, string? pagina = null) => (await s.VerificarAsync([t], pagina)).Dados!.Problemas;

    [Theory]
    [InlineData("8", 1)] [InlineData("página 10", 1)] [InlineData("pag. 010", 1)] [InlineData("folha 12", 2)] [InlineData("=PRJ+QF2/12", 1)]
    [InlineData("+QF1/12", 1)] [InlineData("1", 0)] [InlineData("99", 0)] [InlineData("ventilador", 1)] [InlineData("", 0)]
    public async Task Localiza_paginas(string pedido, int quantas) =>
        Assert.Equal(quantas, LocalizadorDePagina.Localizar((await Servico().PaginasAsync(null)).Dados!, pedido).Count);

    [Theory]
    [InlineData(TipoProblema.IdentificacaoRepetida, "=PRJ+QF1-H1")] [InlineData(TipoProblema.SemPeca, "=PRJ+QF1-KM4")]
    [InlineData(TipoProblema.SemDescricao, "=PRJ+QF1-H1")] [InlineData(TipoProblema.AvisoEplan, "=PRJ+QF1-KM3")] [InlineData(TipoProblema.AvisoEplan, "=PRJ+QF1-KM4")]
    [InlineData(TipoProblema.FormularioDesatualizado, "APTA_LISTA_MAT")] [InlineData(TipoProblema.LinhaOuTextoPerdido, "Linha")] [InlineData(TipoProblema.LinhaOuTextoPerdido, "Texto \"???\"")]
    [InlineData(TipoProblema.ObjetoPerdido, "=PRJ+QF1-B7")] [InlineData(TipoProblema.ObjetoPerdido, "=PRJ+QF2-S1")]
    [InlineData(TipoProblema.ForaDoPadrao, "Quadro da folha")] [InlineData(TipoProblema.ForaDoPadrao, "Descrição da página")] [InlineData(TipoProblema.ForaDoPadrao, "Texto \"Sinais\"")] [InlineData(TipoProblema.ForaDoPadrao, "=PRJ+QF2-K1")]
    public async Task Acha_cada_erro_colocado_de_proposito(TipoProblema tipo, string alvo) => Assert.Contains(await Achar(Servico(), tipo), p => p.Alvo == alvo);

    [Fact]
    public async Task Nao_acusa_alem_do_que_foi_colocado()
    {
        var s = Servico();
        var total = (await s.VerificarAsync(null, null)).Dados!.Problemas.GroupBy(p => p.Tipo).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(new Dictionary<TipoProblema, int>
        {
            [TipoProblema.IdentificacaoRepetida] = 1, [TipoProblema.SemPeca] = 1, [TipoProblema.SemDescricao] = 1, [TipoProblema.AvisoEplan] = 2,
            [TipoProblema.FormularioDesatualizado] = 1, [TipoProblema.LinhaOuTextoPerdido] = 3, [TipoProblema.ObjetoPerdido] = 2, [TipoProblema.ForaDoPadrao] = 4,
        }.OrderBy(x => x.Key), total.OrderBy(x => x.Key));
    }

    [Fact]
    public async Task Contato_com_o_nome_da_bobina_nao_e_repeticao() =>
        Assert.DoesNotContain(await Achar(Servico(), TipoProblema.IdentificacaoRepetida), p => p.Alvo.EndsWith("-KM1"));

    [Fact]
    public async Task Sugere_peca_usada_nos_parecidos() => Assert.Equal("SCH.LC1D09", Assert.Single(await Achar(Servico(), TipoProblema.SemPeca)).Correcao!.Depois);

    [Fact]
    public async Task Todas_as_correcoes_automaticas_resolvem_o_problema()
    {
        var s = Servico();
        for (var volta = 0; volta < 40; volta++)
        {
            var p = (await s.VerificarAsync(null, null)).Dados!.Problemas.FirstOrDefault(x => x.Correcao is not null);
            if (p is null) return;
            var valor = p.Correcao!.PrecisaValor ? p.Correcao.Operacao == Operacoes.Renomear ? "=PRJ+QF2-KM9" : "Informado" : null;
            var prop = s.Preparar(p.Id, valor);
            Assert.True(prop.Status == StatusResposta.Ok, p + prop.Mensagem);
            var r = await s.AplicarAsync(prop.Dados!.Codigo);
            Assert.True(r.Status == StatusResposta.Ok, p + r.Mensagem);
        }
        Assert.Fail("Alguma correção não resolve o problema que a originou.");
    }

    private sealed class Relogio : TimeProvider { public DateTimeOffset Agora = DateTimeOffset.UnixEpoch; public override DateTimeOffset GetUtcNow() => Agora; }

    [Fact]
    public async Task Confirmacao_vale_uma_vez_expira_e_preparar_nao_altera()
    {
        var relogio = new Relogio(); var s = Servico(r: relogio);
        var id = Assert.Single(await Achar(s, TipoProblema.SemPeca)).Id;
        var a = s.Preparar(id, null).Dados!.Codigo;
        Assert.Single(await Achar(s, TipoProblema.SemPeca));
        Assert.Equal(StatusResposta.Recusada, (await s.AplicarAsync(a)).Status); // nova verificação cancela a proposta antiga
        var b = s.Preparar(id, null).Dados!.Codigo; relogio.Agora += TimeSpan.FromMinutes(11);
        Assert.Equal(StatusResposta.Recusada, (await s.AplicarAsync(b)).Status);
        var c = s.Preparar(id, null).Dados!.Codigo;
        Assert.Equal(StatusResposta.Ok, (await s.AplicarAsync(c)).Status);
        Assert.Equal(StatusResposta.Recusada, (await s.AplicarAsync(c)).Status);
    }

    [Fact]
    public async Task Nao_renomeia_para_nome_em_uso()
    {
        var s = Servico(); var id = Assert.Single(await Achar(s, TipoProblema.IdentificacaoRepetida)).Id;
        Assert.Contains("já está em uso", (await s.AplicarAsync(s.Preparar(id, "=PRJ+QF1-KM2").Dados!.Codigo)).Mensagem);
    }

    private static ChamadaValidada Validar(string nome, string args, string texto) => ValidadorDeChamada.Validar(new(nome, JsonDocument.Parse(args).RootElement), texto);

    [Fact]
    public void Validador_barra_o_que_o_modelo_nao_pode()
    {
        Assert.False(Validar("aplicar_correcao", """{"codigo":"x"}""", "corrige tudo").Aceita);
        Assert.False(Validar("preparar_correcao", """{"problemaId":"P1"}""", "corrige P1").Aceita);
        Assert.False(Validar("apagar_projeto", "{}", "apaga").Aceita);
        Assert.False(Validar("consultar_dispositivos_pagina", "{}", "quais dispositivos?").Aceita);
        Assert.False(Validar("consultar_dispositivos_pagina", """{"pagina":"1"}""", "o que tem na página 10?").Aceita);
        Assert.Equal("10", Validar("consultar_dispositivos_pagina", """{"pagina":10}""", "o que tem na página 10?").Argumentos["pagina"]);
        var v = Validar("verificar_projeto", """{"tipos":["SemPeca","Inventado","99"],"pagina":"7","extra":1}""", "falta material?");
        Assert.Equal(["SemPeca"], (string[])v.Argumentos["tipos"]!); Assert.Single(v.Argumentos);
    }


    [Theory]
    [InlineData("tem erro na página 10?", "10")] [InlineData("confere a folha =A1+Q1/3.", "=A1+Q1/3")] [InlineData("compare as páginas 10 e a página 11", null)]
    [InlineData("confere o projeto", null)] [InlineData("tem problema com as 10 bombas?", null)]
    public void Pagina_esquecida_pelo_modelo_e_recuperada(string texto, string? pagina) =>
        Assert.Equal(pagina, Validar("verificar_projeto", "{}", texto).Argumentos.GetValueOrDefault("pagina"));

    [Theory]
    [InlineData("verificar_projeto {\"tipos\":[\"SemDescricao\"]}", "verificar_projeto")] [InlineData("`listar_paginas {}`", "listar_paginas")] [InlineData("projeto_ativo", "projeto_ativo")]
    [InlineData("aplicar_correcao {\"codigo\":\"x\"}", null)] [InlineData("Bom dia! Posso usar verificar_projeto para você.", null)] [InlineData("verificar_projeto {quebrado}", null)] [InlineData("Verifique. Chame: verificar_projeto {\"tipos\":[\"SemPeca\"]}", "verificar_projeto")]
    public void Pedido_escrito_como_texto_e_entendido(string conteudo, string? ferramenta) => Assert.Equal(ferramenta, ValidadorDeChamada.PedidoEscrito(conteudo)?.Name);
    [Fact]
    public async Task Sem_EPLAN_aberto_o_conector_real_avisa_sem_travar()
    {
        Assert.SkipWhen(System.Diagnostics.Process.GetProcessesByName("EPLAN").Length > 0, "O EPLAN está aberto.");
        using var g = new EplanRemoto();
        Assert.Equal(Situacoes.EplanFechado, (await g.ObterEstadoAsync(TestContext.Current.CancellationToken)).Situacao);
    }
}

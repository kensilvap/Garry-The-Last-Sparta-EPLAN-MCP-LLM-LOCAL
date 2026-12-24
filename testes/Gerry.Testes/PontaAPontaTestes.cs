using System.Net;
using System.Text;

namespace Gerry.Testes;

/// <summary>Pergunta → modelo (respostas gravadas) → validação → servidor MCP de verdade por stdio → tabela.</summary>
public sealed class PontaAPontaTestes
{
    private sealed class OllamaGravado(string resposta) : HttpMessageHandler
    {
        public string? Enviado;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Enviado = await r.Content!.ReadAsStringAsync(ct);
            return new(HttpStatusCode.OK) { Content = new StringContent(resposta, Encoding.UTF8, "application/json") };
        }
    }

    private static string Chama(string nome, string args) =>
        """{"message":{"role":"assistant","content":"","tool_calls":[{"function":{"name":"NOME","arguments":ARGS}}]},"done":true}""".Replace("NOME", nome).Replace("ARGS", args);
    private static string Servidor => Path.Combine(AppContext.BaseDirectory, "Gerry.ServidorMcp.exe");

    private static async Task<(RespostaGerry R, string? Enviado, Orquestrador O, ClienteMcp C)> Perguntar(string pergunta, string resposta, string modo = "--simulado")
    {
        var gravado = new OllamaGravado(resposta);
        var c = new ClienteMcp(Servidor, modo);
        var o = new Orquestrador(new OllamaCliente(new HttpClient(gravado) { BaseAddress = new("http://teste/") }), c);
        return (await o.PerguntarAsync(pergunta, TestContext.Current.CancellationToken), gravado.Enviado, o, c);
    }

    [Fact]
    public async Task Dispositivos_da_pagina_10_chegam_na_tabela()
    {
        var (r, enviado, _, c) = await Perguntar("Quais dispositivos estão na página 10?", Chama("consultar_dispositivos_pagina", """{"pagina":"10"}"""));
        await using var _c = c;
        Assert.Equal(StatusResposta.Ok, r.Status);
        Assert.Equal("10", r.Argumentos["pagina"]);
        Assert.Equal(["-H1", "-KM1", "-KM2", "-KM3", "-KM4"], r.Dispositivos!.Select(d => d.Identificacao[d.Identificacao.LastIndexOf('-')..]));
        Assert.Contains("consultar_dispositivos_pagina", enviado); Assert.DoesNotContain("aplicar_correcao", enviado);
    }

    [Fact]
    public async Task Pagina_ambigua_oferece_escolha_e_a_escolha_funciona()
    {
        var (r, _, o, c) = await Perguntar("dispositivos da página 12", Chama("consultar_dispositivos_pagina", """{"pagina":"12"}"""));
        await using var _c = c;
        Assert.Equal(StatusResposta.PaginaAmbigua, r.Status);
        Assert.Equal(["=PRJ+QF1/12", "=PRJ+QF2/12"], r.Opcoes!.Select(p => p.Nome).Order());
        var escolhida = await o.ExecutarAsync(r.Ferramenta!, new(r.Argumentos) { ["pagina"] = "=PRJ+QF1/12" }, TestContext.Current.CancellationToken);
        Assert.Equal("=PRJ+QF1-H1", Assert.Single(escolhida.Dispositivos!).Identificacao);
    }

    [Fact]
    public async Task EPLAN_fechado_avisa_em_vez_de_inventar()
    {
        var (r, _, _, c) = await Perguntar("dispositivos da página 10", Chama("consultar_dispositivos_pagina", """{"pagina":"10"}"""), "--simulado-fechado");
        await using var _c = c;
        Assert.Equal(StatusResposta.Indisponivel, r.Status); Assert.Null(r.Dispositivos); Assert.Contains("não está aberto", r.Texto);
    }

    [Fact]
    public async Task Verifica_prepara_e_corrige_pelo_conector()
    {
        var ct = TestContext.Current.CancellationToken;
        var (r, _, o, c) = await Perguntar("tem dispositivo sem material?", Chama("verificar_projeto", """{"tipos":["SemPeca"]}"""));
        await using var _c = c;
        var p = Assert.Single(r.Verificacao!.Problemas);
        var prop = await o.PrepararAsync(p.Id, null, ct);
        Assert.Equal(("(vazio)", "SCH.LC1D09"), (prop.Dados!.Antes, prop.Dados.Depois));
        Assert.True((await o.AplicarAsync(prop.Dados.Codigo, ct)).Dados!.Aplicada);
        Assert.Empty((await o.ExecutarAsync(Ferramentas.Verificar, new() { ["tipos"] = new[] { "SemPeca" } }, ct)).Verificacao!.Problemas);
    }

    [Fact]
    public async Task Ollama_fechado_e_conector_ausente_viram_mensagem()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var c = new ClienteMcp(Servidor, "--simulado");
        var o = new Orquestrador(new OllamaCliente(new HttpClient { BaseAddress = new("http://127.0.0.1:9/"), Timeout = TimeSpan.FromSeconds(5) }), c);
        Assert.Equal(StatusResposta.Indisponivel, (await o.PerguntarAsync("oi", ct)).Status);
        Assert.Equal(StatusResposta.Ok, (await o.ExecutarAsync(Ferramentas.ProjetoAtivo, null, ct)).Status); // botões seguem funcionando
        await using var sem = new ClienteMcp(@"C:\nao-existe\x.exe");
        Assert.Equal(StatusResposta.Erro, (await sem.ChamarAsync<EstadoConexao>(Ferramentas.ProjetoAtivo, null, ct)).Status);
    }

    private sealed class ModeloEmFila(params string[] respostas) : IModeloLocal
    {
        private int _n; public List<List<MensagemIA>> Recebido = [];
        public Task<MensagemIA> ConversarAsync(IEnumerable<MensagemIA> m, IReadOnlyList<FerramentaIA> f, CancellationToken ct = default)
        { Recebido.Add([.. m]); return Task.FromResult(new MensagemIA("assistant", respostas[Math.Min(_n++, respostas.Length - 1)])); }
        public Task<string?> ConferirAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    [Theory]
    [InlineData("o que tem na página 12?")] [InlineData("e na outra?")] [InlineData("tem algo repetido?")] [InlineData("o que é o KM1?")] [InlineData("o que são os itens desta folha?")] [InlineData("apaga a página 10")] [InlineData("bom dia")]
    public async Task Texto_inventado_pelo_modelo_nunca_aparece(string pergunta)
    {
        await using var c = new ClienteMcp(Servidor, "--simulado");
        var r = await new Orquestrador(new ModeloEmFila("A página 12 tem 3 dispositivos: disjuntor, relé e transformador."), c).PerguntarAsync(pergunta, TestContext.Current.CancellationToken);
        Assert.DoesNotContain("transformador", r.Texto); Assert.Null(r.Dispositivos);
    }

    [Fact]
    public async Task Segunda_chance_consulta_e_o_historico_guarda_a_consulta()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var c = new ClienteMcp(Servidor, "--simulado");
        var m = new ModeloEmFila("Tem 3 coisas.", "consultar_dispositivos_pagina {\"pagina\":\"12\"}", "Referência cruzada liga desenhos.");
        var o = new Orquestrador(m, c);
        Assert.Equal(StatusResposta.PaginaAmbigua, (await o.PerguntarAsync("o que tem na página 12?", ct)).Status);
        Assert.EndsWith(RespostaSemConsulta.Aviso, (await o.PerguntarAsync("o que é uma referência cruzada?", ct)).Texto);
        Assert.Equal(["system", "user", "assistant", "tool", "user"], m.Recebido[2].Select(x => x.Role));
        Assert.DoesNotContain(m.Recebido[2], x => x.Content.Contains("3 coisas"));
    }
}

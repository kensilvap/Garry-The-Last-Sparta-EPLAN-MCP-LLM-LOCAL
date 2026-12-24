namespace Gerry.Testes;

/// <summary>Leitor de .epj e as regras aprendidas com um projeto real. Os dados aqui são inventados.</summary>
public sealed class ProjetoExportadoTestes : IDisposable
{
    private readonly string _arquivo = Path.Combine(Path.GetTempPath(), "gerry-" + Guid.NewGuid().ToString("N") + ".epj");
    public void Dispose() => File.Delete(_arquivo);

    private static string Pag(string n, int tipo, string quadro, long data, string dentro = "", string form = "") =>
        $"""<O4 A1="4/{n}" A47="{tipo}"><P11 P11011="??_??@Página {n};" P11015="{form}" P11016="{quadro}" P11024="{data}"/><P49 P1200="PAINEL" P11012="{n}"/>{dentro}</O4>""";
    private static string Disp(string id, string letra, string n, string peca, string principal = "1", string def = "506") =>
        $"""<O17 A1="17/{id}" A182="{principal}" A1381="{def}" A1382="1" A1383="1"><S40x1201 A762="100/100"/><P11 P20011="pt_BR@Bomba; reserva;en_US@Pump;" P20100_1="{peca}"/><P150 P1200="PAINEL" P20013="{letra}" P20014="{n}"/></O17>""";
    private static string Texto(string t) => $"""<O30 A1="30/1" A411="108" A501="50/50" A511="??_??@{t};"><S54x505 A961="L"/></O30>""";

    private async Task<(ProjetoLido P, List<Problema> L)> Ler(params string[] paginas)
    {
        await File.WriteAllTextAsync(_arquivo, $"""<EplanPxfRoot Name="TESTE" Type="Project" Version="2027.0.1"><O76 A1424="EPLAN108" A1426="108"><S54x1432 A961="2.5"/></O76><O14>{string.Concat(paginas)}</O14></EplanPxfRoot>""", TestContext.Current.CancellationToken);
        using var g = new EplanArquivo(_arquivo);
        var p = await g.LerAsync(Leitura.Tudo, ct: TestContext.Current.CancellationToken);
        return (p, new Diagnostico(Padroes.Carregar()).Verificar(p, Enum.GetValues<TipoProblema>()));
    }

    [Fact]
    public async Task Le_nome_descricao_material_e_altura_da_camada()
    {
        var (p, _) = await Ler(Pag("1", 1, "A3", 1790000000, Disp("1", "Q", "1", "DISJ-10A") + Texto("olá")));
        var d = Assert.Single(p.Dispositivos);
        Assert.Equal(("+PAINEL-Q1", "Bomba; reserva", "DISJ-10A", "+PAINEL/1", true), (d.Identificacao, d.Descricao, d.Peca, d.Pagina, d.Principal));
        Assert.Equal(("olá", 2.5), (p.Objetos[0].Texto, p.Objetos[0].AlturaTexto));
        using var g = new EplanArquivo(_arquivo);
        Assert.False((await g.CorrigirAsync(new("renomear", "17/1", "a", "b", false), TestContext.Current.CancellationToken)).Aplicada);
    }

    [Fact]
    public async Task Modelo_escrito_diferente_do_material_e_apontado()
    {
        var (_, l) = await Ler(Pag("1", 1, "A3", 1790000000, Disp("1", "A", "1", "5069-L320ER") + Disp("2", "A", "2", "5069-IB16") + Disp("3", "A", "3", "5069-OB16") + Texto("Controlador 5069-L330ER e 5069-IB16")));
        var x = Assert.Single(l, i => i.Tipo == TipoProblema.ForaDoPadrao);
        Assert.Equal(("5069-L330ER", Gravidade.Alta), (x.Alvo, x.Gravidade));
    }

    [Fact]
    public async Task Quadro_de_outro_projeto_e_lista_antiga_sao_apontados_e_capa_nao()
    {
        var desenhos = Enumerable.Range(1, 8).Select(i => Pag(i.ToString(), 1, "FOLHA_A3_NORTE", 1790175845));
        var (_, l) = await Ler([.. desenhos, Pag("9", 13, "FOLHA_A3", 1790020425, form: "LISTA"), Pag("10", 17, "CAPA_A3", 1790175845)]);
        Assert.Equal("+PAINEL/9", Assert.Single(l, i => i.Alvo == "Quadro da folha").Pagina);
        Assert.Contains("As páginas 9 ", Assert.Single(l, i => i.Alvo == "Listas e relatórios").Descricao);
    }

    [Fact]
    public async Task Desenho_importado_vira_um_aviso_sem_correcao_em_massa()
    {
        var linhas = string.Concat(Enumerable.Range(0, 500).Select(i => $"""<O31 A1="31/{i}" A411="108" A531="10/10" A532="60/10"/>"""));
        var (_, l) = await Ler(Pag("1", 1, "A3", 1790000000, linhas));
        Assert.Null(Assert.Single(l, i => i.Tipo == TipoProblema.LinhaOuTextoPerdido).Correcao);
    }

    [Fact]
    public async Task Descricao_ausente_em_todos_vira_um_resumo()
    {
        var sem = string.Concat(Enumerable.Range(1, 12).Select(i => Disp(i.ToString(), "K", i.ToString(), "RELE").Replace("P20011=\"pt_BR@Bomba; reserva;en_US@Pump;\"", "")));
        var (_, l) = await Ler(Pag("1", 1, "A3", 1790000000, sem));
        Assert.Equal("12 dispositivos K", Assert.Single(l, i => i.Tipo == TipoProblema.SemDescricao).Alvo);
    }

    [Fact]
    public async Task Arquivo_errado_vira_mensagem()
    {
        await File.WriteAllTextAsync(_arquivo, "<outro/>", TestContext.Current.CancellationToken);
        using var g = new EplanArquivo(_arquivo);
        Assert.False((await g.ObterEstadoAsync(TestContext.Current.CancellationToken)).Conectado);
    }

    [Fact]
    public async Task Pelo_conector_com_espaco_no_caminho_e_sem_repetir_pontos_de_ligacao()
    {
        var ct = TestContext.Current.CancellationToken;
        await Ler(Pag("7", 1, "A3", 1790000000, Disp("1", "A", "1", "MODULO") + Disp("2", "A", "1", "", "0", "300") + Disp("3", "X", "1", "", "0", "100") + Disp("4", "X", "1", "BORNE", "0", "100")));
        var pasta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gerry com espaco " + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var copia = Path.Combine(pasta, "meu projeto.epj"); File.Copy(_arquivo, copia);
            await using var c = new ClienteMcp(Path.Combine(AppContext.BaseDirectory, "Gerry.ServidorMcp.exe")) { Arquivo = copia };
            var r = await c.ChamarAsync<List<Dispositivo>>(Ferramentas.DispositivosPagina, new Dictionary<string, object?> { ["pagina"] = "7" }, ct);
            Assert.Equal([("+PAINEL-A1", "MODULO"), ("+PAINEL-X1", "BORNE")], r.Dados!.Select(d => (d.Identificacao, d.Peca)));
        }
        finally { Directory.Delete(pasta, true); }
    }
}

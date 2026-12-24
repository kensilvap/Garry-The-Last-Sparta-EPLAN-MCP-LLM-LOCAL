using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Gerry.Testes;

/// <summary>Executa o script do EPLAN contra a imitação da API.</summary>
public sealed class ScriptEplanTestes : IDisposable
{
    internal const string Bin2027 = @"C:\Program Files\EPLAN\Platform\2027.0.3\Bin";
    internal static string Script(string nome) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Script", nome));
    private static readonly Lazy<Assembly> Compilado = new(() =>
    {
        using var ms = new MemoryStream();
        var r = Compilar([Script("Gerry_EPLAN.cs"), Script("EplanDeMentira.cs")], PlataformaNet()).Emit(ms);
        Assert.True(r.Success, string.Join('\n', r.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return Assembly.Load(ms.ToArray());
    });
    internal static IEnumerable<MetadataReference> PlataformaNet() => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(';')
        .Where(f => { var n = Path.GetFileName(f); return n.StartsWith("System.") || n.StartsWith("Microsoft.Win32") || n is "mscorlib.dll" or "netstandard.dll"; })
        .Select(f => MetadataReference.CreateFromFile(f));
    internal static CSharpCompilation Compilar(string[] fontes, IEnumerable<MetadataReference> refs) =>
        CSharpCompilation.Create("script" + Guid.NewGuid().ToString("N"), fontes.Select(f => CSharpSyntaxTree.ParseText(f)), refs, new(OutputKind.DynamicallyLinkedLibrary));

    private readonly List<string> _arquivos = [];
    private static object? Cenario(string m) => Compilado.Value.GetType("Cenario")!.GetMethod(m)?.Invoke(null, null) ?? Compilado.Value.GetType("Cenario")!.GetProperty(m)?.GetValue(null);

    public ScriptEplanTestes() => Cenario("Montar");

    private JsonElement Pedir(params (string, string)[] campos)
    {
        var pasta = Directory.CreateDirectory(Path.Combine(EplanRemoto.Pasta, "trocas")).FullName;
        var arq = Path.Combine(pasta, "teste-" + Guid.NewGuid().ToString("N") + ".pedido");
        _arquivos.AddRange([arq, Path.ChangeExtension(arq, ".resposta")]);
        File.WriteAllLines(arq, campos.Select(c => c.Item1 + "=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(c.Item2))));
        var ctx = Activator.CreateInstance(Compilado.Value.GetType("Eplan.EplApi.ApplicationFramework.ActionCallingContext")!)!;
        ((Dictionary<string, string>)ctx.GetType().GetField("P")!.GetValue(ctx)!)["PEDIDO"] = arq;
        var t = Compilado.Value.GetType("GerryConsulta")!;
        t.GetMethod("Atender")!.Invoke(Activator.CreateInstance(t), [ctx]);
        Assert.Equal(0, Cenario("TravasAbertas"));
        return JsonDocument.Parse(File.ReadAllText(Path.ChangeExtension(arq, ".resposta"))).RootElement;
    }

    private JsonElement LerTudo() => Pedir(("operacao", "ler"), ("partes", "paginas,dispositivos,objetos,avisos,formularios"), ("pagina", ""));
    private JsonElement Corrigir(string op, string id, string antes, string depois) =>
        Pedir(("operacao", "corrigir"), ("correcao", op), ("id", id), ("antes", antes), ("depois", depois), ("caminhoProjeto", @"C:\P\Teste.elk"));

    [Fact]
    public void Botao_tem_nome_e_carapaca_e_funciona_mesmo_sem_icone()
    {
        var asm = Compilado.Value; var faixa = asm.GetType("Eplan.EplApi.Gui.RibbonBar")!; var botao = asm.GetType("GerryBotao")!;
        var botoes = (System.Collections.IList)faixa.GetField("Botoes")!.GetValue(null)!;
        void Registrar() => botao.GetMethod("Registrar")!.Invoke(Activator.CreateInstance(botao), null);
        Registrar();
        faixa.GetField("SemIcone")!.SetValue(null, true);
        try { Registrar(); } finally { faixa.GetField("SemIcone")!.SetValue(null, false); }
        var (com, sem) = (((string, string, string))botoes[0]!, ((string, string, string?))botoes[1]!);
        Assert.Equal(("Abrir Gerry", "GERRY"), (com.Item1, com.Item2));
        Assert.Equal("svg", System.Xml.Linq.XDocument.Parse(com.Item3).Root!.Name.LocalName);
        Assert.Equal(("Abrir Gerry", "GERRY", null), sem);
    }

    [Fact]
    public void Le_tudo_no_formato_que_o_Gerry_entende()
    {
        var r = LerTudo();
        Assert.Equal("ok", r.GetProperty("status").GetString());
        Assert.Empty(r.GetProperty("falhas").EnumerateArray());
        var pg = r.GetProperty("paginas").Deserialize<List<Pagina>>(JsonGerry.Opcoes)!;
        Assert.Equal(("10", "Comando das bombas", 420.0), (pg[0].Numero, pg[0].Descricao, pg[0].Largura));
        Assert.Null(pg[1].Largura);
        var d = r.GetProperty("dispositivos").Deserialize<List<Dispositivo>>(JsonGerry.Opcoes)!;
        Assert.True(d[0] is { Colocado: true, Principal: true, X: 10, Pagina: "=A1+Q1/10", Categoria: "Coil", Simbolo: "K" });
        Assert.True(d[1] is { Colocado: false, Pagina: "" });
        var o = r.GetProperty("objetos").Deserialize<List<ObjetoGrafico>>(JsonGerry.Opcoes)!;
        Assert.Equal(["Line", "Text", "Arc"], o.Select(x => x.Tipo));
        Assert.Equal("Olá \"mundo\"", o[1].Texto);
        var a = Assert.Single(r.GetProperty("avisos").Deserialize<List<AvisoEplan>>(JsonGerry.Opcoes)!);
        Assert.Equal(("erro", "=A1+Q1-K1", "=A1+Q1/10", "Ligação \"aberta\"\n\\ fim"), (a.Gravidade, a.Objeto, a.Pagina, a.Texto));
        Assert.EndsWith("MD_FRAMES", r.GetProperty("pastaQuadros").GetString());
    }

    [Theory]
    [InlineData("definir_descricao", "Bomba ç 1")] [InlineData("adicionar_peca", "SCH.LC1D09")]
    public void Corrige_e_confere_o_valor_gravado(string op, string valor)
    {
        var id = LerTudo().GetProperty("dispositivos")[0].GetProperty("id").GetString()!;
        var r = Corrigir(op, id, "", valor);
        Assert.Equal("ok", r.GetProperty("status").GetString());
        Assert.Equal(valor, LerTudo().GetProperty("dispositivos")[0].GetProperty(op == "adicionar_peca" ? "peca" : "descricao").GetString());
    }

    [Fact]
    public void Renomeia_troca_quadro_ajusta_letra_e_remove_linha()
    {
        var l = LerTudo();
        string Id(string lista, int i) => l.GetProperty(lista)[i].GetProperty("id").GetString()!;
        Assert.Equal("ok", Corrigir("renomear", Id("dispositivos", 0), "=A1+Q1-K1", "=A1+Q1-K9").GetProperty("status").GetString());
        Assert.Equal("ok", Corrigir("definir_quadro", Id("paginas", 0), "APTA_A3", "NOVO").GetProperty("status").GetString());
        Assert.Equal("ok", Corrigir("descricao_pagina", Id("paginas", 1), "", "Reserva").GetProperty("status").GetString());
        Assert.Equal("ok", Corrigir("altura_texto", Id("objetos", 1), "2.5", "3.5").GetProperty("status").GetString());
        Assert.Equal("ok", Corrigir("remover_objeto", Id("objetos", 0), "Linha", "removido").GetProperty("status").GetString());
        var d = LerTudo();
        Assert.Equal("=A1+Q1-K9", d.GetProperty("dispositivos")[0].GetProperty("identificacao").GetString());
        Assert.Equal(("NOVO", "Reserva"), (d.GetProperty("paginas")[0].GetProperty("quadro").GetString(), d.GetProperty("paginas")[1].GetProperty("descricao").GetString()));
        Assert.Equal(2, d.GetProperty("objetos").GetArrayLength());
        Assert.Equal(3.5, d.GetProperty("objetos")[0].GetProperty("alturaTexto").GetDouble());
    }

    [Fact]
    public void Recusa_se_o_item_ou_o_projeto_mudou()
    {
        var id = LerTudo().GetProperty("dispositivos")[0].GetProperty("id").GetString()!;
        Assert.Equal("recusada", Corrigir("renomear", id, "OUTRO", "X").GetProperty("status").GetString());
        Assert.Equal("recusada", Corrigir("renomear", "nao-existe", "=A1+Q1-K1", "X").GetProperty("status").GetString());
        Cenario("TrocarProjeto");
        Assert.Equal("recusada", Corrigir("renomear", id, "=A1+Q1-K1", "X").GetProperty("status").GetString());
    }

    [Fact]
    public void Desfaz_quando_o_EPLAN_nao_mantem_o_valor()
    {
        var id = LerTudo().GetProperty("dispositivos")[0].GetProperty("id").GetString()!;
        Cenario("Teimosia");
        Assert.Equal("erro", Corrigir("definir_descricao", id, "", "Bomba").GetProperty("status").GetString());
        Assert.Equal(1, Cenario("Desfeitos"));
    }

    private JsonElement Lote(IReadOnlyList<(string Op, string Id, string Antes, string Depois, string Detalhe)> l) =>
        Pedir([("operacao", "corrigir"), ("quantos", l.Count.ToString()), ("caminhoProjeto", @"C:\P\Teste.elk"),
            .. l.SelectMany((c, i) => new[] { ("correcao." + i, c.Op), ("id." + i, c.Id), ("antes." + i, c.Antes), ("depois." + i, c.Depois), ("detalhe." + i, c.Detalhe) })]);

    private List<(string, string, string, string, string)> TrocaDeDisjuntores() => LerTudo().GetProperty("dispositivos").Deserialize<List<Dispositivo>>(JsonGerry.Opcoes)!
        .Where(d => d.Peca.Contains("5SL6")).Select(d => ("trocar_peca", d.Id, d.Peca, "WEG.MDW-C10; ACESSORIO", "WEG.MDW-C10\n1\nSIE.5SL6110-7")).ToList();

    [Fact]
    public void Troca_material_em_lote_mantendo_acessorio_e_quantidade()
    {
        var l = TrocaDeDisjuntores(); Assert.Equal(2, l.Count);
        Assert.Equal("ok", Lote(l).GetProperty("status").GetString());
        Assert.Equal(["ACESSORIO; WEG.MDW-C10", "ACESSORIO; WEG.MDW-C10"], LerTudo().GetProperty("dispositivos").Deserialize<List<Dispositivo>>(JsonGerry.Opcoes)!.Select(d => d.Peca).Where(p => p != ""));
        Assert.Equal("1,2,1,2", Cenario("Quantidades"));
    }

    [Fact]
    public void Se_um_item_do_lote_falha_desfaz_tudo_e_diz_qual()
    {
        var l = TrocaDeDisjuntores(); Cenario("PecaFixa");
        var r = Lote(l);
        Assert.Equal("erro", r.GetProperty("status").GetString()); Assert.Equal(1, Cenario("Desfeitos"));
        Assert.Contains("-F2", r.GetProperty("mensagem").GetString()); Assert.Contains("Todas", r.GetProperty("mensagem").GetString());
    }

    [Fact]
    public void Item_que_mudou_barra_o_lote_antes_de_alterar()
    {
        var l = TrocaDeDisjuntores(); l[1] = l[1] with { Item3 = "OUTRO" };
        Assert.Equal("recusada", Lote(l).GetProperty("status").GetString());
        Assert.DoesNotContain("MDW", LerTudo().GetProperty("dispositivos").GetRawText());
    }

    private List<CampoTexto> Textos(string t) => Pedir(("operacao", "textos"), ("procurar", t), ("onde", "PropriedadesProjeto,Paginas,Dispositivos,TextosDesenho")).GetProperty("campos").Deserialize<List<CampoTexto>>(JsonGerry.Opcoes)!;

    [Fact]
    public void Acha_e_troca_texto_nas_propriedades_sem_perder_idiomas()
    {
        var c = Textos("des-01");
        Assert.Equal(["10013", "40045", "10000", "10901:10"], c.Select(x => x.Propriedade));
        Assert.Equal("10000", Assert.Single(c, x => x.Protegido).Propriedade);
        var r = Lote(c.Where(x => !x.Protegido).Select(x => ("trocar_texto", x.IdAlvo, x.Valor, TrocaDeTexto.Trocar(x.Valor, "DES-01", "DES-02")!, x.Propriedade)).ToList());
        Assert.True(r.GetProperty("status").GetString() == "ok", r.GetRawText());
        Assert.Equal(["DES-02", "pt_BR@Painel DES-02;en_US@Panel DES-02;", "??_??@x DES-02;"], Textos("DES-02").Select(x => x.Valor));
        Assert.Equal("10000", Assert.Single(Textos("DES-01")).Propriedade);
    }

    [Fact]
    public void Troca_texto_do_desenho()
    {
        var c = Assert.Single(Textos("mundo"));
        Assert.Equal((OndeTrocar.TextosDesenho, "=A1+Q1/10"), (c.Onde, c.Pagina));
        Assert.Equal("ok", Lote([("trocar_texto", c.IdAlvo, c.Valor, "pt_BR@Olá \"Brasil\";", "")]).GetProperty("status").GetString());
        Assert.Empty(Textos("mundo")); Assert.Single(Textos("Brasil"));
    }

    [Fact]
    public void Procura_na_base_de_materiais()
    {
        var m = Pedir(("operacao", "materiais"), ("pistas", "MDW\n5SL6")).GetProperty("materiais").Deserialize<List<Material>>(JsonGerry.Opcoes)!;
        Assert.Equal(["WEG.MDW-C10", "SIE.5SL6110-7"], m.Select(x => x.Codigo)); Assert.Equal("Disjuntor 10A", m[0].Descricao);
    }

    [Fact]
    public void Avisa_quando_nao_ha_projeto() { Cenario("SemProjeto"); Assert.Equal("sem_projeto", Pedir(("operacao", "estado")).GetProperty("status").GetString()); }

    public void Dispose() => _arquivos.ForEach(File.Delete);
}

/// <summary>Confere contra o EPLAN instalado. Em computador sem EPLAN, estes testes são pulados.</summary>
public sealed class EplanInstaladoTestes
{
    private static void Exigir() => Assert.SkipUnless(Directory.Exists(ScriptEplanTestes.Bin2027), "EPLAN 2027.0.3 não está instalado.");

    [Fact]
    public void Remote_Client_carrega_no_NET_10()
    {
        Exigir();
        var saida = Console.Out;
        try
        {
            var t = EplanRemoto.Carregar(ScriptEplanTestes.Bin2027).GetType("Eplan.EplApi.RemoteClient.EplanRemoteClient", true)!;
            using var c = (IDisposable)Activator.CreateInstance(t)!;
            Assert.False((bool)t.GetProperty("Connected")!.GetValue(c)!);
        }
        finally { Console.SetOut(saida); }
    }

    [Fact]
    public void Script_compila_com_as_bibliotecas_do_EPLAN()
    {
        Exigir();
        // Sem DataModel, HEServices e EServices: é a limitação do compilador de scripts do EPLAN.
        var refs = Directory.GetFiles(ScriptEplanTestes.Bin2027, "Eplan.EplApi.*Netu.dll")
            .Where(f => !f.Contains("DataModel") && !f.Contains("Services") && !f.Contains("MasterData")).Select(f => MetadataReference.CreateFromFile(f));
        var erros = ScriptEplanTestes.Compilar([ScriptEplanTestes.Script("Gerry_EPLAN.cs")], ScriptEplanTestes.PlataformaNet().Concat(refs))
            .GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(erros.Count == 0, string.Join('\n', erros));
    }

    [Fact]
    public void Nomes_usados_no_script_existem_no_EPLAN()
    {
        Exigir();
        const string D = "Eplan.EplApi.DataModel.", H = "Eplan.EplApi.HEServices.", S = "Eplan.EplApi.EServices.", G = D + "Graphics.", M = "Eplan.EplApi.MasterData.";
        (string Tipo, string Membros)[] usados =
        [
            (D + "LockingStep", "Dispose"), (D + "UndoManager", "CreateUndoStep"), (D + "UndoStep", "SetUndoDescription DoUndo"),
            (D + "Project", "ProjectName ProjectLinkFilePath Pages Properties SmartLock IsValid ToStringIdentifier"), (D + "ProjectPropertyList", "ExistingValues"), (D + "PropertyDefinition", "Id Name Type IsIndexed IsReadOnly IsInternal IsNamePart"), (D + "AnyPropertyId", "AsString"), (D + "PropertyDefinition+PropertyType", "String MultilangString"),
            (M + "MDPartsManagement", "OpenDatabase"), (M + "MDPartsDatabase", "Parts Dispose"), (M + "MDPart", "PartNr Variant Properties"), (M + "MDPartsDatabaseItemPropertyList", "ARTICLE_TYPENR ARTICLE_ORDERNR ARTICLE_DESCR1 ARTICLE_MANUFACTURER"), (D + "Page", "Name Properties PageTypeName PageType Size AllGraphicalPlacements"),
            (D + "PagePropertyList", "PAGE_NOMINATIOMN PAGE_FORMULAR PAGE_FORMPLOT PAGE_LASTMANUMODIFICATIONDATE PAGE_LASTAUTOMODIFICATIONDATE"),
            (D + "Function", "Name Properties IsMainFunction IsPlaced CanHaveArticleData Category SymbolVariant Location Page ArticleReferences AddArticleReference RemoveArticleReference Remove SmartLock IsValid Project ToStringIdentifier"),
            (D + "FunctionPropertyList", "FUNC_TEXT"), (D + "ArticleReference", "Properties Count"), (D + "ArticleReferencePropertyList", "ARTICLEREF_PARTNO"),
            (D + "MasterData.SymbolVariant", "SymbolName"), (D + "DMObjectsFinder", "GetFunctions"), (D + "FunctionsFilter", ""), (D + "StorableObject", "FromStringIdentifier"),
            (D + "PropertyValue", "Set Definition Indexes get_Item ToMultiLangString"), (G + "Line", "StartPoint EndPoint Layer Remove"), (G + "Text", "Contents Height Location"), (G + "GraphicalPlacement", "GetBoundingBox"),
            (H + "SelectionSet", "GetCurrentProject LockProjectByDefault"), (H + "Masterdata", "UpdateProject"),
            (S + "PrjMessagesCollection", "GetPrjMsgEnumerator"), (S + "PrjMessagesEnumerator", "MoveNext CurrentProjectMessage"), (S + "ProjectMessage", "GetId GetText GetCategory GetDone GetObject1"),
        ];
        var net = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var dlls = new[] { net, net.Replace("Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App"), ScriptEplanTestes.Bin2027 }
            .SelectMany(p => Directory.GetFiles(p, "*.dll")).DistinctBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(dlls));
        var asms = new[] { "DataModel", "HEServices", "EServices", "MasterData" }.Select(n => mlc.LoadFromAssemblyPath(Path.Combine(ScriptEplanTestes.Bin2027, $"Eplan.EplApi.{n}Netu.dll"))).ToList();
        var faltam = new List<string>();
        foreach (var (tipo, membros) in usados)
        {
            if (asms.Select(a => a.GetType(tipo)).FirstOrDefault(t => t is not null) is not { } t) { faltam.Add(tipo); continue; }
            var tem = new HashSet<string>();
            for (var c = t; c is not null; c = c.BaseType) tem.UnionWith(c.GetMembers().Select(m => m.Name));
            faltam.AddRange(membros.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(m => !tem.Contains(m)).Select(m => tipo + "." + m));
        }
        Assert.True(faltam.Count == 0, "Não existem: " + string.Join(", ", faltam));
    }
}

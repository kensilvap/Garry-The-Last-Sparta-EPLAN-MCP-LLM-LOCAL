// GERRY — script para carregar no EPLAN (Utilitários > Scripts > Carregar).
//
// Registra duas ações:
//   GERRY           abre a janela da Gerry (é a ação do botão).
//   GERRY_CONSULTA  atende os pedidos da janela: lê o projeto e aplica correções já confirmadas.
//
// O compilador de scripts do EPLAN não aceita "using Eplan.EplApi.DataModel" (erro CS0234).
// Por isso o acesso ao projeto é por reflexão. Os nomes usados aqui são conferidos contra o
// EPLAN instalado pelo teste EplanInstaladoTestes.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.Base;
using Eplan.EplApi.Scripting;

public class GerryBotao
{
    // Texto e desenho do botão, conforme o manual de identidade.
    private const string TextoBotao = "Abrir Gerry";
    private const string Acao = "GERRY";
    private const string Carapaca = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 96 96\"><path fill=\"#38263C\" fill-rule=\"evenodd\" d=\"M54.14 10.38L50.78 10.47L48.87 10.64L44.88 11.3L40.72 12.4L38.01 13.37L35.45 14.46L32.9 15.74L30.66 17.05L28.43 18.51L25.23 20.89L22.68 23.05L20.12 25.51L17.41 28.49L13.53 33.54L9.68 39.45L7.11 44.24L4.57 49.99L2.96 54.46L2.02 57.65L1.23 61.01L0.6 64.52L0.28 67.07L-0.05 71.87L0.03 75.54L0.1 76.34L0.4 77.29L0.8 77.65L2.08 78.33L4.79 79.27L7.99 79.91L12.78 80.32L16.61 80.28L20.92 79.98L24.43 79.92L26.99 80.01L30.5 80.35L27.28 77.29L25.95 75.7L24.73 73.94L23.11 70.75L22.46 68.83L22.13 67.23L21.82 64.84L21.77 62.76L22.14 58.61L22.68 56.05L23.14 54.46L23.9 52.38L24.85 50.31L25.42 49.19L27.58 45.83L30.94 41.68L33.74 38.97L37.85 35.89L41.36 33.96L44.08 32.88L46.63 32.03L48.55 31.54L50.78 31.18L54.62 31.01L56.37 31.08L58.93 31.41L62.44 32.4L65.64 33.79L69.47 36.22L70.75 37.31L72.78 39.29L74.65 41.68L75.57 43.12L76.6 45.04L77.85 48.23L78.35 50.15L78.64 52.22L78.67 55.58L78.28 58.61L77.07 62.44L75.41 65.48L74.59 66.59L72.82 68.56L70.27 70.63L68.35 71.74L67.23 72.21L65 72.92L62.6 73.33L59.09 73.36L57.01 73.02L55.1 72.39L53.34 71.58L51.15 69.95L50.2 68.99L49.31 67.87L48.37 66.28L47.88 64.84L47.64 63.72L47.52 61.48L47.75 59.6L48.18 58.29L48.71 57.17L50.25 55.1L51.26 54.11L53.18 52.96L54.3 52.51L56.37 52.12L57.97 52.25L59.41 52.66L60.53 53.27L61.83 54.46L62.64 55.74L62.92 57.01L62.89 57.97L62.64 58.93L62.13 59.73L61.64 60.22L61.49 60.05L61.51 58.61L61.2 57.49L60.48 56.53L59.25 55.73L57.97 55.46L56.53 55.55L55.42 55.99L54.23 56.85L53.47 57.81L52.82 59.25L52.61 60.21L52.59 61.32L52.77 62.6L53.15 63.72L54.08 65.16L54.66 65.8L55.58 66.61L57.17 67.46L58.77 67.93L60.37 68.06L62.28 67.93L63.24 67.75L65.32 66.97L66.75 66.14L68.19 65.03L69.31 63.87L70.16 62.76L70.94 61.48L71.62 60.05L72.22 58.13L72.46 56.05L72.39 53.66L71.77 50.94L70.8 48.55L69.64 46.63L67.87 44.47L65.32 42.46L63.88 41.61L61.32 40.52L59.57 40.05L57.17 39.74L53.98 39.73L51.26 40.04L49.03 40.54L45.67 41.62L43.28 42.78L40.88 44.21L38.01 46.3L35.39 48.71L33.82 50.47L32.69 51.9L30.45 55.42L29.17 58.29L28.5 60.21L28.04 62.28L27.76 64.84L27.82 67.07L28.2 69.63L28.84 71.87L29.96 74.42L31.39 76.66L32.69 78.25L33.7 79.3L35.93 81.15L37.21 82L39.29 83.12L41.2 83.89L43.28 84.51L46.15 85.03L49.99 85.32L56.37 85.49L60.53 85.41L64.84 85.16L68.67 84.7L70.91 84.23L74.58 83.13L76.98 82.15L79.69 80.7L83.04 78.43L85.76 76.02L87.54 74.1L89.76 71.07L91.19 68.67L92.98 64.84L93.94 62.44L95.05 58.45L95.53 55.58L95.84 51.9L95.71 48.39L95.09 44.24L93.96 40.08L92.66 36.57L91.07 33.22L88.35 28.59L85.6 24.98L82.72 21.91L80.17 19.61L76.5 16.9L72.98 14.83L70.11 13.5L66.12 12.07L62.28 11.14L57.81 10.52L54.3 10.38Z\"/></svg>";

    [DeclareRegister]
    public void Registrar()
    {
        Eplan.EplApi.Gui.RibbonBar faixa = new Eplan.EplApi.Gui.RibbonBar();
        Eplan.EplApi.Gui.RibbonIcon icone = null;
        // Sem o desenho o botão ainda serve: um problema no ícone não pode impedir o registro.
        try { icone = faixa.AddIcon(Carapaca); } catch { }
        if (icone != null) faixa.AddCommand(TextoBotao, Acao, icone); else faixa.AddCommand(TextoBotao, Acao);
    }

    [DeclareUnregister]
    public void Remover() { new Eplan.EplApi.Gui.RibbonBar().RemoveCommand(Acao); }

    [DeclareAction(Acao)]
    public void Abrir()
    {
        try
        {
            string registro = Path.Combine(GerryConsulta.Pasta, "instalacao.txt");
            string programa = File.Exists(registro) ? File.ReadAllText(registro, Encoding.UTF8).Trim() : "";
            if (programa.Length == 0 || !File.Exists(programa))
            {
                MessageBox.Show("Não encontrei o programa da Gerry neste computador.\r\n\r\nAbra a Gerry uma vez pelo atalho e clique no botão de novo.",
                    "Gerry", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            // Se a Gerry já estiver aberta, o próprio programa traz a janela para a frente.
            // O número identifica ESTE EPLAN, para a Gerry não se conectar a outro.
            ProcessStartInfo inicio = new ProcessStartInfo(programa, "--eplan-pid " + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture));
            inicio.UseShellExecute = false;
            inicio.WorkingDirectory = Path.GetDirectoryName(programa);
            Process.Start(inicio);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Não foi possível abrir a Gerry.\r\n\r\n" + ex.Message, "Gerry", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}

public class GerryConsulta
{
    public const int VersaoProtocolo = 2;

    // Fora de AppData de propósito: o EPLAN 2027 ignora em silêncio arquivos passados de lá.
    public static string Pasta
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gerry"); }
    }

    private List<string> _falhas = new List<string>();

    [DeclareAction("GERRY_CONSULTA")]
    public void Atender(ActionCallingContext contexto)
    {
        string arquivo = "";
        contexto.GetParameter("PEDIDO", ref arquivo);
        string trocas = Path.GetFullPath(Path.Combine(Pasta, "trocas")) + Path.DirectorySeparatorChar;
        // Só atende pedidos da pasta da Gerry.
        if (string.IsNullOrEmpty(arquivo) || !Path.GetFullPath(arquivo).StartsWith(trocas, StringComparison.OrdinalIgnoreCase) || !File.Exists(arquivo)) return;

        Dictionary<string, object> r = new Dictionary<string, object>();
        r["protocolo"] = VersaoProtocolo;
        try
        {
            Dictionary<string, string> pedido = LerPedido(arquivo);
            string op = Valor(pedido, "operacao");
            r["processoId"] = Process.GetCurrentProcess().Id;
            r["versaoEplan"] = Versao();
            Executar(op, pedido, r);
        }
        catch (Exception ex)
        {
            r["status"] = "erro";
            r["mensagem"] = Achatar(ex);
        }
        r["falhas"] = _falhas;
        string destino = Path.ChangeExtension(arquivo, ".resposta");
        string temporario = destino + ".tmp";
        File.WriteAllText(temporario, Json(r), new UTF8Encoding(false));
        File.Move(temporario, destino);
    }

    private void Executar(string op, Dictionary<string, string> pedido, Dictionary<string, object> r)
    {
        Type tipoTrava = Tipo("Eplan.EplApi.DataModel.LockingStep");
        object trava = Activator.CreateInstance(tipoTrava);
        try
        {
            object projeto = ProjetoAtual();
            if (projeto == null) { r["status"] = "sem_projeto"; r["mensagem"] = "Nenhum projeto está selecionado no EPLAN."; return; }
            r["projeto"] = Texto(projeto, "ProjectName");
            r["caminhoProjeto"] = Texto(projeto, "ProjectLinkFilePath");
            r["status"] = "ok";
            if (op == "estado") return;
            if (op == "ler") { Ler(projeto, pedido, r); return; }
            if (op == "corrigir") { Corrigir(projeto, pedido, r); return; }
            if (op == "textos") { Textos(projeto, pedido, r); return; }
            if (op == "materiais") { Materiais(pedido, r); return; }
            r["status"] = "erro"; r["mensagem"] = "Pedido desconhecido: " + op;
        }
        finally { Descartar(trava); }
    }

    // ---------------------------------------------------------------- leitura

    private void Ler(object projeto, Dictionary<string, string> pedido, Dictionary<string, object> r)
    {
        List<string> partes = new List<string>(Valor(pedido, "partes").Split(','));
        string so = Valor(pedido, "pagina");
        object buscador = Activator.CreateInstance(Tipo("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[] { projeto });
        try
        {
            List<object> paginas = new List<object>();
            foreach (object pg in (IEnumerable)Ler(projeto, "Pages")) paginas.Add(pg);

            List<object> saida = new List<object>();
            foreach (object pg in paginas) saida.Add(LerPagina(pg));
            r["paginas"] = saida;

            if (partes.Contains("dispositivos")) r["dispositivos"] = LerDispositivos(buscador, so);
            if (partes.Contains("objetos")) r["objetos"] = LerObjetos(paginas, so);
            if (partes.Contains("avisos")) r["avisos"] = LerAvisos(projeto);
            if (partes.Contains("formularios"))
            {
                r["pastaFormularios"] = PathMap.SubstitutePath("$(MD_FORMS)");
                r["pastaQuadros"] = PathMap.SubstitutePath("$(MD_FRAMES)");
            }
        }
        finally { Descartar(buscador); }
    }

    private Dictionary<string, object> LerPagina(object pg)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        string nome = Texto(pg, "Name");
        object props = Ler(pg, "Properties");
        d["id"] = Id(pg);
        d["nome"] = nome;
        int barra = nome.LastIndexOf('/');
        d["numero"] = barra >= 0 ? nome.Substring(barra + 1) : nome;
        d["descricao"] = Idioma(Texto(props, "PAGE_NOMINATIOMN"));
        d["tipo"] = Texto(pg, "PageTypeName");
        d["tipoNumero"] = Convert.ToInt32(Ler(pg, "PageType"), CultureInfo.InvariantCulture);
        d["formulario"] = Texto(props, "PAGE_FORMULAR");
        d["quadro"] = Texto(props, "PAGE_FORMPLOT");
        string manual = Data(Texto(props, "PAGE_LASTMANUMODIFICATIONDATE")), automatica = Data(Texto(props, "PAGE_LASTAUTOMODIFICATIONDATE"));
        string alterada = string.CompareOrdinal(manual, automatica) >= 0 ? manual : automatica;
        d["alteradaEm"] = alterada.Length == 0 ? null : alterada;
        // Página sem quadro não tem tamanho: o EPLAN lança erro, e isso não é uma falha de leitura.
        try { object t = Ler(pg, "Size"); d["largura"] = Numero(t, "X"); d["altura"] = Numero(t, "Y"); } catch { }
        return d;
    }

    private List<object> LerDispositivos(object buscador, string so)
    {
        Type tipoFiltro = Tipo("Eplan.EplApi.DataModel.FunctionsFilter");
        MethodInfo buscar = buscador.GetType().GetMethod("GetFunctions", new Type[] { tipoFiltro });
        List<object> saida = new List<object>();
        int semLeitura = 0;
        foreach (object f in (IEnumerable)buscar.Invoke(buscador, new object[] { Activator.CreateInstance(tipoFiltro) }))
        {
            try
            {
                object pg = null;
                try { pg = Ler(f, "Page"); } catch { }
                string pagina = pg == null ? "" : Texto(pg, "Name");
                if (so.Length > 0 && pagina != so) continue;
                object props = Ler(f, "Properties");
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["id"] = Id(f);
                d["identificacao"] = Texto(f, "Name");
                d["descricao"] = Idioma(Texto(props, "FUNC_TEXT"));
                d["peca"] = Pecas(f);
                d["pagina"] = pagina;
                d["principal"] = Ler(f, "IsMainFunction");
                d["colocado"] = Ler(f, "IsPlaced");
                bool pode = false; try { pode = (bool)Ler(f, "CanHaveArticleData"); } catch { }
                d["podeTerPeca"] = pode;
                d["categoria"] = Texto(f, "Category");
                string simbolo = ""; try { simbolo = Texto(Ler(f, "SymbolVariant"), "SymbolName"); } catch { }
                d["simbolo"] = simbolo;
                if (pg != null) try { object ponto = Ler(f, "Location"); d["x"] = Numero(ponto, "X"); d["y"] = Numero(ponto, "Y"); } catch { }
                saida.Add(d);
            }
            catch (Exception ex) { if (semLeitura++ == 0) _falhas.Add("Dispositivo não lido: " + Achatar(ex)); }
        }
        if (semLeitura > 1) _falhas.Add("Total de dispositivos não lidos: " + semLeitura);
        return saida;
    }

    private static string CodigoDaPeca(object a) { return Texto(Ler(a, "Properties"), "ARTICLEREF_PARTNO"); }

    private static string Pecas(object f)
    {
        List<string> nomes = new List<string>();
        try
        {
            foreach (object a in (IEnumerable)Ler(f, "ArticleReferences"))
            {
                string n = CodigoDaPeca(a);
                if (n.Length > 0) nomes.Add(n);
            }
        }
        catch { }
        return string.Join("; ", nomes.ToArray());
    }

    private List<object> LerObjetos(List<object> paginas, string so)
    {
        Type linha = Tipo("Eplan.EplApi.DataModel.Graphics.Line"), texto = Tipo("Eplan.EplApi.DataModel.Graphics.Text");
        List<object> saida = new List<object>();
        int semLeitura = 0;
        foreach (object pg in paginas)
        {
            string pagina = Texto(pg, "Name");
            if (so.Length > 0 && pagina != so) continue;
            // Desenho importado de fabricante pode ter dezenas de milhares de linhas; ler uma a uma travaria o EPLAN.
            List<object> itens = new List<object>();
            int linhas = 0;
            foreach (object o in (IEnumerable)Ler(pg, "AllGraphicalPlacements")) { itens.Add(o); if (linha.IsInstanceOfType(o)) linhas++; }
            bool pesada = linhas > 2000;
            if (pesada) _falhas.Add("A página " + pagina + " tem " + linhas + " linhas (desenho importado). Conferi só os textos dela.");
            foreach (object o in itens)
            {
                if (pesada && !texto.IsInstanceOfType(o)) continue;
                try
                {
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    d["id"] = Id(o);
                    d["pagina"] = pagina;
                    string camada = ""; try { camada = Texto(Ler(o, "Layer"), "Name"); } catch { }
                    d["camada"] = camada;
                    if (linha.IsInstanceOfType(o))
                    {
                        d["tipo"] = "Line";
                        Ponto(d, Ler(o, "StartPoint"), "1"); Ponto(d, Ler(o, "EndPoint"), "2");
                    }
                    else if (texto.IsInstanceOfType(o))
                    {
                        d["tipo"] = "Text";
                        object p = Ler(o, "Location");
                        Ponto(d, p, "1"); Ponto(d, p, "2");
                        object conteudo = Ler(o, "Contents");
                        d["texto"] = conteudo == null ? "" : Idioma((string)Chamar(conteudo, "GetAsString"));
                        d["alturaTexto"] = Convert.ToDouble(Ler(o, "Height"), CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        d["tipo"] = o.GetType().Name;
                        Array caixa = (Array)Chamar(o, "GetBoundingBox");
                        if (caixa == null || caixa.Length < 2) continue;
                        Ponto(d, caixa.GetValue(0), "1"); Ponto(d, caixa.GetValue(1), "2");
                    }
                    saida.Add(d);
                }
                catch (Exception ex) { if (semLeitura++ == 0) _falhas.Add("Desenho não lido em " + pagina + ": " + Achatar(ex)); }
            }
        }
        if (semLeitura > 1) _falhas.Add("Total de desenhos não lidos: " + semLeitura);
        return saida;
    }

    private List<object> LerAvisos(object projeto)
    {
        List<object> saida = new List<object>();
        try
        {
            object colecao = Activator.CreateInstance(Tipo("Eplan.EplApi.EServices.PrjMessagesCollection"), new object[] { projeto });
            object cursor = Chamar(colecao, "GetPrjMsgEnumerator");
            while ((bool)Chamar(cursor, "MoveNext"))
            {
                object m = Ler(cursor, "CurrentProjectMessage");
                if (m == null) continue;
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["numero"] = Chamar(m, "GetId");
                d["texto"] = Convert.ToString(Chamar(m, "GetText"));
                string g = Convert.ToString(Chamar(m, "GetCategory")).ToLowerInvariant();
                d["gravidade"] = g.Contains("error") ? "erro" : g.Contains("warn") ? "aviso" : "nota";
                d["resolvido"] = Chamar(m, "GetDone");
                string pagina = "", objeto = "";
                try
                {
                    object alvo = Chamar(m, "GetObject1");
                    if (alvo != null)
                    {
                        if (Propriedade(alvo.GetType(), "PageType") != null) pagina = Texto(alvo, "Name");
                        else
                        {
                            if (Propriedade(alvo.GetType(), "IsMainFunction") != null) objeto = Texto(alvo, "Name");
                            object pg = Ler(alvo, "Page");
                            if (pg != null) pagina = Texto(pg, "Name");
                        }
                    }
                }
                catch { }
                d["pagina"] = pagina; d["objeto"] = objeto;
                saida.Add(d);
            }
        }
        catch (Exception ex) { _falhas.Add("Avisos do EPLAN não lidos: " + Achatar(ex)); }
        return saida;
    }

    // --------------------------------------------------------------- correção

    // Um pedido traz um item ou uma lista. Primeiro confere todos; depois altera todos em um passo só.
    // Se um falhar, todos voltam: a pessoa nunca fica com uma troca pela metade.
    private void Corrigir(object projeto, Dictionary<string, string> pedido, Dictionary<string, object> r)
    {
        if (Valor(pedido, "caminhoProjeto") != Texto(projeto, "ProjectLinkFilePath"))
        { r["status"] = "recusada"; r["mensagem"] = "O projeto selecionado no EPLAN não é mais o mesmo da verificação. Nada foi alterado."; return; }

        if (Valor(pedido, "correcao") == "atualizar_formularios")
        {
            object md = Activator.CreateInstance(Tipo("Eplan.EplApi.HEServices.Masterdata"));
            try { Metodo(md.GetType(), "UpdateProject", "Project").Invoke(md, new object[] { projeto }); }
            finally { Descartar(md); }
            r["mensagem"] = "Modelos do projeto atualizados."; r["valorLido"] = Valor(pedido, "depois");
            return;
        }

        bool lista = Valor(pedido, "quantos").Length > 0;
        int quantos = lista ? int.Parse(Valor(pedido, "quantos"), CultureInfo.InvariantCulture) : 1;
        List<Item> itens = new List<Item>();
        for (int i = 0; i < quantos; i++)
        {
            string s = lista ? "." + i.ToString(CultureInfo.InvariantCulture) : "";
            Item it = new Item();
            it.Correcao = Valor(pedido, "correcao" + s); it.Antes = Valor(pedido, "antes" + s); it.Depois = Valor(pedido, "depois" + s); it.Detalhe = Valor(pedido, "detalhe" + s);
            it.Alvo = Metodo(Tipo("Eplan.EplApi.DataModel.StorableObject"), "FromStringIdentifier", "String").Invoke(null, new object[] { Valor(pedido, "id" + s) });
            if (it.Alvo == null || !(bool)Ler(it.Alvo, "IsValid") || Texto(EhProjeto(it.Alvo) ? it.Alvo : Ler(it.Alvo, "Project"), "ProjectLinkFilePath") != Texto(projeto, "ProjectLinkFilePath"))
            { r["status"] = "recusada"; r["mensagem"] = "O item não existe mais no projeto. Nada foi alterado."; return; }
            string atual = it.Correcao == "remover_objeto" ? it.Antes : ValorAtual(it);
            if (atual != it.Antes)
            { r["status"] = "recusada"; r["mensagem"] = "O item mudou depois da verificação. Nada foi alterado; faça o pedido de novo." + Nome(it.Alvo); r["valorLido"] = atual; return; }
            itens.Add(it);
        }

        // Com este passo, a pessoa desfaz tudo pelo próprio EPLAN (Ctrl+Z).
        object gerente = Activator.CreateInstance(Tipo("Eplan.EplApi.DataModel.UndoManager"));
        object passo = Chamar(gerente, "CreateUndoStep");
        Item vez = null;
        try
        {
            Metodo(passo.GetType(), "SetUndoDescription", "String").Invoke(passo, new object[] { "Gerry: correção confirmada" });
            foreach (Item it in itens)
            {
                vez = it;
                Chamar(it.Alvo, "SmartLock");
                if (it.Correcao == "remover_objeto") { Chamar(it.Alvo, "Remove"); continue; }
                Aplicar(it);
                string lido = ValorAtual(it);
                r["valorLido"] = lido;
                if (Comparavel(it.Correcao, lido) != Comparavel(it.Correcao, it.Depois)) throw new Exception("O EPLAN não manteve o novo valor (ficou \"" + lido + "\").");
            }
            r["mensagem"] = quantos == 1 ? "Correção aplicada no EPLAN." : quantos + " trocas feitas no EPLAN. Um Ctrl+Z desfaz todas.";
        }
        catch (Exception ex)
        {
            string desfeito = quantos == 1 ? "A alteração foi desfeita." : "Todas as alterações deste pedido foram desfeitas.";
            try { Metodo(passo.GetType(), "DoUndo").Invoke(passo, null); } catch { desfeito = "ATENÇÃO: não consegui desfazer; confira os itens no EPLAN."; }
            r["status"] = "erro"; r["mensagem"] = Achatar(ex) + (vez == null ? "" : Nome(vez.Alvo)) + " " + desfeito;
        }
        finally { Descartar(passo); Descartar(gerente); }
    }

    private class Item { public object Alvo; public string Correcao, Antes, Depois, Detalhe; }
    private static bool EhProjeto(object o) { return Tipo("Eplan.EplApi.DataModel.Project").IsInstanceOfType(o); }
    private static string Nome(object alvo) { string n = Texto(alvo, "Name"); return n.Length > 0 ? " Item: " + n + "." : ""; }

    // A ordem dos materiais e dos idiomas pode mudar ao gravar; o conteúdo não.
    private static string Comparavel(string correcao, string v)
    {
        if (correcao == "trocar_texto" && v.IndexOf('@') < 0) v = "??_??@" + v;
        if (correcao != "trocar_texto" && correcao != "trocar_peca") return v;
        List<string> p = new List<string>();
        foreach (string x in v.Split(';')) if (x.Trim().Length > 0) p.Add(x.Trim());
        p.Sort(StringComparer.Ordinal);
        return string.Join(";", p.ToArray());
    }

    private static string ValorAtual(Item it)
    {
        object alvo = it.Alvo;
        switch (it.Correcao)
        {
            case "definir_descricao": return Idioma(Texto(Ler(alvo, "Properties"), "FUNC_TEXT"));
            case "adicionar_peca": case "trocar_peca": return Pecas(alvo);
            case "trocar_texto": return Bruto(Campo(alvo, it.Detalhe));
            case "renomear": return Texto(alvo, "Name");
            case "descricao_pagina": return Idioma(Texto(Ler(alvo, "Properties"), "PAGE_NOMINATIOMN"));
            case "definir_quadro": return Texto(Ler(alvo, "Properties"), "PAGE_FORMPLOT");
            case "altura_texto": return Convert.ToDouble(Ler(alvo, "Height"), CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture);
        }
        throw new Exception("Correção desconhecida: " + it.Correcao);
    }

    private static void Aplicar(Item it)
    {
        object alvo = it.Alvo; string valor = it.Depois;
        switch (it.Correcao)
        {
            case "definir_descricao": DefinirPropriedade(alvo, "FUNC_TEXT", valor); return;
            case "descricao_pagina": DefinirPropriedade(alvo, "PAGE_NOMINATIOMN", valor); return;
            case "definir_quadro": DefinirPropriedade(alvo, "PAGE_FORMPLOT", valor); return;
            case "adicionar_peca": Metodo(alvo.GetType(), "AddArticleReference", "String").Invoke(alvo, new object[] { valor }); return;
            case "trocar_peca": TrocarPeca(alvo, it.Detalhe.Split('\n')); return;
            case "trocar_texto": GravarTexto(alvo, it.Detalhe, valor); return;
            case "renomear": Gravavel(alvo.GetType(), "Name").SetValue(alvo, valor, null); return;
            case "altura_texto": Gravavel(alvo.GetType(), "Height").SetValue(alvo, double.Parse(valor, CultureInfo.InvariantCulture), null); return;
        }
        throw new Exception("Correção desconhecida: " + it.Correcao);
    }

    // d = novo, variante, antigo, antigo... Retirar e incluir de novo (com limpeza) evita que fabricante e
    // descrição do material antigo fiquem guardados no dispositivo. A quantidade é mantida.
    private static void TrocarPeca(object alvo, string[] d)
    {
        for (int i = 2; i < d.Length; i++)
            for (int volta = 0; volta < 100; volta++)
            {
                object velho = null;
                foreach (object a in (IEnumerable)Ler(alvo, "ArticleReferences"))
                    if (string.Equals(CodigoDaPeca(a), d[i], StringComparison.OrdinalIgnoreCase)) { velho = a; break; }
                if (velho == null) break;
                uint quantidade = (uint)Math.Max(1, Convert.ToInt32(Ler(velho, "Count"), CultureInfo.InvariantCulture));
                Metodo(alvo.GetType(), "RemoveArticleReference", "ArticleReference").Invoke(alvo, new object[] { velho });
                Metodo(alvo.GetType(), "AddArticleReference", "String", "String", "UInt32", "Boolean").Invoke(alvo, new object[] { d[0], d[1], quantidade, true });
            }
    }

    // ---------------------------------------------------- textos e materiais

    // Lugares graváveis: "" = conteúdo de um texto do desenho; FUNC_TEXT = descrição do dispositivo;
    // "40045" ou "10901:10" = propriedade de projeto ou página, com o índice depois dos dois pontos.
    private static object Campo(object alvo, string chave)
    {
        if (chave.Length == 0) return Ler(alvo, "Contents");
        if (chave == "FUNC_TEXT") return Ler(Ler(alvo, "Properties"), chave);
        foreach (KeyValuePair<string, object> c in Propriedades(alvo)) if (c.Key == chave) return c.Value;
        throw new Exception("A propriedade " + chave + " não existe mais.");
    }

    private static Dictionary<string, object> Propriedades(object alvo)
    {
        Dictionary<string, object> saida = new Dictionary<string, object>();
        foreach (object pv in (IEnumerable)Ler(Ler(alvo, "Properties"), "ExistingValues"))
        {
            try
            {
                object def = Ler(pv, "Definition");
                string tipo = Texto(def, "Type");
                if (tipo != "String" && tipo != "MultilangString") continue;
                string id = Texto(Ler(def, "Id"), "AsString");
                if (!(bool)Ler(def, "IsIndexed")) { saida[id] = pv; continue; }
                MethodInfo item = Metodo(pv.GetType(), "get_Item", "Int32");
                foreach (int n in (int[])Ler(pv, "Indexes")) saida[id + ":" + n.ToString(CultureInfo.InvariantCulture)] = item.Invoke(pv, new object[] { n });
            }
            catch { } // propriedade sem licença ou sem definição: não é da pessoa
        }
        return saida;
    }

    // O texto como o EPLAN guarda, com todos os idiomas.
    private static string Bruto(object v)
    {
        if (v == null) return "";
        MultiLangString m = v as MultiLangString;
        if (m != null) return m.GetAsString() ?? "";
        try
        {
            if (Texto(Ler(v, "Definition"), "Type") == "MultilangString") return ((MultiLangString)Chamar(v, "ToMultiLangString")).GetAsString() ?? "";
            return v.ToString() ?? "";
        }
        catch { return ""; } // propriedade vazia
    }

    private static void GravarTexto(object alvo, string chave, string valor)
    {
        MultiLangString m = new MultiLangString();
        m.SetAsString(valor);
        if (chave.Length == 0) { Gravavel(alvo.GetType(), "Contents").SetValue(alvo, m, null); return; }
        object pv = Campo(alvo, chave);
        if (Texto(Ler(pv, "Definition"), "Type") == "MultilangString") Metodo(pv.GetType(), "Set", "MultiLangString").Invoke(pv, new object[] { m });
        else Metodo(pv.GetType(), "Set", "String").Invoke(pv, new object[] { valor });
    }

    private void Textos(object projeto, Dictionary<string, string> pedido, Dictionary<string, object> r)
    {
        string procurar = Valor(pedido, "procurar");
        List<string> onde = new List<string>(Valor(pedido, "onde").Split(','));
        List<object> saida = new List<object>();
        int semLeitura = 0;
        if (onde.Contains("PropriedadesProjeto")) TextosDe(saida, projeto, "PropriedadesProjeto", "", procurar);
        if (onde.Contains("Paginas") || onde.Contains("TextosDesenho"))
        {
            Type texto = Tipo("Eplan.EplApi.DataModel.Graphics.Text");
            foreach (object pg in (IEnumerable)Ler(projeto, "Pages"))
            {
                string pagina = Texto(pg, "Name");
                if (onde.Contains("Paginas")) TextosDe(saida, pg, "Paginas", pagina, procurar);
                if (!onde.Contains("TextosDesenho")) continue;
                foreach (object o in (IEnumerable)Ler(pg, "AllGraphicalPlacements"))
                {
                    if (!texto.IsInstanceOfType(o)) continue;
                    try { Achado(saida, o, "TextosDesenho", "Texto", pagina, "", "Texto", Bruto(Ler(o, "Contents")), false, procurar); }
                    catch (Exception ex) { if (semLeitura++ == 0) _falhas.Add("Texto não lido em " + pagina + ": " + Achatar(ex)); }
                }
            }
        }
        if (onde.Contains("Dispositivos"))
        {
            object buscador = Activator.CreateInstance(Tipo("Eplan.EplApi.DataModel.DMObjectsFinder"), new object[] { projeto });
            Type tipoFiltro = Tipo("Eplan.EplApi.DataModel.FunctionsFilter");
            try
            {
                foreach (object f in (IEnumerable)buscador.GetType().GetMethod("GetFunctions", new Type[] { tipoFiltro }).Invoke(buscador, new object[] { Activator.CreateInstance(tipoFiltro) }))
                {
                    try
                    {
                        string bruto = Bruto(Ler(Ler(f, "Properties"), "FUNC_TEXT"));
                        if (bruto.IndexOf(procurar, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string pagina = ""; try { object pg = Ler(f, "Page"); if (pg != null) pagina = Texto(pg, "Name"); } catch { }
                        Achado(saida, f, "Dispositivos", Texto(f, "Name"), pagina, "FUNC_TEXT", "Descrição", bruto, false, procurar);
                    }
                    catch (Exception ex) { if (semLeitura++ == 0) _falhas.Add("Dispositivo não lido: " + Achatar(ex)); }
                }
            }
            finally { Descartar(buscador); }
        }
        r["campos"] = saida;
    }

    private static void TextosDe(List<object> saida, object alvo, string onde, string nome, string procurar)
    {
        foreach (KeyValuePair<string, object> c in Propriedades(alvo))
        {
            string bruto = Bruto(c.Value);
            if (bruto.IndexOf(procurar, StringComparison.OrdinalIgnoreCase) < 0) continue;
            object def = Ler(c.Value, "Definition");
            int dois = c.Key.IndexOf(':');
            bool protegido = true;
            try { protegido = (bool)Ler(def, "IsReadOnly") || (bool)Ler(def, "IsInternal") || (bool)Ler(def, "IsNamePart"); } catch { }
            Achado(saida, alvo, onde, nome, "", c.Key, Texto(def, "Name") + (dois > 0 ? " " + c.Key.Substring(dois + 1) : ""), bruto, protegido, procurar);
        }
    }

    private static void Achado(List<object> saida, object alvo, string onde, string nome, string pagina, string chave, string campo, string bruto, bool protegido, string procurar)
    {
        if (bruto.IndexOf(procurar, StringComparison.OrdinalIgnoreCase) < 0) return;
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["idAlvo"] = Id(alvo); d["onde"] = onde; d["alvo"] = nome; d["pagina"] = pagina;
        d["propriedade"] = chave; d["nome"] = campo; d["valor"] = bruto; d["protegido"] = protegido;
        saida.Add(d);
    }

    // Procura na base de materiais ligada ao EPLAN. A escolha fina é feita pelo programa da Gerry.
    private void Materiais(Dictionary<string, string> pedido, Dictionary<string, object> r)
    {
        string[] pistas = Valor(pedido, "pistas").Split('\n');
        List<object> saida = new List<object>();
        object banco = Chamar(Activator.CreateInstance(Tipo("Eplan.EplApi.MasterData.MDPartsManagement")), "OpenDatabase");
        if (banco == null) throw new Exception("O EPLAN não abriu a base de materiais.");
        Stopwatch relogio = Stopwatch.StartNew();
        try
        {
            foreach (object m in (IEnumerable)Ler(banco, "Parts"))
            {
                if (saida.Count >= 3000 || relogio.Elapsed.TotalSeconds > 90) { _falhas.Add("a base de materiais é grande e só olhei uma parte. Escreva o código mais completo."); break; }
                string codigo = Texto(m, "PartNr");
                object props = Ler(m, "Properties");
                string tipo = Texto(props, "ARTICLE_TYPENR"), numero = Texto(props, "ARTICLE_ORDERNR"), descricao = Idioma(Texto(props, "ARTICLE_DESCR1"));
                string tudo = SoLetrasENumeros(codigo + tipo + numero + descricao);
                bool serve = false;
                foreach (string p in pistas) if (p.Length > 0 && tudo.IndexOf(p, StringComparison.Ordinal) >= 0) serve = true;
                if (!serve) continue;
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["codigo"] = codigo; d["variante"] = Texto(m, "Variant"); d["descricao"] = descricao;
                d["fabricante"] = Texto(props, "ARTICLE_MANUFACTURER"); d["tipo"] = tipo; d["pedido"] = numero;
                saida.Add(d);
            }
        }
        finally { Descartar(banco); }
        r["materiais"] = saida;
    }

    private static string SoLetrasENumeros(string s)
    {
        StringBuilder b = new StringBuilder();
        foreach (char c in s.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) b.Append(char.ToUpperInvariant(c));
        return b.ToString();
    }

    private static void DefinirPropriedade(object alvo, string nome, string valor)
    {
        object pv = Ler(Ler(alvo, "Properties"), nome);
        Metodo(pv.GetType(), "Set", "String").Invoke(pv, new object[] { valor });
    }

    // ---------------------------------------------------------------- reflexão

    private static object ProjetoAtual()
    {
        object s = Activator.CreateInstance(Tipo("Eplan.EplApi.HEServices.SelectionSet"));
        Gravavel(s.GetType(), "LockProjectByDefault").SetValue(s, false, null);
        return Metodo(s.GetType(), "GetCurrentProject", "Boolean").Invoke(s, new object[] { false });
    }

    private static Type Tipo(string nome)
    {
        foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
        {
            try { Type t = a.GetType(nome); if (t != null) return t; } catch { }
        }
        foreach (string dll in new string[] { "Eplan.EplApi.DataModelNetu", "Eplan.EplApi.HEServicesNetu", "Eplan.EplApi.EServicesNetu", "Eplan.EplApi.MasterDataNetu" })
        {
            try { Type t = Assembly.Load(dll).GetType(nome); if (t != null) return t; } catch { }
        }
        throw new Exception("O EPLAN não ofereceu o recurso " + nome + ".");
    }

    // Procura da classe mais específica para a base: GetProperty(nome) sozinho falha por ambiguidade
    // nas classes do EPLAN, que redeclaram membros e têm versões com índice.
    private static PropertyInfo Propriedade(Type t, string nome) { return Achar(t, nome, false); }
    private static PropertyInfo Gravavel(Type t, string nome)
    {
        PropertyInfo p = Achar(t, nome, true);
        if (p == null) throw new Exception(t.Name + "." + nome + " não pode ser alterado.");
        return p;
    }
    private static PropertyInfo Achar(Type t, string nome, bool gravar)
    {
        for (; t != null; t = t.BaseType)
            foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                if (p.Name == nome && p.GetIndexParameters().Length == 0 && (gravar ? p.CanWrite : p.CanRead)) return p;
        return null;
    }

    private static object Ler(object o, string nome)
    {
        if (o == null) throw new Exception("Valor ausente ao ler " + nome + ".");
        PropertyInfo p = Propriedade(o.GetType(), nome);
        if (p == null) throw new Exception(o.GetType().Name + " não tem " + nome + ".");
        return p.GetValue(o, null);
    }

    private static MethodInfo Metodo(Type t, string nome, params string[] parametros)
    {
        for (Type c = t; c != null; c = c.BaseType)
            foreach (MethodInfo m in c.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (m.Name != nome) continue;
                ParameterInfo[] ps = m.GetParameters();
                bool igual = ps.Length == parametros.Length;
                for (int i = 0; igual && i < ps.Length; i++) igual = ps[i].ParameterType.Name == parametros[i];
                if (igual) return m;
            }
        throw new Exception(t.Name + " não tem " + nome + "(" + string.Join(", ", parametros) + ").");
    }

    private static object Chamar(object o, string nome) { return Metodo(o.GetType(), nome).Invoke(o, null); }

    // Propriedade vazia do EPLAN lança erro no ToString(); vazio não é falha.
    private static string Texto(object o, string nome)
    {
        try { object v = Ler(o, nome); return v == null ? "" : (v.ToString() ?? ""); } catch { return ""; }
    }

    private static string Id(object o) { return (string)Chamar(o, "ToStringIdentifier"); }
    private static double Numero(object ponto, string eixo) { return Math.Round(Convert.ToDouble(Ler(ponto, eixo), CultureInfo.InvariantCulture), 3); }
    private static void Ponto(Dictionary<string, object> d, object p, string n) { d["x" + n] = Numero(p, "X"); d["y" + n] = Numero(p, "Y"); }
    private static void Descartar(object o) { try { IDisposable d = o as IDisposable; if (d != null) d.Dispose(); } catch { } }

    // "pt_BR@Bomba;en_US@Pump;" -> "Bomba".
    private static string Idioma(string s)
    {
        if (s == null || s.IndexOf('@') < 0) return s ?? "";
        string primeiro = null;
        foreach (string parte in s.Split(';'))
        {
            int a = parte.IndexOf('@');
            if (a != 5 || parte[2] != '_') continue;
            string valor = parte.Substring(6);
            if (parte.StartsWith("pt_BR", StringComparison.OrdinalIgnoreCase) && valor.Length > 0) return valor;
            if (primeiro == null && valor.Length > 0) primeiro = valor;
            if (primeiro == null && parte.StartsWith("??_??")) primeiro = valor;
        }
        return primeiro ?? (s.Length > 6 && s[5] == '@' ? "" : s);
    }

    private static string Data(string s)
    {
        DateTime d;
        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out d) || DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)
            ? d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) : "";
    }

    private static string Versao()
    {
        try { return Process.GetCurrentProcess().MainModule.FileVersionInfo.ProductVersion; } catch { return ""; }
    }

    private static string Achatar(Exception ex)
    {
        while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
        return ex.GetType().Name + ": " + ex.Message;
    }

    // -------------------------------------------------------- pedido e resposta

    private static string Valor(Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) ? v : ""; }

    // Uma linha por campo, "nome=valor", com o valor em Base64 (UTF-8): nenhum texto quebra o formato.
    private static Dictionary<string, string> LerPedido(string arquivo)
    {
        Dictionary<string, string> d = new Dictionary<string, string>();
        foreach (string l in File.ReadAllLines(arquivo, Encoding.UTF8))
        {
            int i = l.IndexOf('=');
            if (i > 0) d[l.Substring(0, i)] = Encoding.UTF8.GetString(Convert.FromBase64String(l.Substring(i + 1)));
        }
        return d;
    }

    // Escritor próprio: não depende de quais bibliotecas de JSON o EPLAN oferece aos scripts.
    private static string Json(object v)
    {
        StringBuilder s = new StringBuilder();
        Escrever(s, v);
        return s.ToString();
    }

    private static void Escrever(StringBuilder s, object v)
    {
        if (v == null) { s.Append("null"); return; }
        if (v is bool) { s.Append((bool)v ? "true" : "false"); return; }
        if (v is double && (double.IsNaN((double)v) || double.IsInfinity((double)v))) { s.Append("null"); return; }
        if (v is int || v is long || v is double || v is short) { s.Append(((IFormattable)v).ToString(null, CultureInfo.InvariantCulture)); return; }
        IDictionary mapa = v as IDictionary;
        if (mapa != null)
        {
            s.Append('{'); bool p = true;
            foreach (DictionaryEntry e in mapa) { if (!p) s.Append(','); p = false; Aspas(s, (string)e.Key); s.Append(':'); Escrever(s, e.Value); }
            s.Append('}'); return;
        }
        IEnumerable lista = v as IEnumerable;
        if (lista != null && !(v is string))
        {
            s.Append('['); bool p = true;
            foreach (object e in lista) { if (!p) s.Append(','); p = false; Escrever(s, e); }
            s.Append(']'); return;
        }
        Aspas(s, v.ToString());
    }

    private static void Aspas(StringBuilder s, string t)
    {
        s.Append('"');
        foreach (char c in t ?? "")
        {
            if (c == '"' || c == '\\') s.Append('\\').Append(c);
            else if (c < 32 || c == 0x2028 || c == 0x2029 || char.IsSurrogate(c)) s.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else s.Append(c);
        }
        s.Append('"');
    }
}

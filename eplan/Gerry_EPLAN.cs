// GERRY — script para carregar no EPLAN (Utilitários > Scripts > Carregar).
//
// Registra duas ações:
//   GERRY           abre a janela do Gerry (é a ação do botão).
//   GERRY_CONSULTA  atende os pedidos da janela: lê o projeto e aplica correções já confirmadas.
//
// O compilador de scripts do EPLAN não aceita "using Eplan.EplApi.DataModel" (erro CS0234).
// Por isso o acesso ao projeto é por reflexão. Os nomes usados aqui são conferidos contra o
// EPLAN instalado pelo teste NomesDaApiDoEplanTestes.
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
    // Nome provisório do botão: troque só este texto quando o nome for definido.
    private const string TextoBotao = "GERRY";
    private const string Acao = "GERRY";

    [DeclareRegister]
    public void Registrar() { new Eplan.EplApi.Gui.RibbonBar().AddCommand(TextoBotao, Acao); }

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
                MessageBox.Show("Não encontrei o programa do Gerry neste computador.\r\n\r\nAbra o Gerry uma vez pelo atalho e clique no botão de novo.",
                    "GERRY", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            // Se o Gerry já estiver aberto, o próprio programa traz a janela para a frente.
            // O número identifica ESTE EPLAN, para o Gerry não se conectar a outro.
            ProcessStartInfo inicio = new ProcessStartInfo(programa, "--eplan-pid " + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture));
            inicio.UseShellExecute = false;
            inicio.WorkingDirectory = Path.GetDirectoryName(programa);
            Process.Start(inicio);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Não foi possível abrir o Gerry.\r\n\r\n" + ex.Message, "GERRY", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}

public class GerryConsulta
{
    public const int VersaoProtocolo = 1;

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
        // Só atende pedidos da pasta do Gerry.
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

    private static string Pecas(object f)
    {
        List<string> nomes = new List<string>();
        try
        {
            foreach (object a in (IEnumerable)Ler(f, "ArticleReferences"))
            {
                string n = Texto(Ler(a, "Properties"), "ARTICLEREF_PARTNO");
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
            foreach (object o in (IEnumerable)Ler(pg, "AllGraphicalPlacements"))
            {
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

    private void Corrigir(object projeto, Dictionary<string, string> pedido, Dictionary<string, object> r)
    {
        string correcao = Valor(pedido, "correcao"), antes = Valor(pedido, "antes"), depois = Valor(pedido, "depois");
        if (Valor(pedido, "caminhoProjeto") != Texto(projeto, "ProjectLinkFilePath"))
        { r["status"] = "recusada"; r["mensagem"] = "O projeto selecionado no EPLAN não é mais o mesmo da verificação. Nada foi alterado."; return; }

        if (correcao == "atualizar_formularios")
        {
            object md = Activator.CreateInstance(Tipo("Eplan.EplApi.HEServices.Masterdata"));
            try { Metodo(md.GetType(), "UpdateProject", "Project").Invoke(md, new object[] { projeto }); }
            finally { Descartar(md); }
            r["mensagem"] = "Modelos do projeto atualizados."; r["valorLido"] = depois;
            return;
        }

        object alvo = Metodo(Tipo("Eplan.EplApi.DataModel.StorableObject"), "FromStringIdentifier", "String").Invoke(null, new object[] { Valor(pedido, "id") });
        if (alvo == null || !(bool)Ler(alvo, "IsValid") || Texto(Ler(alvo, "Project"), "ProjectLinkFilePath") != Texto(projeto, "ProjectLinkFilePath"))
        { r["status"] = "recusada"; r["mensagem"] = "O item não existe mais no projeto. Nada foi alterado."; return; }

        string atual = correcao == "remover_objeto" ? antes : ValorAtual(alvo, correcao);
        if (atual != antes)
        { r["status"] = "recusada"; r["mensagem"] = "O item mudou depois da verificação. Nada foi alterado; faça a verificação de novo."; r["valorLido"] = atual; return; }

        // Com este passo, a pessoa desfaz pelo próprio EPLAN (Ctrl+Z).
        object gerente = Activator.CreateInstance(Tipo("Eplan.EplApi.DataModel.UndoManager"));
        object passo = Chamar(gerente, "CreateUndoStep");
        try
        {
            Metodo(passo.GetType(), "SetUndoDescription", "String").Invoke(passo, new object[] { "GERRY: correção confirmada" });
            Chamar(alvo, "SmartLock");
            if (correcao == "remover_objeto") Chamar(alvo, "Remove");
            else
            {
                Aplicar(alvo, correcao, depois);
                string lido = ValorAtual(alvo, correcao);
                r["valorLido"] = lido;
                if (lido != depois) throw new Exception("O EPLAN não manteve o novo valor (ficou \"" + lido + "\").");
            }
            r["mensagem"] = "Correção aplicada no EPLAN.";
        }
        catch (Exception ex)
        {
            string desfeito = "A alteração foi desfeita.";
            try { Metodo(passo.GetType(), "DoUndo").Invoke(passo, null); } catch { desfeito = "ATENÇÃO: não consegui desfazer; confira o item no EPLAN."; }
            r["status"] = "erro"; r["mensagem"] = Achatar(ex) + " " + desfeito;
        }
        finally { Descartar(passo); Descartar(gerente); }
    }

    private static string ValorAtual(object alvo, string correcao)
    {
        switch (correcao)
        {
            case "definir_descricao": return Idioma(Texto(Ler(alvo, "Properties"), "FUNC_TEXT"));
            case "adicionar_peca": return Pecas(alvo);
            case "renomear": return Texto(alvo, "Name");
            case "descricao_pagina": return Idioma(Texto(Ler(alvo, "Properties"), "PAGE_NOMINATIOMN"));
            case "definir_quadro": return Texto(Ler(alvo, "Properties"), "PAGE_FORMPLOT");
            case "altura_texto": return Convert.ToDouble(Ler(alvo, "Height"), CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture);
        }
        throw new Exception("Correção desconhecida: " + correcao);
    }

    private static void Aplicar(object alvo, string correcao, string valor)
    {
        switch (correcao)
        {
            case "definir_descricao": DefinirPropriedade(alvo, "FUNC_TEXT", valor); return;
            case "descricao_pagina": DefinirPropriedade(alvo, "PAGE_NOMINATIOMN", valor); return;
            case "definir_quadro": DefinirPropriedade(alvo, "PAGE_FORMPLOT", valor); return;
            case "adicionar_peca": Metodo(alvo.GetType(), "AddArticleReference", "String").Invoke(alvo, new object[] { valor }); return;
            case "renomear": Gravavel(alvo.GetType(), "Name").SetValue(alvo, valor, null); return;
            case "altura_texto": Gravavel(alvo.GetType(), "Height").SetValue(alvo, double.Parse(valor, CultureInfo.InvariantCulture), null); return;
        }
        throw new Exception("Correção desconhecida: " + correcao);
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
        foreach (string dll in new string[] { "Eplan.EplApi.DataModelNetu", "Eplan.EplApi.HEServicesNetu", "Eplan.EplApi.EServicesNetu" })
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

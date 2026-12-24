using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Text;
using System.Globalization;
using System.Security.Principal;
using System.Linq;

#region DebugLog
public static class DebugLog
{
    private const string LogPath = @"C:\temp\_export_debug.log";

    public static void Log(string titulo, string mensagem)
    {
        LogMany(new[] { Formatar(titulo, mensagem) });
    }

    public static string Formatar(string titulo, string mensagem)
    {
        return DateTime.Now.ToString("HH:mm:ss.fff") + " - [" + titulo + "] " + mensagem;
    }

    // Escrita em lote: abrir/fechar o arquivo uma vez para várias linhas é
    // muito mais barato do que uma chamada de I/O por linha (relevante em
    // loops com centenas de entidades).
    public static void LogMany(IEnumerable<string> linhasFormatadas)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
            File.AppendAllLines(LogPath, linhasFormatadas);
        }
        catch { }
    }
}
#endregion

#region PastaExportacao
// Garante que a pasta de destino de uma exportação exista (cria toda a árvore
// que faltar) antes de chamar o export do EPLAN.
// Os caminhos usam $(PROJPROP_10013), que só o EPLAN resolve no export; aqui
// ele é trocado pelo código do projeto tirado do nome do arquivo
// ("0476-XYZ.elk" -> "0476"), a mesma regra já usada no resto do script.
public static class PastaExportacao
{
    public static string Garantir(string pasta, string projetoPath)
    {
        string codigo = Path.GetFileName(projetoPath).Split('-')[0].Trim();
        string resolvida = pasta.Replace("$(PROJPROP_10013)", codigo);

        if (resolvida.Contains("$("))
        {
            DebugLog.Log("PASTA EXPORTACAO", "Caminho com variável não resolvida, pasta não criada: " + resolvida);
            return resolvida;
        }

        try
        {
            Directory.CreateDirectory(resolvida);
        }
        catch (Exception ex)
        {
            throw new Exception("Não foi possível criar a pasta de exportação:\n" + resolvida + "\n\n" + ex.Message, ex);
        }
        return resolvida;
    }
}
#endregion

#region ComHelper
// Substituto de Marshal.GetActiveObject, que não existe no .NET 8
// (runtime do EPLAN 2025+). Usa a mesma API nativa do Windows (oleaut32),
// então funciona igual no .NET Framework e no .NET 8.
public static class ComHelper
{
    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    private static extern int CLSIDFromProgID(string lpszProgID, out Guid pclsid);

    [DllImport("oleaut32.dll")]
    private static extern int GetActiveObject(ref Guid rclsid, IntPtr pvReserved,
        [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);

    public static object GetActiveObject(string progId)
    {
        Guid clsid;
        int hr = CLSIDFromProgID(progId, out clsid);
        if (hr < 0)
            Marshal.ThrowExceptionForHR(hr);

        object obj;
        hr = GetActiveObject(ref clsid, IntPtr.Zero, out obj);
        if (hr < 0)
            Marshal.ThrowExceptionForHR(hr);

        return obj;
    }
}
#endregion

#region GstarCom
// Conexão com o GstarCAD sem congelar o EPLAN:
//  - esperas processam as mensagens da janela (Application.DoEvents) em vez
//    de Thread.Sleep, que deixava o EPLAN em "Não respondendo";
//  - filtro de mensagens OLE: quando o GstarCAD está ocupado (carregando,
//    salvando) ele recusa chamadas COM (RPC_E_CALL_REJECTED). O filtro faz o
//    Windows repetir a chamada sozinho, sem erro e sem a janela "Servidor
//    ocupado" do EPLAN (que costuma ficar escondida e parecer travamento);
//  - lembra se foi o script que abriu o gcad.exe, para só fechar
//    nesse caso (nunca a sessão que o usuário já tinha aberta).
public static class GstarCom
{
    public const string ProgId = "Gcad.Application";
    public const string ExePath = @"C:\Program Files\Gstarsoft\GstarCAD2026\gcad.exe";

    public static bool AbertoPeloScript;

    private static bool _filtroRegistrado;
    private static IOleMessageFilter _filtroAnterior;

    public static void Bombear()
    {
        try { System.Windows.Forms.Application.DoEvents(); } catch { }
    }

    public static void Aguardar(int ms)
    {
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            Bombear();
            Thread.Sleep(30);
        }
    }

    // Devolve a instância já pronta para receber comandos.
    // "argumentos" só é usado se precisar abrir o gcad.exe.
    public static object Conectar(string argumentos, out bool iniciouAgora)
    {
        iniciouAgora = false;
        RegistrarFiltro();

        object gcad = null;
        try
        {
            gcad = ComHelper.GetActiveObject(ProgId);
            // Leitura leve: expõe entrada órfã no ROT (processo já morto).
            bool visivel = Convert.ToBoolean(gcad.GetType().InvokeMember("Visible", System.Reflection.BindingFlags.GetProperty, null, gcad, null));
            DebugLog.Log("GSTARCAD", "Instância existente encontrada (visível=" + visivel + ").");
            return gcad;
        }
        catch
        {
            Liberar(ref gcad);
        }

        if (!File.Exists(ExePath))
            throw new Exception("Executável do GstarCAD não encontrado:\n" + ExePath);

        System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(ExePath);
        if (!string.IsNullOrEmpty(argumentos))
            psi.Arguments = argumentos;
        psi.UseShellExecute = false;
        System.Diagnostics.Process.Start(psi);
        AbertoPeloScript = true;
        iniciouAgora = true;

        DebugLog.Log("GSTARCAD", "Aguardando inicialização...");
        System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();

        while (sw.Elapsed.TotalSeconds < 120)
        {
            Aguardar(300);
            try
            {
                gcad = ComHelper.GetActiveObject(ProgId);
                // O COM aparece antes do GstarCAD terminar de carregar;
                // Documents só responde quando ele está pronto de verdade.
                object docs = gcad.GetType().InvokeMember("Documents", System.Reflection.BindingFlags.GetProperty, null, gcad, null);
                Liberar(ref docs);
                DebugLog.Log("GSTARCAD", "Conectado e pronto em " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s.");
                return gcad;
            }
            catch
            {
                Liberar(ref gcad);
            }
        }

        throw new Exception("Não foi possível conectar ao GstarCAD (timeout de 120 s).");
    }

    // Fecha o GstarCAD só se foi o script que abriu. Sessão do usuário fica intacta
    // (um Quit nela podia abrir "Salvar alterações?" e travar o EPLAN esperando).
    public static void Fechar(string contexto)
    {
        object gcad = null;
        try
        {
            if (!AbertoPeloScript)
            {
                DebugLog.Log("GSTARCAD", "Instância do usuário mantida aberta (" + contexto + ").");
                return;
            }
            gcad = ComHelper.GetActiveObject(ProgId);
            gcad.GetType().InvokeMember("Quit", System.Reflection.BindingFlags.InvokeMethod, null, gcad, null);
            DebugLog.Log("GSTARCAD", "Encerrado ao final do lote (" + contexto + ").");
        }
        catch (Exception ex)
        {
            DebugLog.Log("GSTARCAD", "Nada a encerrar (ou falha ao encerrar) -> " + ex.Message);
        }
        finally
        {
            Liberar(ref gcad);
            AbertoPeloScript = false;
            RemoverFiltro();
        }
    }

    public static void RegistrarFiltro()
    {
        if (_filtroRegistrado)
            return;
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            return;
        try
        {
            IOleMessageFilter anterior;
            if (CoRegisterMessageFilter(new GstarMessageFilter(), out anterior) == 0)
            {
                _filtroAnterior = anterior;
                _filtroRegistrado = true;
            }
        }
        catch (Exception ex)
        {
            DebugLog.Log("GSTARCAD", "Filtro OLE não registrado -> " + ex.Message);
        }
    }

    public static void RemoverFiltro()
    {
        if (!_filtroRegistrado)
            return;
        try
        {
            IOleMessageFilter ignorado;
            CoRegisterMessageFilter(_filtroAnterior, out ignorado);
        }
        catch { }
        _filtroAnterior = null;
        _filtroRegistrado = false;
    }

    private static void Liberar(ref object obj)
    {
        try
        {
            if (obj != null && Marshal.IsComObject(obj))
                Marshal.ReleaseComObject(obj);
        }
        catch { }
        obj = null;
    }

    [DllImport("ole32.dll")]
    private static extern int CoRegisterMessageFilter(IOleMessageFilter newFilter, out IOleMessageFilter oldFilter);
}

[ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IOleMessageFilter
{
    [PreserveSig] int HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo);
    [PreserveSig] int RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType);
    [PreserveSig] int MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType);
}

public class GstarMessageFilter : IOleMessageFilter
{
    public int HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo)
    {
        return 0; // SERVERCALL_ISHANDLED
    }

    public int RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType)
    {
        // GstarCAD ocupado (SERVERCALL_RETRYLATER): repete a cada 200 ms por até 60 s.
        if (dwRejectType == 2 && dwTickCount < 60000)
            return 200;
        return -1;
    }

    public int MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType)
    {
        return 2; // PENDINGMSG_WAITDEFPROCESS
    }
}
#endregion

#region PDFPRODUCAO
public class ExportPDFProducao
{
    private const string ExportBasePath =
    @"D:\Repositorios\$(PROJPROP_10013)\Documentos\Em Execução\Proj. Ele\Producao";

    [DeclareAction("ExportarPDF_PRODUCAO")]
    public void Run(ActionCallingContext ctx)
    {
        try
        {
            ActionCallingContext accSel = new ActionCallingContext();
            accSel.AddParameter("TYPE", "PROJECTS");

            CommandLineInterpreter cli = new CommandLineInterpreter();
            cli.Execute("selectionset", accSel);

            string projetosParam = "";
            accSel.GetParameter("PROJECTS", ref projetosParam);

            if (string.IsNullOrEmpty(projetosParam))
            {
                EplanDialog.MostrarAviso("Nenhum projeto selecionado.");
                return;
            }

            string[] projetos = projetosParam.Split(
                new char[] { ';' },
                StringSplitOptions.RemoveEmptyEntries);

            int sucesso = 0;
            int erro = 0;

            foreach (string projetoPath in projetos)
            {
                string projectName = Path.GetFileNameWithoutExtension(projetoPath);

                Progress progress = new Progress("SimpleProgress");
                progress.SetAllowCancel(false);
                progress.SetTitle("Exportando: " + projectName);
                progress.ShowImmediately();

                try
                {
                    progress.BeginPart(100, projectName);
                    progress.SetActionText("Ativando projeto...");
                    cli.Execute("projectaction /PROJECTNAME:\"" + projetoPath + "\" /ACTION:activate");

                    // Pausa para o EPLAN efetivar a ativação (projeto deve ser o ativo antes de mudar layer)
                    System.Threading.Thread.Sleep(800);

                    // 2. Ativa layer para impressão NESTE projeto
                    progress.SetActionText("Ativando layer REV_INTERNA_APTA...");
                    string comandoLayer = "changelayer /PROJECTNAME:\"" + projetoPath +
                                          "\" /LAYER:REV_INTERNA_APTA /PRINTED:";
                    if (!cli.Execute(comandoLayer + "1"))
                        throw new InvalidOperationException("O EPLAN não ativou a impressão do layer REV_INTERNA_APTA.");

                    try
                    {
                        System.Threading.Thread.Sleep(400);
                        string pasta = PastaExportacao.Garantir(ExportBasePath, projetoPath);
                        string pdfFile = Path.Combine(pasta, projectName + ".pdf");
                        progress.SetActionText("Exportando PDF...");
                        ActionCallingContext accExport = new ActionCallingContext();
                        accExport.AddParameter("TYPE", "PDFPROJECTSCHEME");
                        accExport.AddParameter("PROJECTNAME", projetoPath);
                        accExport.AddParameter("EXPORTSCHEME", "APTA_REV_INTERNA");
                        accExport.AddParameter("BLACKWHITE", "1");
                        accExport.AddParameter("EXPORTFILE", pdfFile);

                        if (!cli.Execute("export", accExport))
                            throw new InvalidOperationException("O EPLAN não concluiu a exportação do PDF de produção.");
                        System.Threading.Thread.Sleep(2500);
                    }
                    finally
                    {
                        progress.SetActionText("Restaurando layer...");
                        if (!cli.Execute(comandoLayer + "0"))
                            throw new InvalidOperationException("O EPLAN não desativou a impressão do layer REV_INTERNA_APTA.");
                    }

                    progress.EndPart(true);
                    sucesso++;
                }
                catch (Exception ex)
                {
                    progress.EndPart(false);
                    erro++;

                    EplanDialog.MostrarErro("Erro ao exportar:\n" + projectName + "\n\n" + ex.Message);
                }
            }

            if (erro > 0)
                EplanDialog.MostrarAviso("Exportação finalizada.\n\n✔ Sucesso: " + sucesso + "\n✖ Erros: " + erro);
            else
                EplanDialog.MostrarSucesso("Exportação finalizada.\n\n✔ Sucesso: " + sucesso);
        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro("Erro geral: " + ex.Message);
        }
    }
}
#endregion

#region NEXO
// Contrato e roteiro de implantação: HOME OFFICE/NEXO_INTEGRACAO.md.
public class NexoConfiguracao
{
    public string BaseUrl { get; set; } = "http://192.168.1.198:5090";
    public string UploadPath { get; set; } = "/api/integracoes/eplan/importacoes";
    public string ApiKey { get; set; } = "";
    public string EsquemaProducao { get; set; } = "APTA_REV_INTERNA";
    public string CamadaRevisao { get; set; } = "REV_INTERNA_APTA";
    public int TimeoutSegundos { get; set; } = 180;
    public int EsperaPdfSegundos { get; set; } = 60;
}
public class NexoDocumento
{
    public string ArquivoCampo { get; set; }
    public string ArquivoNome { get; set; }
    public string Sha256 { get; set; }
    public long TamanhoBytes { get; set; }
    public string ProjetoNumero { get; set; }
    public string Cliente { get; set; }
    public string TagDocumento { get; set; }
    public string TagPainel { get; set; }
    public string NomeDocumento { get; set; }
    public string NomeProjeto { get; set; }
    public string DataInicio { get; set; }
    public string Prazo { get; set; }
    public string TipoPainelId { get; set; }
}
public class NexoLote
{
    public string SchemaVersion { get; set; } = "1.0";
    public string LoteId { get; set; }
    public string CriadoEmUtc { get; set; }
    public string Origem { get; set; } = "EPLAN";
    public string UsuarioWindows { get; set; }
    public string Maquina { get; set; }
    public string EsquemaExportacao { get; set; }
    public List<NexoDocumento> Documentos { get; set; } = new List<NexoDocumento>();
}
public class NexoResposta
{
    public string SchemaVersion { get; set; }
    public string ImportacaoId { get; set; }
    public string Status { get; set; }
    public string RevisaoUrl { get; set; }
}
public class ExportarNexo
{
    private const string Acao = "NEXO";
    private static readonly System.Text.Json.JsonSerializerOptions JsonOpcoes =
        new System.Text.Json.JsonSerializerOptions {
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true, WriteIndented = true };
    private static readonly string PastaLocal = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "APTA", "NEXO");

    [DeclareRegister]
    public void RegistrarBotao() { new Eplan.EplApi.Gui.RibbonBar().AddCommand("NEXO", Acao); }

    [DeclareUnregister]
    public void RemoverBotao() { new Eplan.EplApi.Gui.RibbonBar().RemoveCommand(Acao); }

    [DeclareAction(Acao)]
    public void Exportar()
    {
        string pasta = null;
        Progress progresso = null;
        try
        {
            NexoConfiguracao config = CarregarConfiguracao();
            var contexto = new ActionCallingContext();
            contexto.AddParameter("TYPE", "PROJECTS");
            var cli = new CommandLineInterpreter();
            if (!cli.Execute("selectionset", contexto))
                throw new Exception("Não foi possível consultar os projetos selecionados.");
            string selecionados = "";
            contexto.GetParameter("PROJECTS", ref selecionados);
            string[] caminhos = (selecionados ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (caminhos.Length == 0)
            {
                EplanDialog.MostrarAviso("Selecione os projetos no navegador do EPLAN e clique em NEXO.", Acao);
                return;
            }
            var lote = new NexoLote {
                LoteId = Guid.NewGuid().ToString("D"),
                CriadoEmUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                UsuarioWindows = WindowsIdentity.GetCurrent().Name,
                Maquina = Environment.MachineName, EsquemaExportacao = config.EsquemaProducao };
            var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // Valida todos antes de exportar ou enviar qualquer arquivo.
            for (int i = 0; i < caminhos.Length; i++)
            {
                string numero = LerPropriedade(caminhos[i], "10013").Trim();
                string tag = Path.GetFileNameWithoutExtension(caminhos[i]);
                ValidarIdentificacao(numero, tag);
                if (!tags.Add(tag)) throw new Exception("TAG de documento repetida na seleção: " + tag);
                lote.Documentos.Add(new NexoDocumento {
                    ArquivoCampo = "file_" + (i + 1).ToString("D4", CultureInfo.InvariantCulture),
                    ArquivoNome = tag + ".pdf", ProjetoNumero = numero, TagDocumento = tag,
                    Cliente = LerPropriedade(caminhos[i], "EPLAN.Project.UserSupplementaryField71").Trim(),
                    TagPainel = LerPropriedade(caminhos[i], "EPLAN.Project.UserSupplementaryField46").Trim(),
                    NomeDocumento = LerPropriedade(caminhos[i], "EPLAN.Project.UserSupplementaryField47").Trim()
                    // NomeProjeto, DataInicio, Prazo e TipoPainelId ficam para a conferência no NEXO.
                });
            }
            pasta = Path.Combine(PastaLocal, "envios", lote.LoteId);
            Directory.CreateDirectory(pasta);
            SalvarLote(pasta, lote);
            progresso = new Progress("SimpleProgress");
            progresso.SetAllowCancel(false);
            progresso.SetTitle("NEXO — exportando PDFs de produção");
            progresso.ShowImmediately();
            for (int i = 0; i < caminhos.Length; i++)
            {
                NexoDocumento doc = lote.Documentos[i];
                progresso.SetActionText("Exportando " + (i + 1) + "/" + caminhos.Length + ": " + doc.TagDocumento);
                string pdf = Path.Combine(pasta, doc.ArquivoNome);
                ExportarPdf(cli, caminhos[i], pdf, config);
                doc.TamanhoBytes = new FileInfo(pdf).Length;
                doc.Sha256 = CalcularHash(pdf);
            }
            SalvarLote(pasta, lote);
            progresso.SetActionText("Enviando PDFs para conferência no NEXO...");
            Uri revisao = EnviarLote(config, pasta, lote);
            progresso.EndPart(true);
            progresso = null;
            AbrirConferencia(revisao, pasta);
        }
        catch (Exception ex)
        {
            if (progresso != null) progresso.EndPart(false);
            // Não registra chave, cabeçalhos nem corpo da resposta no log.
            EplanDialog.MostrarErro("Não foi possível concluir o envio ao NEXO.\r\n\r\n" + ex.Message +
                (pasta == null ? "" : "\r\n\r\nArquivos locais preservados em:\r\n" + pasta +
                    "\r\nPara reenviar um lote completamente exportado, execute NEXO_Reenviar."), Acao);
        }
    }

    [DeclareAction("NEXO_Reenviar")]
    public void Reenviar()
    {
        try
        {
            NexoConfiguracao config = CarregarConfiguracao();
            using (var dialogo = new OpenFileDialog())
            {
                dialogo.Title = "NEXO — selecione o manifesto do lote para reenviar";
                dialogo.Filter = "Manifesto NEXO (manifesto.json)|manifesto.json";
                dialogo.InitialDirectory = Path.Combine(PastaLocal, "envios");
                if (dialogo.ShowDialog() != DialogResult.OK) return;
                NexoLote lote = System.Text.Json.JsonSerializer.Deserialize<NexoLote>(
                    File.ReadAllText(dialogo.FileName), JsonOpcoes);
                string pasta = Path.GetDirectoryName(dialogo.FileName);
                AbrirConferencia(EnviarLote(config, pasta, lote), pasta);
            }
        }
        catch (Exception ex) { EplanDialog.MostrarErro("Falha ao reenviar o lote NEXO.\r\n\r\n" + ex.Message, Acao); }
    }

    // Leitura independente: este script não possui a classe EnvioPainelMontagem.
    internal static string LerPropriedade(string caminho, string identificador)
    {
        string variavel = "$(PROJPROP_" + identificador + ")";
        string valor = PathMap.SubstitutePath(variavel, caminho);
        return valor == variavel ? "" : (valor ?? "");
    }

    internal static void ValidarIdentificacao(string numero, string tag)
    {
        if (numero == null || numero.Length != 4 || numero.Any(c => c < '0' || c > '9'))
            throw new Exception("A propriedade 10013 deve conter exatamente quatro dígitos (ex.: 0412).");
        if (string.IsNullOrWhiteSpace(tag) || !tag.StartsWith(numero + "-", StringComparison.Ordinal))
            throw new Exception("A TAG do documento deve começar com " + numero + "-. Confira o nome do arquivo EPLAN: " + tag);
        if (tag.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new Exception("Nome de arquivo EPLAN inválido: " + tag);
    }

    internal static NexoConfiguracao CarregarConfiguracao()
    {
        // Configuração única compartilhada por todos os computadores.
        // Não usa configuração ou chave de ambiente local para evitar divergências.
        string caminho = @"Z:\100 - Data\Scripts\APTA SISTEMAS\API\config.json";
        if (!File.Exists(caminho))
            throw new Exception("Configuração compartilhada do NEXO não encontrada ou inacessível:\r\n" +
                caminho + "\r\nConfira o acesso à unidade Z: e o arquivo de configuração na rede.");
        NexoConfiguracao config = System.Text.Json.JsonSerializer.Deserialize<NexoConfiguracao>(
            File.ReadAllText(caminho), JsonOpcoes);
        if (config == null) throw new Exception("Configuração NEXO vazia: " + caminho);
        Uri baseUri;
        if (!Uri.TryCreate(config.BaseUrl, UriKind.Absolute, out baseUri) ||
            (baseUri.Scheme != "http" && baseUri.Scheme != "https") || baseUri.UserInfo.Length != 0 ||
            baseUri.AbsolutePath != "/" || baseUri.Query.Length != 0 || baseUri.Fragment.Length != 0)
            throw new Exception("baseUrl deve conter somente protocolo, servidor e porta.");
        Uri envio;
        if (string.IsNullOrWhiteSpace(config.UploadPath) || !config.UploadPath.StartsWith("/") ||
            !Uri.TryCreate(baseUri, config.UploadPath, out envio) || !MesmaOrigem(baseUri, envio))
            throw new Exception("uploadPath deve ser uma rota do mesmo servidor configurado.");
        if (string.IsNullOrWhiteSpace(config.ApiKey))
            throw new Exception("Preencha apiKey no arquivo compartilhado: " + caminho);
        if (config.ApiKey.IndexOfAny(new[] { '\r', '\n' }) >= 0) throw new Exception("Chave da API inválida.");
        if (string.IsNullOrWhiteSpace(config.EsquemaProducao) ||
            config.TimeoutSegundos < 1 || config.TimeoutSegundos > 3600 ||
            config.EsperaPdfSegundos < 1 || config.EsperaPdfSegundos > 600)
            throw new Exception("Confira esquemaProducao e os tempos limite da configuração NEXO.");
        return config;
    }

    private static void ExportarPdf(CommandLineInterpreter cli, string projeto, string pdf, NexoConfiguracao config)
    {
        bool camadaAlterada = false;
        try
        {
            if (!string.IsNullOrWhiteSpace(config.CamadaRevisao))
            {
                var camada = new ActionCallingContext();
                camada.AddParameter("PROJECTNAME", projeto);
                camada.AddParameter("LAYER", config.CamadaRevisao);
                camada.AddParameter("PRINTED", "1");
                camadaAlterada = true;
                if (!cli.Execute("changelayer", camada)) throw new Exception("Falha ao habilitar a camada de revisão.");
            }
            var exportacao = new ActionCallingContext();
            exportacao.AddParameter("TYPE", "PDFPROJECTSCHEME");
            exportacao.AddParameter("PROJECTNAME", projeto);
            exportacao.AddParameter("EXPORTSCHEME", config.EsquemaProducao);
            exportacao.AddParameter("BLACKWHITE", "1");
            exportacao.AddParameter("EXPORTFILE", pdf);
            if (!cli.Execute("export", exportacao)) throw new Exception("O EPLAN não confirmou a exportação de " + Path.GetFileNameWithoutExtension(projeto));
            AguardarPdf(pdf, config.EsperaPdfSegundos);
        }
        finally
        {
            if (camadaAlterada)
            {
                // Convenção da produção existente: imprimir revisão ao exportar, desligar depois.
                var camada = new ActionCallingContext();
                camada.AddParameter("PROJECTNAME", projeto);
                camada.AddParameter("LAYER", config.CamadaRevisao);
                camada.AddParameter("PRINTED", "0");
                if (!cli.Execute("changelayer", camada))
                    throw new Exception("Falha ao desligar a impressão da camada " + config.CamadaRevisao + ". Confira no EPLAN.");
            }
        }
    }

    private static void AguardarPdf(string pdf, int segundos)
    {
        DateTime limite = DateTime.UtcNow.AddSeconds(segundos);
        long anterior = -1;
        while (DateTime.UtcNow < limite)
        {
            try
            {
                long tamanho = new FileInfo(pdf).Length;
                if (tamanho == anterior && tamanho > 0 && PdfCompleto(pdf)) return;
                anterior = tamanho;
            }
            catch (IOException) { }
            Thread.Sleep(500);
        }
        throw new Exception("PDF incompleto ou indisponível após exportar: " + Path.GetFileName(pdf));
    }

    internal static bool PdfCompleto(string caminho)
    {
        using (var arquivo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (arquivo.Length < 12) return false;
            byte[] inicio = new byte[5];
            if (arquivo.Read(inicio, 0, 5) != 5 || Encoding.ASCII.GetString(inicio) != "%PDF-") return false;
            arquivo.Seek(Math.Max(0, arquivo.Length - 2048), SeekOrigin.Begin);
            using (var leitor = new StreamReader(arquivo, Encoding.ASCII)) return leitor.ReadToEnd().Contains("%%EOF");
        }
    }

    internal static string CalcularHash(string caminho)
    {
        using (var algoritmo = System.Security.Cryptography.SHA256.Create())
        using (var arquivo = File.OpenRead(caminho))
            return BitConverter.ToString(algoritmo.ComputeHash(arquivo)).Replace("-", "").ToLowerInvariant();
    }

    private static void SalvarLote(string pasta, NexoLote lote)
    {
        File.WriteAllText(Path.Combine(pasta, "manifesto.json"),
            System.Text.Json.JsonSerializer.Serialize(lote, JsonOpcoes), new UTF8Encoding(false));
    }

    internal static bool MesmaOrigem(Uri origem, Uri destino)
    {
        return destino.IsAbsoluteUri && destino.Scheme == origem.Scheme &&
            destino.Host.Equals(origem.Host, StringComparison.OrdinalIgnoreCase) &&
            destino.Port == origem.Port && destino.UserInfo.Length == 0;
    }

    internal static Uri ValidarResposta(string json, NexoConfiguracao config)
    {
        NexoResposta resposta = System.Text.Json.JsonSerializer.Deserialize<NexoResposta>(json, JsonOpcoes);
        if (resposta == null || resposta.SchemaVersion != "1.0" ||
            string.IsNullOrWhiteSpace(resposta.ImportacaoId) || resposta.Status != "pendente" ||
            string.IsNullOrWhiteSpace(resposta.RevisaoUrl))
            throw new Exception("Resposta fora do contrato NEXO 1.0. Confira o recebimento no sistema antes de reenviar.");
        Uri origem = new Uri(config.BaseUrl);
        Uri destino;
        if (!Uri.TryCreate(origem, resposta.RevisaoUrl, out destino) || !MesmaOrigem(origem, destino))
            throw new Exception("A URL de conferência deve pertencer ao servidor NEXO configurado.");
        return destino;
    }

    internal static Uri EnviarLote(NexoConfiguracao config, string pasta, NexoLote lote)
    {
        Guid id;
        if (lote == null || lote.SchemaVersion != "1.0" || !Guid.TryParse(lote.LoteId, out id) ||
            lote.Documentos == null || lote.Documentos.Count == 0) throw new Exception("Manifesto NEXO inválido.");
        var campos = new HashSet<string>(StringComparer.Ordinal);
        foreach (NexoDocumento doc in lote.Documentos)
        {
            ValidarIdentificacao(doc.ProjetoNumero, doc.TagDocumento);
            if (doc.ArquivoNome != doc.TagDocumento + ".pdf" || Path.GetFileName(doc.ArquivoNome) != doc.ArquivoNome ||
                string.IsNullOrWhiteSpace(doc.ArquivoCampo) || !campos.Add(doc.ArquivoCampo) ||
                !System.Text.RegularExpressions.Regex.IsMatch(doc.ArquivoCampo, "^file_[0-9]{4}$"))
                throw new Exception("Arquivo ou campo multipart inválido no manifesto.");
            string arquivo = Path.Combine(pasta, doc.ArquivoNome);
            if (!File.Exists(arquivo) || !PdfCompleto(arquivo) || new FileInfo(arquivo).Length != doc.TamanhoBytes ||
                !string.Equals(CalcularHash(arquivo), doc.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new Exception("PDF ausente, incompleto ou alterado: " + doc.ArquivoNome + ". Exporte um novo lote pelo botão NEXO.");
        }
        using (var handler = new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false })
        using (var cliente = new System.Net.Http.HttpClient(handler))
        using (var multipart = new System.Net.Http.MultipartFormDataContent())
        {
            cliente.Timeout = TimeSpan.FromSeconds(config.TimeoutSegundos);
            cliente.MaxResponseContentBufferSize = 65536;
            cliente.DefaultRequestHeaders.Add("X-API-Key", config.ApiKey);
            cliente.DefaultRequestHeaders.Add("Idempotency-Key", lote.LoteId);
            cliente.DefaultRequestHeaders.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            multipart.Add(new System.Net.Http.StringContent(System.Text.Json.JsonSerializer.Serialize(lote, JsonOpcoes),
                Encoding.UTF8, "application/json"), "manifest");
            foreach (NexoDocumento doc in lote.Documentos)
            {
                var conteudo = new System.Net.Http.StreamContent(File.OpenRead(Path.Combine(pasta, doc.ArquivoNome)));
                conteudo.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
                multipart.Add(conteudo, doc.ArquivoCampo, doc.ArquivoNome);
            }
            try
            {
                using (System.Net.Http.HttpResponseMessage resposta = cliente.PostAsync(
                    new Uri(new Uri(config.BaseUrl), config.UploadPath), multipart).GetAwaiter().GetResult())
                {
                    int status = (int)resposta.StatusCode;
                    if (status != 200 && status != 201) throw new Exception(MensagemHttp(status));
                    string json = resposta.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    Uri revisao = ValidarResposta(json, config);
                    File.WriteAllText(Path.Combine(pasta, "retorno.json"), json, new UTF8Encoding(false));
                    File.WriteAllText(Path.Combine(pasta, "conferencia.url.txt"), revisao.AbsoluteUri, new UTF8Encoding(false));
                    return revisao;
                }
            }
            catch (System.Net.Http.HttpRequestException)
            {
                throw new Exception("Falha de comunicação com o NEXO. Confira rede/VPN, endereço, porta e certificado. " +
                    "O lote pode ter sido recebido; reenvie o mesmo manifesto para recuperar o lote sem duplicar.");
            }
            catch (System.Threading.Tasks.TaskCanceledException)
            {
                throw new Exception("Tempo limite do NEXO excedido. O lote pode ter sido recebido. Use NEXO_Reenviar com o mesmo manifesto; não altere loteId.");
            }
        }
    }

    private static string MensagemHttp(int status)
    {
        switch (status)
        {
            case 401: case 403: return "NEXO HTTP " + status + ": chave inválida ou sem permissão.";
            case 404: return "NEXO HTTP 404: rota não encontrada. Confira uploadPath.";
            case 409: return "NEXO HTTP 409: conflito de idempotência ou lote finalizado. Confira o lote no sistema.";
            case 413: return "NEXO HTTP 413: limite de arquivos/tamanho do servidor excedido.";
            case 422: return "NEXO HTTP 422: manifesto ou PDFs rejeitados. Confira o contrato e os dados no EPLAN.";
            default: return "NEXO HTTP " + status + ": recebimento não confirmado. Consulte o lote e reenvie o mesmo manifesto se necessário.";
        }
    }

    private static void AbrirConferencia(Uri revisao, string pasta)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(revisao.AbsoluteUri) { UseShellExecute = true });
            EplanDialog.MostrarSucesso("PDFs enviados para conferência no NEXO.\r\nRevise os dados no navegador e clique em Confirmar importação.\r\n" +
                "O cadastro definitivo ainda não foi confirmado.", Acao);
        }
        catch
        {
            EplanDialog.MostrarAviso("O NEXO recebeu o lote, mas não foi possível abrir o navegador.\r\nAbra o endereço salvo em:\r\n" +
                Path.Combine(pasta, "conferencia.url.txt") + "\r\nNão é necessário exportar novamente.", Acao);
        }
    }
}
#endregion

#region PDFEMISSAO
public class ExportPDFEmissao
{
    private const string ExportBasePath =
    @"D:\Repositorios\$(PROJPROP_10013)\Documentos\Em Execução\Proj. Ele\Emissao";

    [DeclareAction("ExportarPDF_EMISSAO")]
    public void Run(ActionCallingContext ctx)
    {
        try
        {
            ActionCallingContext accSel = new ActionCallingContext();
            accSel.AddParameter("TYPE", "PROJECTS");

            CommandLineInterpreter cli = new CommandLineInterpreter();
            cli.Execute("selectionset", accSel);

            string projetosParam = "";
            accSel.GetParameter("PROJECTS", ref projetosParam);

            if (string.IsNullOrEmpty(projetosParam))
            {
                EplanDialog.MostrarAviso("Nenhum projeto selecionado.");
                return;
            }

            string[] projetos = projetosParam.Split(
                new char[] { ';' },
                StringSplitOptions.RemoveEmptyEntries);

            int sucesso = 0;
            int erro = 0;

            var form = new SelecionarEsquemaForm();
            if (form.ShowDialog() != DialogResult.OK)
            {
                // Usuário fechou com X ou não confirmou — encerra silenciosamente
                return;
            }
            string esquema = form.EsquemaSelecionado;

            foreach (string projetoPath in projetos)
            {
                string projectName = Path.GetFileNameWithoutExtension(projetoPath);

                Progress progress = new Progress("SimpleProgress");
                progress.SetAllowCancel(false);
                progress.SetTitle("Exportando: " + projectName);
                progress.ShowImmediately();

                try
                {
                    progress.BeginPart(100, projectName);

                    progress.SetActionText("Ativando projeto...");
                    cli.Execute(
                        "projectaction /PROJECTNAME:\"" + projetoPath + "\" /ACTION:activate");

                    System.Threading.Thread.Sleep(800);

                    PastaExportacao.Garantir(ExportBasePath, projetoPath);
                    string exportFile = projectName + ".pdf";

                    progress.SetActionText("Exportando PDF...");

                    ActionCallingContext accExport = new ActionCallingContext();
                    accExport.AddParameter("TYPE", "PDFPROJECTSCHEME");
                    accExport.AddParameter("PROJECTNAME", projetoPath);
                    accExport.AddParameter("EXPORTSCHEME", esquema);
                    accExport.AddParameter("BLACKWHITE", "1");
                    accExport.AddParameter("EXPORTFILE", exportFile);

                    if (!cli.Execute("export", accExport))
                        throw new InvalidOperationException("O EPLAN não concluiu a exportação do PDF de emissão. Esquema: " + esquema);

                    System.Threading.Thread.Sleep(2000);

                    progress.EndPart(true);
                    sucesso++;
                }
                catch (Exception ex)
                {
                    progress.EndPart(false);
                    erro++;

                    EplanDialog.MostrarErro("Erro ao exportar:\n" + projectName + "\n\n" + ex.Message);
                }
            }

            if (erro > 0)
                EplanDialog.MostrarAviso("Exportação finalizada.\n\n✔ Sucesso: " + sucesso + "\n✖ Erros: " + erro);
            else
                EplanDialog.MostrarSucesso("Exportação finalizada.\n\n✔ Sucesso: " + sucesso);
        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro("Erro geral: " + ex.Message);
        }
    }
}

public class SelecionarEsquemaForm : Form
{
    public string EsquemaSelecionado { get; private set; }

    // Paleta de cores baseada na interface do EPLAN
    private readonly Color corFundo = Color.FromArgb(45, 45, 48);
    private readonly Color corFundoInput = Color.FromArgb(30, 30, 30);
    private readonly Color corBorda = Color.FromArgb(70, 70, 75);
    private readonly Color corTexto = Color.FromArgb(220, 220, 220);
    private readonly Color corTextoLabel = Color.FromArgb(180, 180, 180);
    private readonly Color corBotaoOk = Color.FromArgb(30, 30, 30);
    private readonly Color corBotaoOkHover = Color.FromArgb(50, 50, 50);
    private readonly Color corBotaoCan = Color.FromArgb(63, 63, 70);
    private readonly Color corBotaoCanHov = Color.FromArgb(85, 85, 92);
    private readonly Color corDestaque = Color.FromArgb(0, 122, 204);

    private ComboBox combo;
    private Button btnOk;
    private Button btnCancelar;
    private Panel painelBotoes;
    private Label lblTitulo;
    private Label lblEsquema;

    public SelecionarEsquemaForm()
        : this("Exportação PDF", new string[]
        {
            "APTA_ANGLO_GOLD",
            "APTA_NOVO_NORDISK",
            "APTA_PADRAO",
            "APTA_REV_INTERNA",
            "APTA_AURA",
        })
    {
    }

    public SelecionarEsquemaForm(string titulo, string[] esquemas)
    {
        // ── Configurações da janela ──────────────────────────────
        Text = titulo;
        Width = 420;
        Height = 210;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = corFundo;
        ForeColor = corTexto;

        // ── Barra de título personalizada (cor escura) ───────────
        // O WinForms não permite pintar a barra nativa,
        // mas podemos remover a borda padrão e usar FixedDialog
        // para aproximar ao máximo do visual EPLAN.

        // ── Label: instrução ─────────────────────────────────────
        lblTitulo = new Label
        {
            Text = "Selecione o esquema desejado",
            Left = 16,
            Top = 16,
            Width = 370,
            Height = 18,
            Font = new Font("Segoe UI", 9f, FontStyle.Regular),
            ForeColor = corTextoLabel,
            BackColor = Color.Transparent
        };

        // ── Label: "Esquema:" ─────────────────────────────────────
        lblEsquema = new Label
        {
            Text = "Esquema:",
            Left = 16,
            Top = 44,
            Width = 80,
            Height = 16,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = corTextoLabel,
            BackColor = Color.Transparent
        };

        // ── ComboBox estilizado ───────────────────────────────────
        combo = new ComboBox
        {
            Left = 16,
            Top = 62,
            Width = 370,
            Height = 26,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f),
            BackColor = corFundoInput,
            ForeColor = corTexto
        };

        combo.Items.AddRange(esquemas);

        combo.SelectedIndex = 0;

        // Linha separadora antes dos botões
        var separador = new Panel
        {
            Left = 0,
            Top = 110,
            Width = 420,
            Height = 1,
            BackColor = corBorda
        };

        // ── Painel de botões (rodapé) ─────────────────────────────
        painelBotoes = new Panel
        {
            Left = 0,
            Top = 111,
            Width = 420,
            Height = 58,
            BackColor = Color.FromArgb(37, 37, 38)
        };

        btnOk = new Button
        {
            Text = "OK",
            Width = 88,
            Height = 30,
            Left = 204,
            Top = 13,
            FlatStyle = FlatStyle.Flat,
            BackColor = corBotaoOk,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9f),
            Cursor = Cursors.Hand
        };
        btnOk.FlatAppearance.BorderSize = 1;
        btnOk.FlatAppearance.MouseOverBackColor = corBotaoOkHover;

        btnCancelar = new Button
        {
            Text = "Cancelar",
            Width = 88,
            Height = 30,
            Left = 302,
            Top = 13,
            FlatStyle = FlatStyle.Flat,
            BackColor = corBotaoCan,
            ForeColor = corTexto,
            Font = new Font("Segoe UI", 9f),
            Cursor = Cursors.Hand
        };
        btnCancelar.FlatAppearance.BorderSize = 0;
        btnCancelar.FlatAppearance.MouseOverBackColor = corBotaoCanHov;

        // ── Eventos ───────────────────────────────────────────────
        btnOk.Click += (s, e) =>
        {
            if (combo.SelectedItem == null)
            {
                MessageBox.Show(
                    "Por favor, selecione um esquema.",
                    "Aviso",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
            EsquemaSelecionado = combo.SelectedItem.ToString();
            DialogResult = DialogResult.OK;
            Close();
        };

        btnCancelar.Click += (s, e) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        FormClosing += (s, e) =>
        {
            if (DialogResult != DialogResult.OK && DialogResult != DialogResult.Cancel)
                DialogResult = DialogResult.Cancel;
        };

        painelBotoes.Controls.Add(btnOk);
        painelBotoes.Controls.Add(btnCancelar);

        Controls.Add(lblTitulo);
        Controls.Add(lblEsquema);
        Controls.Add(combo);
        Controls.Add(separador);
        Controls.Add(painelBotoes);
    }
}
#endregion

#region DWGEMISSAO
public class ExportDWGEmissao
{
    private const string ExportBasePath =
    @"D:\Repositorios\$(PROJPROP_10013)\Documentos\Em Execução\Proj. Ele\Emissao\DWG";

    private static readonly System.Text.RegularExpressions.Regex NomeFolhaDWG =
        new System.Text.RegularExpressions.Regex(
            @"\A(?<cliente>.+)_FL_[0-9][^_]*(?:_(?<revisao>.*))?\z",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase |
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    [DeclareAction("ExportarDWG_EMISSAO")]
    public void Run(ActionCallingContext ctx)
    {
        try
        {
            ActionCallingContext accSel = new ActionCallingContext();
            accSel.AddParameter("TYPE", "PROJECTS");

            CommandLineInterpreter cli = new CommandLineInterpreter();
            cli.Execute("selectionset", accSel);

            string projetosParam = "";
            accSel.GetParameter("PROJECTS", ref projetosParam);


            if (string.IsNullOrEmpty(projetosParam))
            {
                EplanDialog.MostrarAviso("Nenhum projeto selecionado.");
                return;
            }

            string[] projetos = projetosParam.Split(
                new char[] { ';' },
                StringSplitOptions.RemoveEmptyEntries);

            string esquema;
            using (var form = new SelecionarEsquemaForm("Exportação DWG", new string[]
            {
                "DX.N_CLIENTE_+_FL_+_FOLHA",
                "DX.N_CLIENTE_+_FL_+_FOLHA_LINHAS"
            }))
            {
                if (form.ShowDialog() != DialogResult.OK)
                    return;

                // O pop-up mostra o nome do arquivo XML; o EPLAN exige o nome
                // interno do esquema (LEV2), sem o prefixo DX. e com espaços.
                esquema = form.EsquemaSelecionado == "DX.N_CLIENTE_+_FL_+_FOLHA"
                    ? "N_CLIENTE + FL + FOLHA"
                    : "N_CLIENTE + FL + FOLHA_LINHAS";
            }

            int sucesso = 0;
            int erro = 0;

            foreach (string projetoPath in projetos)
            {
                string projectName = Path.GetFileNameWithoutExtension(projetoPath);

                Progress progress = new Progress("SimpleProgress");
                progress.SetAllowCancel(false);
                progress.SetTitle("Exportando: " + projectName);
                progress.ShowImmediately();

                try
                {
                    progress.BeginPart(100, projectName);

                    progress.SetActionText("Ativando projeto...");
                    cli.Execute("projectaction /PROJECTNAME:\"" + projetoPath + "\" /ACTION:activate");

                    GstarCom.Aguardar(2500);

                    string exportFile = projectName + ".dwg";

                    string codigoProjeto = Path.GetFileName(projetoPath).Split('-')[0];

                    string pastaBase = Path.Combine(@"D:\Repositorios", codigoProjeto, @"Documentos\Em Execução\Proj. Ele\Emissao\DWG");

                    string pastaExportacao = Path.Combine(pastaBase, projectName);
                    PastaExportacao.Garantir(pastaExportacao, projetoPath);

                    foreach (string folhaAnterior in ListarFolhasDWG(pastaExportacao))
                        File.Delete(folhaAnterior);

                    progress.SetActionText("Exportando DWG...");

                    ActionCallingContext accExport = new ActionCallingContext();
                    accExport.AddParameter("TYPE", "DXFDWGPROJECTSCHEME");
                    accExport.AddParameter("PROJECTNAME", projetoPath);
                    // Nome tem que ser idêntico ao esquema cadastrado no EPLAN.
                    // Esquema inexistente não dá erro via script — só não exporta nada.
                    accExport.AddParameter("EXPORTSCHEME", esquema);
                    accExport.AddParameter("FORMAT", "DWG");
                    accExport.AddParameter("EXPORTFILE", exportFile);
                    DebugLog.Log("EXPORTAR DWG", projectName + " | Esquema: " + esquema);
                    if (!cli.Execute("export", accExport))
                        throw new InvalidOperationException("O EPLAN não concluiu a exportação DWG. Esquema: " + esquema);

                    List<string> listaArquivos = AguardarFolhasDWG(pastaExportacao, esquema);
                    string arquivoFinal = Path.Combine(pastaExportacao, ObterNomeDWGUnificado(listaArquivos));

                    progress.SetActionText("Abrindo GstarCAD e mesclando DWGs...");

                    string arquivoTemporario = Path.Combine(pastaExportacao, Guid.NewGuid().ToString("N") + ".dwg");
                    try
                    {
                        GstarHelper.MesclarDWGs(listaArquivos, arquivoTemporario);
                        File.Move(arquivoTemporario, arquivoFinal, true);
                        DebugLog.Log("GSTARCAD", "DWG unificado: " + arquivoFinal);
                    }
                    finally
                    {
                        try { File.Delete(arquivoTemporario); } catch { }
                    }

                    foreach (string arquivo in listaArquivos)
                    {
                        try
                        {
                            if (File.Exists(arquivo) && !arquivo.Equals(arquivoFinal, StringComparison.OrdinalIgnoreCase))
                            {
                                File.Delete(arquivo);
                            }
                        }
                        catch { }
                    }

                    progress.EndPart(true);
                    sucesso++;
                }
                catch (Exception ex)
                {
                    progress.EndPart(false);
                    erro++;

                    // ex.Message em chamadas COM tardias (via InvokeMember) costuma
                    // ser só o texto genérico do wrapper ("uma exceção foi acionada
                    // pelo destino de uma chamada"). O motivo real geralmente está
                    // na InnerException — mesmo tratamento já usado no export de
                    // PDF da plaqueta técnica.
                    string detalhe = ex.Message;
                    Exception interna = ex.InnerException;
                    while (interna != null)
                    {
                        detalhe += " | InnerException: " + interna.GetType().Name + ": " + interna.Message;
                        interna = interna.InnerException;
                    }

                    DebugLog.Log("ERRO EXPORTAR DWG", projectName + " -> " + detalhe);
                    EplanDialog.MostrarErro("Erro ao exportar:\n" + projectName + "\n\n" + detalhe);
                }
            }

            // Fecha o GstarCAD só aqui, uma vez, depois de processar todos os
            // projetos do lote — não a cada projeto (ver comentário em
            // GstarHelper.MesclarDWGs).
            GstarHelper.FecharGstarCAD();

            if (erro > 0)
                EplanDialog.MostrarAviso("Exportação finalizada.\n\n✔ Sucesso: " + sucesso + "\n✖ Erros: " + erro);
            else
                EplanDialog.MostrarSucesso("Exportação finalizada.\n\n✔ Sucesso: " + sucesso);
        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro("Erro geral: " + ex.Message);
        }
    }

    private static List<string> ListarFolhasDWG(string pasta)
    {
        return Directory.GetFiles(pasta, "*.dwg")
            .Where(arquivo => NomeFolhaDWG.IsMatch(Path.GetFileNameWithoutExtension(arquivo)))
            .ToList();
    }

    private static List<string> AguardarFolhasDWG(string pasta, string esquema)
    {
        for (int tentativa = 0; tentativa < 60; tentativa++)
        {
            GstarCom.Aguardar(1000);
            List<string> folhas = ListarFolhasDWG(pasta);
            if (folhas.Count == 0)
                continue;

            try
            {
                foreach (string folha in folhas)
                {
                    using (FileStream fs = new FileStream(folha, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                }
                return folhas;
            }
            catch (IOException) { }
        }

        throw new IOException("Nenhuma exportação de folhas DWG foi concluída em:\n" + pasta +
            "\n\nConfira o esquema '" + esquema + "' e se os DWGs da exportação estão liberados.");
    }

    private static string ObterNomeDWGUnificado(List<string> folhas)
    {
        var nomes = folhas.Select(folha =>
        {
            var partes = NomeFolhaDWG.Match(Path.GetFileNameWithoutExtension(folha));
            string numeroCliente = partes.Groups["cliente"].Value.Trim();
            string revisao = partes.Groups["revisao"].Value.Trim();
            return numeroCliente + (revisao.Length > 0 ? "_" + revisao : "") + ".dwg";
        }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        if (nomes.Length != 1)
            throw new InvalidOperationException("As folhas têm números de cliente ou revisões diferentes. " +
                "Nomes possíveis para o DWG unificado:\n" + string.Join("\n", nomes));

        return nomes[0];
    }
}

public static class GstarHelper
{
    public static void MesclarDWGs(List<string> arquivos, string arquivoFinal)
    {
        const double espacamentoX = 420.0;
        const double espacamentoY = 297.0;
        const int colunas = 4;

        // Documents.Add encerra o GstarCAD 2026 nesta instalação. Abrir o
        // modelo métrico em modo somente leitura permite gravar com SaveAs.
        string modelo = Path.Combine(Path.GetDirectoryName(GstarCom.ExePath), @"UserDataCache\Template\gcadiso.dwt");
        if (!File.Exists(modelo))
            throw new FileNotFoundException("Modelo métrico do GstarCAD não encontrado.", modelo);

        object gcad = null;
        object documents = null;
        object doc = null;
        object model = null;

        try
        {
            // Conecta (ou abre) sem congelar o EPLAN e só retorna quando o
            // GstarCAD já aceita comandos — ver GstarCom.Conectar.
            bool iniciouAgora;
            gcad = GstarCom.Conectar(null, out iniciouAgora);

            // Retry mantido para o caso RPC_S_CALL_FAILED (0x800706BE) logo
            // após um lote anterior; recusas por "ocupado" já são repetidas
            // pelo filtro OLE do GstarCom.
            Exception falhaPreparo = null;
            for (int tentativa = 1; tentativa <= 3; tentativa++)
            {
                try
                {
                    documents = gcad.GetType().InvokeMember("Documents", System.Reflection.BindingFlags.GetProperty, null, gcad, null);
                    DebugLog.Log("GSTARCAD", "Abrindo modelo para mesclar " + arquivos.Count + " folhas.");
                    doc = documents.GetType().InvokeMember("Open", System.Reflection.BindingFlags.InvokeMethod, null, documents, new object[] { modelo, true });
                    falhaPreparo = null;
                    break;
                }
                catch (Exception exPreparo)
                {
                    falhaPreparo = exPreparo;
                    DebugLog.Log("RETRY MESCLAR", "Tentativa " + tentativa + "/3 falhou ao abrir o modelo -> " + exPreparo.GetBaseException().Message);
                    SafeRelease(ref doc);
                    SafeRelease(ref documents);
                    GstarCom.Aguardar(1500);
                }
            }
            if (falhaPreparo != null)
            {
                throw falhaPreparo;
            }

            // Sem isto, inserir blocos com atributos (ATTDIA) ou proxy objects
            // (PROXYNOTICE/PROXYSHOW) pode abrir uma caixa de diálogo do
            // GstarCAD esperando clique do usuário. Mesmo ajuste já usado em
            // GstarPlaquetaHelper.AplicarSysVarsRecorte.
            AplicarSysVarsSilenciosas(doc);

            model = doc.GetType().InvokeMember("ModelSpace", System.Reflection.BindingFlags.GetProperty, null, doc, null);

            for (int i = 0; i < arquivos.Count; i++)
            {
                string arquivo = arquivos[i];

                if (!File.Exists(arquivo))
                    throw new FileNotFoundException("Folha DWG não encontrada para a junção.", arquivo);

                double col = i % colunas;
                double row = i / colunas;

                double x = col * espacamentoX;
                double y = -(row * espacamentoY);

                double[] ponto = new double[] { x, y, 0.0 };

                object bloco = null;
                try
                {
                    bloco = model.GetType().InvokeMember("InsertBlock", System.Reflection.BindingFlags.InvokeMethod, null, model,
                        new object[]
                        {
                            ponto,
                            arquivo,
                            1.0,
                            1.0,
                            1.0,
                            0.0
                        }
                    );
                }
                catch (Exception ex)
                {
                    throw new Exception("Falha ao inserir a folha DWG: " + arquivo, ex);
                }
                finally
                {
                    SafeRelease(ref bloco);
                }

                GstarCom.Bombear();
            }

            try
            {
                DebugLog.Log("GSTARCAD", "Salvando DWG unificado: " + arquivoFinal);
                doc.GetType().InvokeMember("SaveAs", System.Reflection.BindingFlags.InvokeMethod, null, doc, new object[] { arquivoFinal });
                if (new FileInfo(arquivoFinal).Length == 0)
                    throw new IOException("O DWG unificado está vazio.");
            }
            catch (Exception exSaveAs)
            {
                throw new Exception("Falha ao salvar DWG unificado (" + arquivoFinal + "): " + exSaveAs.Message, exSaveAs);
            }

            // Não fecha o GstarCAD aqui de propósito — mesmo motivo do
            // GstarPlaquetaHelper.RecortarPlaquetas: MesclarDWGs é chamado uma
            // vez POR PROJETO dentro do loop de ExportDWGEmissao.Run. Encerrar
            // (Quit) a cada chamada forçava o próximo projeto a relançar o
            // gcad.exe do zero, e um Quit ainda em andamento (processo não
            // totalmente encerrado) enquanto o próximo já tentava conectar era
            // a causa da falha "servidor RPC não disponível" com múltiplos
            // projetos selecionados. Fica aberto entre projetos; feche uma
            // única vez ao final do lote com FecharGstarCAD().
        }
        finally
        {
            SafeRelease(ref model);
            if (doc != null)
            {
                try
                {
                    doc.GetType().InvokeMember("Close", System.Reflection.BindingFlags.InvokeMethod, null, doc, new object[] { false });
                }
                catch (Exception exClose)
                {
                    DebugLog.Log("ERRO CLOSE", exClose.GetBaseException().Message);
                }
            }
            SafeRelease(ref doc);
            SafeRelease(ref documents);
            SafeRelease(ref gcad);
        }
    }

    // Chamado uma vez, depois de processar todos os projetos do lote (não
    // dentro de MesclarDWGs, que roda uma vez por projeto — ver comentário
    // lá). Se não houver instância aberta, não faz nada.
    public static void FecharGstarCAD()
    {
        GstarCom.Fechar("DWG Emissão");
    }

    private static void AplicarSysVarsSilenciosas(object doc)
    {
        DefinirVariavel(doc, "FILEDIA", 0);
        DefinirVariavel(doc, "CMDDIA", 0);
        DefinirVariavel(doc, "PROXYNOTICE", 0);
        DefinirVariavel(doc, "PROXYSHOW", 0);
        DefinirVariavel(doc, "ATTDIA", 0);
        DefinirVariavel(doc, "NOMUTT", 1);
        DefinirVariavel(doc, "FIELDEVAL", 0);
        DefinirVariavel(doc, "ISAVEBAK", 0);
    }

    private static void DefinirVariavel(object doc, string nome, object valor)
    {
        try
        {
            doc.GetType().InvokeMember(
                "SetVariable",
                System.Reflection.BindingFlags.InvokeMethod,
                null,
                doc,
                new object[] { nome, valor });
        }
        catch (Exception ex)
        {
            DebugLog.Log("SETVAR", nome + "=" + valor + " -> " + ex.Message);
        }
    }

    private static void SafeRelease(ref object obj)
    {
        try
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                Marshal.ReleaseComObject(obj);
            }
        }
        catch { }

        obj = null;
    }
}
#endregion

#region LISTAMATERIAL
public class ExportListaMaterial
{
    private const string EsquemaListaMaterial = "APTA - Lista de Compras_rev3";
    private const string ExportBasePath =
    @"Z:\09 - Controles de Projeto\$(PROJPROP_10013)\Listas de Compras";

    // Destino da planilha consolidada enviada ao SIGES
    private const string PastaSuprimentos = @"Z:\12 - Suprimentos";
    private const string NomeBaseSiges = "Controle de Compras";

    [DeclareAction("Exportar_Lista_Material")]
    public void Run(ActionCallingContext ctx)
    {
        try
        {
            var codigosAfetados = new HashSet<string>();
            ActionCallingContext accSel = new ActionCallingContext();
            accSel.AddParameter("TYPE", "PROJECTS");

            CommandLineInterpreter cli = new CommandLineInterpreter();
            cli.Execute("selectionset", accSel);

            string projetosParam = "";
            accSel.GetParameter("PROJECTS", ref projetosParam);

            if (string.IsNullOrEmpty(projetosParam))
            {
                EplanDialog.MostrarAviso("Nenhum projeto selecionado.");
                return;
            }

            string[] projetos = projetosParam.Split(
                new char[] { ';' },
                StringSplitOptions.RemoveEmptyEntries);

            int sucesso = 0;
            int erro = 0;

            foreach (string projetoPath in projetos)
            {
                string projectName = Path.GetFileNameWithoutExtension(projetoPath);

                Progress progress = new Progress("SimpleProgress");
                progress.SetAllowCancel(false);
                progress.SetTitle("Exportando: " + projectName);
                progress.ShowImmediately();

                try
                {
                    progress.BeginPart(100, projectName);

                    progress.SetActionText("Ativando projeto...");
                    cli.Execute(
                        "projectaction /PROJECTNAME:\"" + projetoPath + "\" /ACTION:activate");

                    System.Threading.Thread.Sleep(800);

                    string pasta = PastaExportacao.Garantir(ExportBasePath, projetoPath);
                    string exportFile = Path.Combine(pasta, projectName + ".xlsx");

                    progress.SetActionText("Exportando Excel...");

                    ActionCallingContext accLabel = new ActionCallingContext();
                    accLabel.AddParameter("PROJECTNAME", projetoPath);
                    accLabel.AddParameter("configscheme", EsquemaListaMaterial);
                    accLabel.AddParameter("filterscheme", "");
                    accLabel.AddParameter("sortscheme", "");
                    accLabel.AddParameter("language", "pt_BR");
                    accLabel.AddParameter("destinationfile", exportFile);
                    accLabel.AddParameter("recrepeat", "1");
                    accLabel.AddParameter("taskrepeat", "1");
                    accLabel.AddParameter("showoutput", "0");
                    accLabel.AddParameter("type", "PROJECT");

                    if (!cli.Execute("label", accLabel))
                        throw new InvalidOperationException(EplanDialog.DetalharFalha(accLabel,
                            "O EPLAN não concluiu a exportação da lista de material. Esquema: " + EsquemaListaMaterial));
                    System.Threading.Thread.Sleep(2000);
                    if (!File.Exists(exportFile))
                        throw new FileNotFoundException("A lista de material não foi gravada em: " + exportFile, exportFile);
                    progress.EndPart(true);
                    sucesso++;
                    codigosAfetados.Add(projectName.Split('-')[0].Trim());
                }
                catch (Exception ex)
                {
                    progress.EndPart(false);
                    erro++;

                    EplanDialog.MostrarErro("Erro ao exportar:\n" + projectName + "\n\n" + ex.Message);
                }
            }


            // ── Consolidação automática após exportação ────────────
            int consolidadoOk = 0;
            int consolidadoErro = 0;
            var consolidados = new Dictionary<string, string>(); // código → arquivo consolidado
            Progress progressConsolidacao = null;
            if (codigosAfetados.Count > 0)
            {
                progressConsolidacao = new Progress("SimpleProgress");
                progressConsolidacao.SetAllowCancel(false);
                progressConsolidacao.SetTitle("Consolidando planilha total");
                progressConsolidacao.ShowImmediately();
            }

            foreach (string cod in codigosAfetados)
            {
                string pastaListas = Path.Combine(
                    @"Z:\09 - Controles de Projeto", cod,
                    @"Listas de Compras");

                try
                {
                    if (progressConsolidacao != null)
                    {
                        progressConsolidacao.BeginPart(100, "Projeto " + cod);
                        progressConsolidacao.SetActionText("Consolidando lista de compras do projeto " + cod + "...");
                    }

                    string arquivoConsolidado = ExcelConsolidador.Consolidar(pastaListas, cod, false);
                    if (progressConsolidacao != null)
                        progressConsolidacao.EndPart(true);

                    if (!string.IsNullOrEmpty(arquivoConsolidado))
                    {
                        consolidadoOk++;
                        consolidados[cod] = arquivoConsolidado;
                    }
                }
                catch (Exception exCons)
                {
                    if (progressConsolidacao != null)
                    {
                        try { progressConsolidacao.EndPart(false); } catch { }
                    }

                    consolidadoErro++;
                    EplanDialog.MostrarErro(
                        "Erro na consolidação do projeto " + cod + ":\n" + exCons.Message);
                }
            }

            // ── Envio opcional ao SIGES (Suprimentos) ──────────────
            int enviadosSiges = 0;
            foreach (var par in consolidados)
            {
                if (EnviarParaSiges(par.Key, par.Value))
                    enviadosSiges++;
            }

            string linhaSiges = consolidados.Count > 0
                ? "\nEnviadas ao SIGES: " + enviadosSiges
                : "";

            if (erro == 0 && consolidadoErro == 0 && codigosAfetados.Count > 0)
            {
                EplanDialog.MostrarSucesso(
                    "Consolidação concluída.\n\n" +
                    "Planilhas consolidadas: " + consolidadoOk +
                    linhaSiges);
            }
            else if (erro > 0 || consolidadoErro > 0)
            {
                EplanDialog.MostrarAviso(
                    "Processo finalizado com avisos.\n\n" +
                    "Exportações com sucesso: " + sucesso + "\n" +
                    "Erros de exportação: " + erro + "\n" +
                    "Planilhas consolidadas: " + consolidadoOk + "\n" +
                    "Erros de consolidação: " + consolidadoErro +
                    linhaSiges);
            }
        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro("Erro geral: " + ex.Message);
        }
    }

    // Pergunta se a planilha consolidada deve ir para o SIGES; se sim,
    // pede o complemento do nome e copia para a pasta de Suprimentos.
    // Retorna true se o arquivo foi copiado.
    private bool EnviarParaSiges(string codigoProjeto, string arquivoConsolidado)
    {
        if (!EplanDialog.Perguntar(
                "Deseja enviar a planilha consolidada do projeto " + codigoProjeto +
                " para o SIGES?",
                "Enviar para o SIGES"))
            return false;

        try
        {
            string prefixo = codigoProjeto + " - " + NomeBaseSiges + " - ";
            string nomeArquivo;
            using (var form = new NomePlanilhaSigesForm(prefixo))
            {
                if (form.ShowDialog() != DialogResult.OK)
                    return false;
                nomeArquivo = prefixo + form.Complemento + ".xlsx";
            }

            if (!Directory.Exists(PastaSuprimentos))
                throw new Exception("Pasta de Suprimentos não encontrada:\n" + PastaSuprimentos);

            string destino = Path.Combine(PastaSuprimentos, nomeArquivo);

            if (File.Exists(destino) && !EplanDialog.Perguntar(
                    "Já existe um arquivo com este nome em Suprimentos:\n\n" +
                    nomeArquivo + "\n\nDeseja substituí-lo?",
                    "Arquivo existente"))
                return false;

            File.Copy(arquivoConsolidado, destino, true);
            return true;
        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro(
                "Erro ao enviar a planilha do projeto " + codigoProjeto + " para o SIGES:\n" + ex.Message);
            return false;
        }
    }
}

// Pop-up para escolher o complemento do nome da planilha enviada ao SIGES.
public class NomePlanilhaSigesForm : Form
{
    private const string OpcaoManual = "Outro (digitar manualmente)";

    public string Complemento { get; private set; }

    private readonly Color corFundo = Color.FromArgb(45, 45, 48);
    private readonly Color corFundoInput = Color.FromArgb(30, 30, 30);
    private readonly Color corBorda = Color.FromArgb(70, 70, 75);
    private readonly Color corTexto = Color.FromArgb(220, 220, 220);
    private readonly Color corTextoLabel = Color.FromArgb(180, 180, 180);
    private readonly Color corBotaoOk = Color.FromArgb(30, 30, 30);
    private readonly Color corBotaoOkHover = Color.FromArgb(50, 50, 50);
    private readonly Color corBotaoCan = Color.FromArgb(63, 63, 70);
    private readonly Color corBotaoCanHov = Color.FromArgb(85, 85, 92);
    private readonly Color corDestaque = Color.FromArgb(0, 122, 204);

    private readonly string prefixo;
    private ComboBox combo;
    private TextBox txtManual;
    private Label lblPrevia;

    public NomePlanilhaSigesForm(string prefixo)
    {
        this.prefixo = prefixo;

        Text = "Enviar para o SIGES";
        Width = 460;
        Height = 290;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = corFundo;
        ForeColor = corTexto;

        var lblTitulo = new Label
        {
            Text = "Escolha o complemento do nome da planilha",
            Left = 16, Top = 16, Width = 410, Height = 18,
            Font = new Font("Segoe UI", 9f),
            ForeColor = corTextoLabel,
            BackColor = Color.Transparent
        };

        var lblComplemento = new Label
        {
            Text = "Complemento:",
            Left = 16, Top = 44, Width = 120, Height = 16,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = corTextoLabel,
            BackColor = Color.Transparent
        };

        combo = new ComboBox
        {
            Left = 16, Top = 62, Width = 410, Height = 26,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f),
            BackColor = corFundoInput,
            ForeColor = corTexto
        };
        combo.Items.AddRange(new string[] { "Original", "Aditivo 01", "Aditivo 02", OpcaoManual });
        combo.SelectedIndex = 0;

        txtManual = new TextBox
        {
            Left = 16, Top = 96, Width = 410, Height = 24,
            Font = new Font("Segoe UI", 9f),
            BackColor = corFundoInput,
            ForeColor = corTexto,
            BorderStyle = BorderStyle.FixedSingle,
            Enabled = false
        };

        var lblNome = new Label
        {
            Text = "Nome do arquivo:",
            Left = 16, Top = 132, Width = 150, Height = 16,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = corTextoLabel,
            BackColor = Color.Transparent
        };

        lblPrevia = new Label
        {
            Left = 16, Top = 150, Width = 410, Height = 32,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = corDestaque,
            BackColor = Color.Transparent
        };

        var separador = new Panel
        {
            Left = 0, Top = 192, Width = 460, Height = 1,
            BackColor = corBorda
        };

        var painelBotoes = new Panel
        {
            Left = 0, Top = 193, Width = 460, Height = 58,
            BackColor = Color.FromArgb(37, 37, 38)
        };

        var btnOk = new Button
        {
            Text = "Enviar",
            Width = 88, Height = 30, Left = 244, Top = 13,
            FlatStyle = FlatStyle.Flat,
            BackColor = corBotaoOk,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9f),
            Cursor = Cursors.Hand
        };
        btnOk.FlatAppearance.BorderSize = 1;
        btnOk.FlatAppearance.MouseOverBackColor = corBotaoOkHover;

        var btnCancelar = new Button
        {
            Text = "Cancelar",
            Width = 88, Height = 30, Left = 342, Top = 13,
            FlatStyle = FlatStyle.Flat,
            BackColor = corBotaoCan,
            ForeColor = corTexto,
            Font = new Font("Segoe UI", 9f),
            Cursor = Cursors.Hand
        };
        btnCancelar.FlatAppearance.BorderSize = 0;
        btnCancelar.FlatAppearance.MouseOverBackColor = corBotaoCanHov;

        // ── Eventos ───────────────────────────────────────────────
        combo.SelectedIndexChanged += (s, e) =>
        {
            bool manual = combo.SelectedItem.ToString() == OpcaoManual;
            txtManual.Enabled = manual;
            if (manual) txtManual.Focus();
            AtualizarPrevia();
        };
        txtManual.TextChanged += (s, e) => AtualizarPrevia();

        btnOk.Click += (s, e) =>
        {
            string complemento = ComplementoAtual();
            if (string.IsNullOrEmpty(complemento))
            {
                EplanDialog.MostrarAviso("Digite o complemento do nome.");
                return;
            }
            Complemento = complemento;
            DialogResult = DialogResult.OK;
            Close();
        };

        btnCancelar.Click += (s, e) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        FormClosing += (s, e) =>
        {
            if (DialogResult != DialogResult.OK && DialogResult != DialogResult.Cancel)
                DialogResult = DialogResult.Cancel;
        };

        AcceptButton = btnOk;
        CancelButton = btnCancelar;

        painelBotoes.Controls.Add(btnOk);
        painelBotoes.Controls.Add(btnCancelar);

        Controls.Add(lblTitulo);
        Controls.Add(lblComplemento);
        Controls.Add(combo);
        Controls.Add(txtManual);
        Controls.Add(lblNome);
        Controls.Add(lblPrevia);
        Controls.Add(separador);
        Controls.Add(painelBotoes);

        AtualizarPrevia();
    }

    // Complemento escolhido, sem caracteres inválidos para nome de arquivo.
    private string ComplementoAtual()
    {
        string texto = combo.SelectedItem.ToString() == OpcaoManual
            ? txtManual.Text
            : combo.SelectedItem.ToString();

        foreach (char c in Path.GetInvalidFileNameChars())
            texto = texto.Replace(c.ToString(), "");

        return texto.Trim();
    }

    private void AtualizarPrevia()
    {
        lblPrevia.Text = prefixo + ComplementoAtual() + ".xlsx";
    }
}
#endregion

#region CONSOLIDAR

// ─────────────────────────────────────────────────────────────────────────────
// ExcelConsolidador
// Lê todos os .xlsx / .xlsm da pasta "Listas de Materiais", consolida por Código
// (somando Qntd Proj.), e gera "XXXX - Controle Consolidado de Compras.xlsx"
// na pasta pai (Controle do Projeto).
// Usa COM do Excel via late-binding — mesma técnica do GstarHelper.
// ─────────────────────────────────────────────────────────────────────────────
public static class ExcelConsolidador
{
    private const string CaminhoModeloRev3 =
        @"Z:\100 - Data\Modelos\Controle_de_Compras_rev3.xlsx";

    private const int HeaderRow = 5;
    private const int FirstDataRow = 6;
    private const int LastDataRowRev3 = 205;
    private const int LastValidationRow = 5000; // mantido apenas pelo gerador legado não utilizado
    private const string CampoCodigo = "Código";
    private const string CampoQuantidade = "Qntd Proj.";

    // ── Ordem das colunas no arquivo de saída ─────────────────────
    private static readonly string[] ColunasOrdem = new[]
    {
        "Código", "Fabricante", "Produto / Item", "Qntd Proj.",
        "Comprado Antecipado", "Separado Estoque", "Comprado Após Aprovação",
        "Pendente de Compra", "Fornecedor", "Status", "Ordem de Compra",
        "Data da Compra", "Data Prevista Entrega", "Data Real Entrega",
        "Prioridade", "Nota Fiscal", "Observação", "Comprador", "Rank (auto)"
    };

    // ── Listas para validação (dropdowns) ────────────────────────
    private static readonly string[] ListaStatus =
        { "Solicitado", "Cotação", "Comprado", "Entregue", "Concluído", "Cancelado" };

    private static readonly string[] ListaFinalidade =
        { "Industrialização", "Revenda", "Circulação", "Uso e consumo" };

    private static readonly string[] ListaComprador =
        { "Nádia Fernades", "Bruno Rosa", "Tatiane Souza", "Thamiris Laurindo",
          "Eduardo Pena", "Aline Rosa", "Alicia Silva", "Karen Braga" };

    private static readonly string[] ListaSolicitante =
        { "Kennedy Pereira", "Maick Machado", "Guilherme Pezzini",
          "Jackson Santos", "Aécio Junio", "Felipe Sá",
          "Marcos Oliveira", "Arthur Ribeiro",
          "Álvaro Ávila", "Bruno Rosa", "Alessandro Melo" };

    // ── Mapeamento cabeçalho normalizado → nome de exibição ──────
    private static readonly Dictionary<string, string> MapaColunas =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "codigo",                    "Código"               },
            { "produto / item",            "Produto / Item"       },
            { "produto",                   "Produto / Item"       },
            { "quantidade",                "Qntd Proj."           },
            { "qtd",                       "Qntd Proj."           },
            { "qntd",                      "Qntd Proj."           },
            { "qntd proj.",                "Qntd Proj."           },
            { "qntd proj",                 "Qntd Proj."           },
            { "qntd. proj.",               "Qntd Proj."           },
            { "comprado antecipado",       "Comprado Antecipado"  },
            { "separado estoque",          "Separado Estoque"     },
            { "comprado apos aprovacao",   "Comprado Após Aprovação" },
            { "pendente de compra",        "Pendente de Compra"   },
            { "fabricante",                "Fabricante"           },
            { "fornecedor",                "Fornecedor"           },
            { "ordem de compra",           "Ordem de Compra"      },
            { "ordem compra",              "Ordem de Compra"      },
            { "nota fiscal",               "Nota Fiscal"          },
            { "nf",                        "Nota Fiscal"          },
            { "solicitante",               "Solicitante"          },
            { "comprador",                 "Comprador"            },
            { "data da compra",            "Data da Compra"       },
            { "data prevista entrega",     "Data Prevista Entrega"},
            { "data real entrega",         "Data Real Entrega"    },
            { "status",                    "Status"               },
            { "valor unitario (r$)",       "Valor Unitário (R$)"  },
            { "valor total (r$)",          "Valor Total (R$)"     },
            { "observacao",                "Observação"           },
            { "finalidade",                "Finalidade"           },
            { "prioridade",                "Prioridade"           },
            { "rank (auto)",               "Rank (auto)"          },
        };

    // ─────────────────────────────────────────────────────────────
    // Ponto de entrada público
    // ─────────────────────────────────────────────────────────────
    public static void Consolidar(string pastaListasPorPainel, string codigoProjeto)
    {
        Consolidar(pastaListasPorPainel, codigoProjeto, true);
    }

    public static string Consolidar(string pastaListasPorPainel, string codigoProjeto, bool mostrarMensagemSucesso)
    {
        if (!Directory.Exists(pastaListasPorPainel))
            throw new Exception("Pasta 'Listas de Materiais' não encontrada:\n" + pastaListasPorPainel);

        string arquivoSaida = Path.Combine(
            pastaListasPorPainel,
            codigoProjeto + " - Controle de Compras.xlsx");

        string[] arquivos = Directory.GetFiles(pastaListasPorPainel)
            .Where(f =>
            {
                string n = Path.GetFileName(f);
                string ext = Path.GetExtension(f).ToLowerInvariant();
                return (ext == ".xlsx" || ext == ".xlsm") &&
                       !n.StartsWith("~$") &&
                       n.IndexOf("Controle Consolidado", StringComparison.OrdinalIgnoreCase) < 0 &&
                       !Path.GetFullPath(f).Equals(
                           Path.GetFullPath(arquivoSaida),
                           StringComparison.OrdinalIgnoreCase);
            }).ToArray();

        if (arquivos.Length == 0)
            return null;

        object xlApp = null;
        bool xlCriado = false;

        try
        {
            try { xlApp = ComHelper.GetActiveObject("Excel.Application"); }
            catch
            {
                Type t = Type.GetTypeFromProgID("Excel.Application");
                if (t == null)
                    throw new Exception("Microsoft Excel não encontrado.\n" + "Instale o Excel para usar a consolidação automática.");
                xlApp = Activator.CreateInstance(t);
                xlCriado = true;
            }

            // Só altera visibilidade/atualização quando criamos o Excel;
            // caso já exista uma sessão aberta não interferimos no ambiente do usuário.
            if (xlCriado)
            {
                XlSet(xlApp, "Visible", false);
                XlSet(xlApp, "ScreenUpdating", false);
            }
            XlSet(xlApp, "DisplayAlerts", false);

            if (!File.Exists(CaminhoModeloRev3))
                throw new Exception(
                    "O modelo REV3 não foi encontrado no caminho configurado:\n\n" +
                    CaminhoModeloRev3);

            // ── Leitura e consolidação ────────────────────────────
            var consolidado = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            var ordemCodigos = new List<string>();

            foreach (string arquivo in arquivos)
                LerArquivo(arquivo, xlApp, consolidado, ordemCodigos);

            if (ordemCodigos.Count == 0)
                return null;

            // ── Geração do arquivo de saída ───────────────────────
            int capacidadeRev3 = LastDataRowRev3 - FirstDataRow + 1;
            if (ordemCodigos.Count > capacidadeRev3)
                throw new Exception(
                    "A consolidação possui " + ordemCodigos.Count + " itens, mas o modelo REV3 " +
                    "comporta " + capacidadeRev3 + " linhas. Amplie a tabela tblCompras " +
                    "antes de substituir o consolidado atual.");

            if (File.Exists(arquivoSaida))
            {
                try { File.Delete(arquivoSaida); }
                catch
                {
                    throw new Exception("Não foi possível substituir o arquivo consolidado.\n\n" + "Feche a planilha se ela estiver aberta no Excel:\n" + arquivoSaida);
                }
            }

            GerarConsolidadoRev3(
                arquivoSaida,
                CaminhoModeloRev3,
                codigoProjeto,
                consolidado,
                ordemCodigos,
                xlApp);

            if (mostrarMensagemSucesso)
                EplanDialog.MostrarSucesso("Consolidação concluída!\n\nArquivo gerado em:\n" + arquivoSaida);

            return arquivoSaida;
        }
        catch (System.Reflection.TargetInvocationException tie)
        {
            Exception inner = tie.InnerException ?? tie;
            throw new Exception(inner.Message, inner);
        }
        finally
        {
            try { XlSet(xlApp, "DisplayAlerts", true); } catch { }
            if (xlCriado)
            {
                try { XlSet(xlApp, "ScreenUpdating", true); } catch { }
                try { XlSet(xlApp, "Visible", true); } catch { }
                try { XlCall(xlApp, "Quit"); } catch { }
            }

            if (xlApp != null && Marshal.IsComObject(xlApp))
                Marshal.ReleaseComObject(xlApp);

            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    // ─────────────────────────────────────────────────────────────
    // Leitura de um arquivo de origem
    // ─────────────────────────────────────────────────────────────
    private static void LerArquivo(string caminho, object xlApp, Dictionary<string, Dictionary<string, object>> consolidado, List<string> ordem)
    {
        object wb = null;
        try
        {
            object wbs = XlGet(xlApp, "Workbooks");
            // Open(Filename, UpdateLinks=0, ReadOnly=true)
            wb = XlCall(wbs, "Open", caminho, 0, true);

            object sheets = XlGet(wb, "Sheets");
            // Procura primeiro a aba principal da REV3.
            int sheetCount = Convert.ToInt32(XlGet(sheets, "Count"));
            object ws = null;
            try { ws = XlItem(sheets, "CONTROLE DE COMPRAS"); }
            catch { }

            for (int s = 1; s <= sheetCount; s++)
            {
                if (ws != null) break;
                object sh = XlItem(sheets, s);
                string shName = XlGet(sh, "Name").ToString();
                if (!shName.Equals("Planilha1", StringComparison.OrdinalIgnoreCase))
                { ws = sh; break; }
                XlRelease(ref sh);
            }
            if (ws == null) ws = XlItem(sheets, 1);

            object usedRange = XlGet(ws, "UsedRange");
            object usedRows = XlGet(usedRange, "Rows");
            object usedCols = XlGet(usedRange, "Columns");
            int totalLinhas = Convert.ToInt32(XlGet(usedRows, "Count"));
            int totalColunas = Convert.ToInt32(XlGet(usedCols, "Count"));
            XlRelease(ref usedRows);
            XlRelease(ref usedCols);
            XlRelease(ref usedRange);

            // Localiza linha de cabeçalho
            int headerRow = -1;
            for (int r = 1; r <= Math.Min(25, totalLinhas) && headerRow < 0; r++)
            {
                for (int c = 1; c <= totalColunas; c++)
                {
                    string v = NormalizarCabecalho(CellStr(ws, r, c));
                    if (v == "codigo" || v == "produto" ||
                        v.StartsWith("quantidade") || v == "produto / item" ||
                        v == "qntd proj." || v == "qntd proj")
                    { headerRow = r; break; }
                }
            }
            if (headerRow < 0) return;

            // Mapeia índice de coluna → nome interno
            var colMap = new Dictionary<int, string>();
            for (int c = 1; c <= totalColunas; c++)
            {
                string h = NormalizarCabecalho(CellStr(ws, headerRow, c));
                string nome;
                if (MapaColunas.TryGetValue(h, out nome))
                    colMap[c] = nome;
            }

            // Localiza colunas obrigatórias
            int colCod = -1, colQtd = -1;
            foreach (var kv in colMap)
            {
                if (kv.Value == CampoCodigo) colCod = kv.Key;
                if (kv.Value == CampoQuantidade) colQtd = kv.Key;
            }
            if (colCod < 0) return;

            // Lê linhas de dados
            for (int r = headerRow + 1; r <= totalLinhas; r++)
            {
                string codigo = CellStr(ws, r, colCod).Trim();
                if (string.IsNullOrEmpty(codigo) || codigo == "###") continue;

                double qtd = 0;
                if (colQtd > 0)
                    qtd = CellDouble(ws, r, colQtd);

                if (consolidado.ContainsKey(codigo))
                {
                    // Soma quantidade do projeto
                    double qtdAtual = 0;
                    object qtdObj;
                    if (consolidado[codigo].TryGetValue(CampoQuantidade, out qtdObj))
                        qtdAtual = ParseNumero(qtdObj);
                    consolidado[codigo][CampoQuantidade] = qtdAtual + qtd;
                }
                else
                {
                    var linha = new Dictionary<string, object>();
                    linha[CampoCodigo] = codigo;
                    linha[CampoQuantidade] = qtd;

                    foreach (var kv in colMap)
                    {
                        if (kv.Value == CampoCodigo || kv.Value == CampoQuantidade) continue;
                        if (kv.Value == "Pendente de Compra" ||
                            kv.Value == "Prioridade" ||
                            kv.Value == "Rank (auto)")
                            continue; // campos calculados pela REV3

                        if (kv.Value == "Comprado Antecipado" ||
                            kv.Value == "Separado Estoque" ||
                            kv.Value == "Comprado Após Aprovação")
                            linha[kv.Value] = CellDouble(ws, r, kv.Key);
                        else
                            linha[kv.Value] = CellStr(ws, r, kv.Key);
                    }

                    consolidado[codigo] = linha;
                    ordem.Add(codigo);
                }
            }

            XlRelease(ref ws);
        }
        finally
        {
            if (wb != null)
            {
                try { XlCall(wb, "Close", false); } catch { }
                XlRelease(ref wb);
            }
        }
    }

    // ─────────────────────────────────────────────────────────────
    // Geração do arquivo consolidado formatado
    // ─────────────────────────────────────────────────────────────
    private static void GerarConsolidadoRev3(
        string caminhoSaida,
        string caminhoModeloRev3,
        string codigoProjeto,
        Dictionary<string, Dictionary<string, object>> dados,
        List<string> ordem,
        object xlApp)
    {
        int capacidade = LastDataRowRev3 - FirstDataRow + 1;
        if (ordem.Count > capacidade)
        {
            throw new Exception(
                "A consolidação possui " + ordem.Count + " itens, mas o modelo REV3 " +
                "comporta " + capacidade + " linhas (linhas " + FirstDataRow + " a " +
                LastDataRowRev3 + ").\n\nAmplie a tabela tblCompras no modelo REV3.");
        }

        // A própria exportação REV3 é o modelo. A cópia mantém integralmente:
        // CONTROLE DE COMPRAS, PONTOS DE ATENÇÃO, LISTAS, tabelas, fórmulas,
        // validações, nomes definidos, imagens e formatação condicional.
        File.Copy(caminhoModeloRev3, caminhoSaida, true);

        object wb = null;
        object sheets = null;
        object wsData = null;

        try
        {
            object wbs = XlGet(xlApp, "Workbooks");
            try { wb = XlCall(wbs, "Open", caminhoSaida, 0, false); }
            finally { XlRelease(ref wbs); }

            sheets = XlGet(wb, "Sheets");
            wsData = XlItem(sheets, "CONTROLE DE COMPRAS");

            // Limpa somente as colunas de entrada. As colunas calculadas H, O e S
            // permanecem intactas para manter as fórmulas da REV3.
            foreach (string intervalo in new[]
            {
                "A6:G205", "I6:N205", "P6:R205"
            })
            {
                object rng = GetRange(wsData, intervalo);
                try { XlCall(rng, "ClearContents"); }
                finally { XlRelease(ref rng); }
            }

            // Identificação do consolidado no cabeçalho do modelo.
            SetCelula(wsData, 3, 2, codigoProjeto);

            // Mapeia os cabeçalhos reais da REV3. Isso evita depender apenas da
            // posição das colunas e tolera pequenos ajustes futuros no layout.
            var colunasSaida = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int col = 1; col <= ColunasOrdem.Length; col++)
            {
                string normalizado = NormalizarCabecalho(CellStr(wsData, HeaderRow, col));
                string campo;
                if (MapaColunas.TryGetValue(normalizado, out campo))
                    colunasSaida[campo] = col;
            }

            foreach (string campoObrigatorio in new[]
            {
                "Código", "Produto / Item", "Qntd Proj.", "Fabricante"
            })
            {
                if (!colunasSaida.ContainsKey(campoObrigatorio))
                    throw new Exception(
                        "Coluna obrigatória não encontrada no modelo REV3: " + campoObrigatorio);
            }

            int linhaAtual = FirstDataRow;
            foreach (string codigo in ordem)
            {
                Dictionary<string, object> linha;
                if (!dados.TryGetValue(codigo, out linha)) continue;

                foreach (string campo in ColunasOrdem)
                {
                    // Fórmulas nativas da REV3: não substituir por valores.
                    if (campo == "Pendente de Compra" ||
                        campo == "Prioridade" ||
                        campo == "Rank (auto)")
                        continue;

                    int col;
                    if (!colunasSaida.TryGetValue(campo, out col)) continue;

                    object valor = null;
                    linha.TryGetValue(campo, out valor);

                    if (campo == "Código")
                        valor = codigo;

                    if (campo == "Status")
                        valor = PadronizarStatus(valor);

                    bool numerico = campo == CampoQuantidade ||
                                    campo == "Comprado Antecipado" ||
                                    campo == "Separado Estoque" ||
                                    campo == "Comprado Após Aprovação";

                    if (numerico)
                    {
                        double numero = ParseNumero(valor);
                        if (campo == CampoQuantidade || Math.Abs(numero) > 0.0000001)
                            SetCelulaNum(wsData, linhaAtual, col, numero);
                        else
                            SetCelula(wsData, linhaAtual, col, "");
                    }
                    else
                    {
                        SetCelula(
                            wsData,
                            linhaAtual,
                            col,
                            valor != null ? valor.ToString() : "");
                    }
                }

                linhaAtual++;
            }

            try { XlCall(xlApp, "CalculateFull"); } catch { }
            XlCall(wb, "Save");
        }
        finally
        {
            XlRelease(ref wsData);
            XlRelease(ref sheets);
            if (wb != null)
            {
                try { XlCall(wb, "Close", false); } catch { }
                XlRelease(ref wb);
            }
        }
    }

    private static string PadronizarStatus(object valor)
    {
        string status = valor != null ? valor.ToString().Trim() : "";
        if (status.Length == 0) return "A SOLICITAR";

        switch (NormalizarCabecalho(status))
        {
            case "cotacao": return "EM COTAÇÃO";
            case "comprado": return "PEDIDO REALIZADO";
            case "solicitado": return "SOLICITADO";
            case "entregue": return "ENTREGUE";
            case "concluido": return "CONCLUÍDO";
            case "cancelado": return "CANCELADO";
            case "a solicitar": return "A SOLICITAR";
            case "em cotacao": return "EM COTAÇÃO";
            case "aguardando aprovacao": return "AGUARDANDO APROVAÇÃO";
            case "pedido realizado": return "PEDIDO REALIZADO";
            case "entrega parcial": return "ENTREGA PARCIAL";
            default: return status.ToUpperInvariant();
        }
    }

    private static void GerarConsolidado(string caminhoSaida, string codigoProjeto, Dictionary<string, Dictionary<string, object>> dados, List<string> ordem, object xlApp)
    {
        object wb = null;
        object wsData = null;
        object wsListas = null;

        try
        {
            object wbs = XlGet(xlApp, "Workbooks");
            wb = XlCall(wbs, "Add");

            object sheets = XlGet(wb, "Sheets");

            // Garante duas abas: Sheet1 e Planilha1
            wsData = XlItem(sheets, 1);
            XlSet(wsData, "Name", "Sheet1");

            int qtdAbas = Convert.ToInt32(XlGet(sheets, "Count"));
            if (qtdAbas < 2)
                wsListas = XlCall(sheets, "Add", Type.Missing, wsData); // inserida depois de wsData
            else
                wsListas = XlItem(sheets, 2);
            XlSet(wsListas, "Name", "Planilha1");

            // ── Preenche Planilha1 com as listas de validação ─────
            PreencherPlanilha1(wsListas);

            // ── Monta Sheet1 ──────────────────────────────────────
            int numCols = ColunasOrdem.Length;

            // Linhas 1-4: cabeçalho visual do modelo
            for (int row = 1; row <= 3; row++)
            {
                DefinirAlturaLinha(wsData, row, row == 1 ? 50 : (row == 2 ? 7 : (row == 3 ? 15 : 7)));
                for (int col = 1; col <= numCols; col++)
                    PintarCelula(wsData, row, col, 0x000000L); // BGR preto
            }

            string logoPath = @"C:\Logotipo_Tag_V2.png"; // ajuste o caminho

            try
            {
                object shapes = XlGet(wsData, "Shapes");

                XlCall(shapes, "AddPicture", logoPath, false, true, 2, 2, 140, 30);

                XlRelease(ref shapes);
            }
            catch
            {
            }

            SetCelula(wsData, 1, 2, "Controle de compras\nAPTA Sistemas de Automação Ltda.");
            FormatarCelulaTitulo(wsData, 1, 2, bold: true, size: 14, colorBGR: 0xFFFFFFL, hAlign: -4131, vAlign: -4108);
            object tituloCell = GetCell(wsData, 1, 2);
            try { XlSet(tituloCell, "WrapText", true); }
            finally { XlRelease(ref tituloCell); }
            SetCelula(wsData, 1, numCols, "Projeto: " + codigoProjeto);
            FormatarCelulaTitulo(wsData, 1, numCols, bold: true, size: 14, colorBGR: 0xFFFFFFL, hAlign: -4152, vAlign: -4108);

            // Marcador usado pelo modelo original para solicitante padrão.
            SetCelula(wsData, 3, 8, "#H#");

            // Linha 5: cabeçalhos verdes
            DefinirAlturaLinha(wsData, HeaderRow, 30);
            for (int col = 1; col <= numCols; col++)
            {
                SetCelula(wsData, HeaderRow, col, ColunasOrdem[col - 1]);
                PintarCelula(wsData, HeaderRow, col, 0x9BD7C4L); // BGR de #C4D79B
                FormatarCelulaTitulo(wsData, HeaderRow, col, bold: true, size: 11,
                    colorBGR: 0x000000L, hAlign: -4108, vAlign: -4108);
                object headerCell = GetCell(wsData, HeaderRow, col);

                try
                {
                    XlSet(headerCell, "WrapText", true);
                }
                finally
                {
                    XlRelease(ref headerCell);
                }
                AplicarBordas(wsData, HeaderRow, col);
            }

            // Linhas de dados (a partir da linha 6)
            int linhaAtual = FirstDataRow;
            string usuarioWindows = ObterNomeUsuarioWindows();
            foreach (string codigo in ordem)
            {
                Dictionary<string, object> linha;
                if (!dados.TryGetValue(codigo, out linha)) continue;

                for (int col = 1; col <= numCols; col++)
                {
                    if (col == 1) // Código
                    {
                        object cell = GetCell(wsData, linhaAtual, col);

                        try
                        {
                            XlSet(cell, "HorizontalAlignment", -4131); // xlLeft
                        }
                        finally
                        {
                            XlRelease(ref cell);
                        }
                    }
                    string campo = ColunasOrdem[col - 1];
                    object val;
                    linha.TryGetValue(campo, out val);

                    if (campo == "Pendente de compra")
                    {
                        SetFormula(wsData, linhaAtual, col,
                            "=C" + linhaAtual + "-D" + linhaAtual + "-E" + linhaAtual);
                    }
                    else if (campo == "Valor Total (R$)")
                    {
                        SetFormula(wsData, linhaAtual, col,
                            "=L" + linhaAtual + "*C" + linhaAtual);
                    }
                    else if (campo == "Status" && IsVazio(val))
                    {
                        SetCelula(wsData, linhaAtual, col, "Solicitado");
                    }
                    else if (campo == "Solicitante")
                    {
                        SetCelula(wsData, linhaAtual, col, usuarioWindows);
                    }
                    else if (campo == "Finalidade" && IsVazio(val))
                    {
                        SetCelula(wsData, linhaAtual, col, "Industrialização");
                    }
                    else if ((campo == CampoQuantidade ||
                              campo == "Comprado Antecipado" ||
                              campo == "Separado Estoque" ||
                              campo == "Valor Unitário (R$)") && val != null)
                    {
                        double d = ParseNumero(val);
                        if (Math.Abs(d) > 0.0000001)
                            SetCelulaNum(wsData, linhaAtual, col, d);
                        else
                            SetCelula(wsData, linhaAtual, col, "");
                    }
                    else
                    {
                        SetCelula(wsData, linhaAtual, col, val != null ? val.ToString() : "");
                    }
                    AplicarBordas(wsData, linhaAtual, col);
                }
                linhaAtual++;
            }

            // ── Validações de dados (dropdown via Planilha1) ──────
            // Status → Planilha1!$A$2:$A$N
            // Finalidade → $B$, Comprador → $C$, Solicitante → $D$, quantidades → $E$
            var validacoes = new Dictionary<string, string>
            {
                { "Status",              "Planilha1!$A$2:$A$" + (ListaStatus.Length + 1)      },
                { "Finalidade",          "Planilha1!$B$2:$B$" + (ListaFinalidade.Length + 1)  },
                { "Comprador",           "Planilha1!$C$2:$C$" + (ListaComprador.Length + 1)   },
                { "Solicitante",         "Planilha1!$D$2:$D$" + (ListaSolicitante.Length + 1) },
                { CampoQuantidade,        "Planilha1!$E$2:$E$1001" },
                { "Comprado Antecipado",  "Planilha1!$E$2:$E$1001" },
                { "Separado Estoque",     "Planilha1!$E$2:$E$1001" },
            };

            for (int col = 1; col <= numCols; col++)
            {
                string campo = ColunasOrdem[col - 1];
                string formula;
                if (!validacoes.TryGetValue(campo, out formula)) continue;

                string colLetra = LetraColuna(col);
                string addr = colLetra + FirstDataRow + ":" + colLetra + LastValidationRow;

                object rng = GetRange(wsData, addr);
                try
                {
                    object validation = XlGet(rng, "Validation");
                    try
                    {
                        XlCall(validation, "Delete");
                        // Add(Type=3 xlValidateList, AlertStyle=1, Operator=1, Formula1)
                        XlCall(validation, "Add", 3, 1, 1, "=" + formula);
                        XlSet(validation, "IgnoreBlank", true);
                        XlSet(validation, "InCellDropdown", true);
                    }
                    finally { XlRelease(ref validation); }
                }
                finally { XlRelease(ref rng); }
            }

            AplicarFormatacaoCondicionalPrazo(wsData);

            // ── AutoFiltro na linha 5 ─────────────────────────────
            try
            {
                string filtroAddr = "A" + HeaderRow + ":" + LetraColuna(numCols) + HeaderRow;
                object fRng = GetRange(wsData, filtroAddr);
                try { XlCall(fRng, "AutoFilter"); }
                finally { XlRelease(ref fRng); }
            }
            catch { /* AutoFilter não crítico */ }

            // ── Congelar painéis na linha 5 ───────────────────────
            try
            {
                XlCall(wsData, "Activate");
                object wbWins = XlGet(wb, "Windows");
                object win = XlItem(wbWins, 1);
                XlRelease(ref wbWins);
                try
                {
                    XlSet(win, "FreezePanes", false);
                    object rA6 = GetCell(wsData, FirstDataRow, 1);
                    try { XlCall(rA6, "Select"); }
                    finally { XlRelease(ref rA6); }
                    XlSet(win, "FreezePanes", true);
                }
                finally { XlRelease(ref win); }
            }
            catch { /* FreezePanes não crítico */ }

            AplicarLargurasModelo(wsData);

            // ── Salva como .xlsx (xlOpenXMLWorkbook = 51) ─────────
            XlCall(wb, "SaveAs", caminhoSaida, 51);
        }
        finally
        {
            if (wb != null) { try { XlCall(wb, "Close", false); } catch { } XlRelease(ref wb); }
            if (wsData != null) XlRelease(ref wsData);
            if (wsListas != null) XlRelease(ref wsListas);
        }
    }

    // ─────────────────────────────────────────────────────────────
    // Preenche a aba Planilha1 com as listas de validação
    // ─────────────────────────────────────────────────────────────
    private static void PreencherPlanilha1(object ws)
    {
        // Cabeçalhos
        SetCelula(ws, 1, 1, "Status");
        SetCelula(ws, 1, 2, "Finalidade");
        SetCelula(ws, 1, 3, "Compradores");
        SetCelula(ws, 1, 4, "Solicitantes");
        SetCelula(ws, 1, 5, "Quantidade");

        for (int i = 0; i < ListaStatus.Length; i++) SetCelula(ws, i + 2, 1, ListaStatus[i]);
        for (int i = 0; i < ListaFinalidade.Length; i++) SetCelula(ws, i + 2, 2, ListaFinalidade[i]);
        for (int i = 0; i < ListaComprador.Length; i++) SetCelula(ws, i + 2, 3, ListaComprador[i]);
        for (int i = 0; i < ListaSolicitante.Length; i++) SetCelula(ws, i + 2, 4, ListaSolicitante[i]);
        for (int i = 1; i <= 1000; i++) SetCelulaNum(ws, i + 1, 5, i);
    }

    // ─────────────────────────────────────────────────────────────
    // Helpers de formatação
    // ─────────────────────────────────────────────────────────────
    private static void PintarCelula(object ws, int row, int col, long colorBGR)
    {
        object cell = GetCell(ws, row, col);
        try
        {
            object interior = XlGet(cell, "Interior");
            try { XlSet(interior, "Color", colorBGR); }
            finally { XlRelease(ref interior); }
        }
        finally { XlRelease(ref cell); }
    }

    private static void FormatarCelulaTitulo(
        object ws, int row, int col,
        bool bold, int size, long colorBGR, int hAlign, int vAlign)
    {
        object cell = GetCell(ws, row, col);
        try
        {
            object font = XlGet(cell, "Font");
            try
            {
                XlSet(font, "Bold", bold);
                XlSet(font, "Size", size);
                XlSet(font, "Color", colorBGR);
            }
            finally { XlRelease(ref font); }
            XlSet(cell, "HorizontalAlignment", hAlign);
            XlSet(cell, "VerticalAlignment", vAlign);
        }
        finally { XlRelease(ref cell); }
    }

    private static void AplicarBordas(object ws, int row, int col)
    {
        object cell = GetCell(ws, row, col);
        try
        {
            object borders = XlGet(cell, "Borders");
            try
            {
                foreach (int idx in new[] { 7, 8, 9, 10 }) // Left, Top, Bottom, Right
                {
                    object b = XlItem(borders, idx);
                    try
                    {
                        XlSet(b, "LineStyle", 1); // xlContinuous
                        XlSet(b, "Weight", 2); // xlThin
                    }
                    finally { XlRelease(ref b); }
                }
            }
            finally { XlRelease(ref borders); }
        }
        finally { XlRelease(ref cell); }
    }

    private static void MesclarIntervalo(object ws, int r1, int c1, int r2, int c2)
    {
        string addr = LetraColuna(c1) + r1 + ":" + LetraColuna(c2) + r2;
        object rng = GetRange(ws, addr);
        try { XlCall(rng, "Merge"); }
        finally { XlRelease(ref rng); }
    }

    private static void DefinirAlturaLinha(object ws, int row, double height)
    {
        object rng = GetRange(ws, row + ":" + row);
        try { XlSet(rng, "RowHeight", height); }
        finally { XlRelease(ref rng); }
    }

    private static void AplicarLargurasModelo(object ws)
    {
        double[] larguras = new double[]
        {
            29.14, 77.86, 12.29, 13.00, 13.00, 13.71, 32.86, 32.71,
            25.86, 23.86, 13.00, 13.00, 19.57, 28.86, 27.57, 21.43,
            24.86, 21.43, 19.86, 19.57
        };

        for (int i = 0; i < larguras.Length; i++)
        {
            object col = GetRange(ws, LetraColuna(i + 1) + ":" + LetraColuna(i + 1));
            try { XlSet(col, "ColumnWidth", larguras[i]); }
            finally { XlRelease(ref col); }
        }
    }

    private static void AplicarFormatacaoCondicionalPrazo(object ws)
    {
        try
        {
            object rng = GetRange(ws, "A4:T5000");

            try
            {
                object fcs = XlGet(rng, "FormatConditions");

                try
                {
                    // limpa regras antigas
                    try
                    {
                        XlCall(fcs, "Delete");
                    }
                    catch { }

                    // =====================================================
                    // REGRA VERMELHA
                    // =====================================================

                    object regra1 = fcs.GetType().InvokeMember(
                        "Add",
                        System.Reflection.BindingFlags.InvokeMethod,
                        null,
                        fcs,
                        new object[]
                        {
                        2,
                        null,
                        "=E($Q4<>\"\";$R4=\"\";$Q4<HOJE())"
                        });

                    try
                    {
                        object interior = XlGet(regra1, "Interior");

                        try
                        {
                            XlSet(interior, "Color", 255);
                        }
                        finally
                        {
                            XlRelease(ref interior);
                        }
                    }
                    finally
                    {
                        XlRelease(ref regra1);
                    }

                    // =====================================================
                    // REGRA AMARELA
                    // =====================================================

                    object regra2 = fcs.GetType().InvokeMember(
                        "Add",
                        System.Reflection.BindingFlags.InvokeMethod,
                        null,
                        fcs,
                        new object[]
                        {
                        2,
                        null,
                        "=E($Q4<>\"\";$R4=\"\";$Q4-HOJE()<=5;$Q4-HOJE()>=0)"
                        });

                    try
                    {
                        object interior = XlGet(regra2, "Interior");

                        try
                        {
                            XlSet(interior, "Color", 65535);
                        }
                        finally
                        {
                            XlRelease(ref interior);
                        }
                    }
                    finally
                    {
                        XlRelease(ref regra2);
                    }
                }
                finally
                {
                    XlRelease(ref fcs);
                }
            }
            finally
            {
                XlRelease(ref rng);
            }
        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro(
                "Erro ao aplicar formatação condicional:\n\n" +
                ex.Message);
        }
    }

    private static void PintarFormatCondition(object formatCondition, long colorBGR)
    {
        object interior = XlGet(formatCondition, "Interior");
        try { XlSet(interior, "Color", colorBGR); }
        finally { XlRelease(ref interior); }
    }

    // ─────────────────────────────────────────────────────────────
    // Helpers de leitura/escrita de células
    // ─────────────────────────────────────────────────────────────
    private static string CellStr(object ws, int row, int col)
    {
        try
        {
            object val = CellValue(ws, row, col);
            return val != null ? val.ToString() : "";
        }
        catch { return ""; }
    }

    private static object CellValue(object ws, int row, int col)
    {
        object cell = ws.GetType().InvokeMember(
            "Cells", System.Reflection.BindingFlags.GetProperty,
            null, ws, new object[] { row, col });
        try
        {
            return cell.GetType().InvokeMember(
                "Value2", System.Reflection.BindingFlags.GetProperty,
                null, cell, null);
        }
        finally { Marshal.ReleaseComObject(cell); }
    }

    private static double CellDouble(object ws, int row, int col)
    {
        return ParseNumero(CellValue(ws, row, col));
    }

    private static double ParseNumero(object valor)
    {
        if (valor == null) return 0;
        if (valor is double) return (double)valor;
        if (valor is float) return Convert.ToDouble(valor, CultureInfo.InvariantCulture);
        if (valor is int || valor is long || valor is decimal)
            return Convert.ToDouble(valor, CultureInfo.InvariantCulture);

        string s = valor.ToString().Trim();
        if (s.Length == 0) return 0;

        double d;
        if (double.TryParse(s, NumberStyles.Any, CultureInfo.CurrentCulture, out d)) return d;
        if (double.TryParse(s, NumberStyles.Any, new CultureInfo("pt-BR"), out d)) return d;
        if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out d)) return d;

        string normalizado = s.Replace(".", "").Replace(",", ".");
        if (double.TryParse(normalizado, NumberStyles.Any, CultureInfo.InvariantCulture, out d)) return d;
        return 0;
    }

    private static bool IsVazio(object valor)
    {
        return valor == null || string.IsNullOrWhiteSpace(valor.ToString());
    }

    private static string NormalizarCabecalho(string texto)
    {
        if (texto == null) return "";
        string normalizado = texto.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        bool ultimoEspaco = false;

        foreach (char ch in normalizado)
        {
            UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;

            char c = char.IsWhiteSpace(ch) ? ' ' : ch;
            if (c == ' ')
            {
                if (!ultimoEspaco)
                {
                    sb.Append(c);
                    ultimoEspaco = true;
                }
            }
            else
            {
                sb.Append(c);
                ultimoEspaco = false;
            }
        }

        return sb.ToString().Trim();
    }

    private static void SetCelula(object ws, int row, int col, string value)
    {
        object cell = ws.GetType().InvokeMember(
            "Cells", System.Reflection.BindingFlags.GetProperty,
            null, ws, new object[] { row, col });
        cell.GetType().InvokeMember(
            "Value2", System.Reflection.BindingFlags.SetProperty,
            null, cell, new object[] { value ?? "" });
        Marshal.ReleaseComObject(cell);
    }

    private static void SetCelulaNum(object ws, int row, int col, double value)
    {
        object cell = ws.GetType().InvokeMember(
            "Cells", System.Reflection.BindingFlags.GetProperty,
            null, ws, new object[] { row, col });
        cell.GetType().InvokeMember(
            "Value2", System.Reflection.BindingFlags.SetProperty,
            null, cell, new object[] { value });
        Marshal.ReleaseComObject(cell);
    }

    private static void SetFormula(object ws, int row, int col, string formula)
    {
        object cell = ws.GetType().InvokeMember(
            "Cells", System.Reflection.BindingFlags.GetProperty,
            null, ws, new object[] { row, col });
        cell.GetType().InvokeMember(
            "Formula", System.Reflection.BindingFlags.SetProperty,
            null, cell, new object[] { formula });
        Marshal.ReleaseComObject(cell);
    }

    private static object GetCell(object ws, int row, int col)
    {
        return ws.GetType().InvokeMember(
            "Cells", System.Reflection.BindingFlags.GetProperty,
            null, ws, new object[] { row, col });
    }

    private static object GetRange(object ws, string address)
    {
        return ws.GetType().InvokeMember(
            "Range", System.Reflection.BindingFlags.GetProperty,
            null, ws, new object[] { address });
    }

    private static string ObterNomeUsuarioWindows()
    {
        string usuario = WindowsIdentity.GetCurrent().Name;

        int pos = usuario.IndexOf('\\');

        if (pos >= 0)
            usuario = usuario.Substring(pos + 1);

        return usuario;
    }

    // ─────────────────────────────────────────────────────────────
    // Helpers COM (late-binding)
    // ─────────────────────────────────────────────────────────────
    private static object XlGet(object obj, string prop)
    {
        try
        {
            return obj.GetType().InvokeMember(
                prop, System.Reflection.BindingFlags.GetProperty,
                null, obj, null);
        }
        catch (Exception ex)
        {
            throw new Exception("Falha ao ler propriedade do Excel: " + prop + "\n" + ex.Message, ex);
        }
    }

    private static void XlSet(object obj, string prop, object value)
    {
        if (obj == null) return;
        try
        {
            obj.GetType().InvokeMember(prop, System.Reflection.BindingFlags.SetProperty, null, obj, new[] { value });
        }
        catch (Exception ex)
        {
            throw new Exception("Falha ao definir propriedade do Excel: " + prop + "\n" + ex.Message, ex);
        }
    }

    private static object XlCall(object obj, string method, params object[] args)
    {
        try
        {
            return obj.GetType().InvokeMember(
                method,
                System.Reflection.BindingFlags.InvokeMethod |
                System.Reflection.BindingFlags.OptionalParamBinding,
                null, obj, args.Length > 0 ? args : null);
        }
        catch (Exception ex)
        {
            throw new Exception("Falha ao executar método do Excel: " + method + "\n" + ex.Message, ex);
        }
    }

    private static object XlItem(object obj, object index)
    {
        try
        {
            return obj.GetType().InvokeMember(
                "Item",
                System.Reflection.BindingFlags.GetProperty |
                System.Reflection.BindingFlags.OptionalParamBinding,
                null, obj, new[] { index });
        }
        catch (Exception ex)
        {
            throw new Exception("Falha ao acessar item do Excel: Item(" + index + ")\n" + ex.Message, ex);
        }
    }

    private static void XlRelease(ref object obj)
    {
        if (obj != null && Marshal.IsComObject(obj))
            Marshal.ReleaseComObject(obj);
        obj = null;
    }

    // ─────────────────────────────────────────────────────────────
    // Converte índice numérico de coluna para letra(s) Excel
    // ─────────────────────────────────────────────────────────────
    private static string LetraColuna(int col)
    {
        string s = "";
        while (col > 0)
        {
            col--;
            s = (char)('A' + col % 26) + s;
            col /= 26;
        }
        return s;
    }
}

/// <summary>
/// Ação EPLAN independente para consolidar manualmente as listas de compras.
/// Pode ser chamada via botão de ação no EPLAN além de ser chamada automaticamente
/// pelo ExportListaMaterial após cada exportação.
/// </summary>
public class ConsolidarListaCompras
{
    private const string BaseRepositorios = @"D:\Repositorios";

    [DeclareAction("Consolidar_Lista_Compras")]
    public void Run(ActionCallingContext ctx)
    {
        try
        {
            ActionCallingContext accSel = new ActionCallingContext();
            accSel.AddParameter("TYPE", "PROJECTS");

            CommandLineInterpreter cli = new CommandLineInterpreter();
            cli.Execute("selectionset", accSel);

            string projetosParam = "";
            accSel.GetParameter("PROJECTS", ref projetosParam);

            if (string.IsNullOrEmpty(projetosParam))
            {
                EplanDialog.MostrarAviso("Nenhum projeto selecionado.");
                return;
            }

            string[] projetos = projetosParam.Split(
                new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);

            var codigosUnicos = new HashSet<string>();
            foreach (string proj in projetos)
            {
                string nome = Path.GetFileName(proj);
                string cod = nome.Split('-')[0].Trim();
                if (!string.IsNullOrEmpty(cod))
                    codigosUnicos.Add(cod);
            }

            int ok = 0, err = 0;
            Progress progressConsolidacao = null;
            if (codigosUnicos.Count > 0)
            {
                progressConsolidacao = new Progress("SimpleProgress");
                progressConsolidacao.SetAllowCancel(false);
                progressConsolidacao.SetTitle("Consolidando planilha total");
                progressConsolidacao.ShowImmediately();
            }

            foreach (string cod in codigosUnicos)
            {
                string pastaListas = Path.Combine(
                    BaseRepositorios, cod,
                    @"Controle do Projeto\Listas de Materiais");
                try
                {
                    if (progressConsolidacao != null)
                    {
                        progressConsolidacao.BeginPart(100, "Projeto " + cod);
                        progressConsolidacao.SetActionText("Consolidando lista de compras do projeto " + cod + "...");
                    }

                    string arquivoConsolidado = ExcelConsolidador.Consolidar(pastaListas, cod, false);
                    if (progressConsolidacao != null)
                        progressConsolidacao.EndPart(true);

                    if (!string.IsNullOrEmpty(arquivoConsolidado))
                        ok++;
                }
                catch (Exception ex)
                {
                    if (progressConsolidacao != null)
                    {
                        try { progressConsolidacao.EndPart(false); } catch { }
                    }

                    err++;
                    EplanDialog.MostrarErro(
                        "Erro na consolidação do projeto " + cod + ":\n" + ex.Message);
                }
            }

            if (err == 0 && ok > 0)
                EplanDialog.MostrarSucesso("Consolidação concluída para " + ok + " projeto(s).");
            else if (ok == 0 && err == 0)
                EplanDialog.MostrarAviso("Nenhum arquivo encontrado para consolidar.");
        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro("Erro na consolidação: " + ex.Message);
        }
    }
}

#endregion

#region BACKUP
public class BackupEmissao
{
    private const string ExportBasePath =
        @"D:\Repositorios\$(PROJPROP_10013)\Documentos\Em Execução\Proj. Ele\Emissao";

    [DeclareAction("BackupEmissao")]
    public void Run(ActionCallingContext ctx)
    {
        try
        {
            ActionCallingContext accSel = new ActionCallingContext();
            accSel.AddParameter("TYPE", "PROJECTS");

            CommandLineInterpreter cli = new CommandLineInterpreter();
            cli.Execute("selectionset", accSel);

            string projetosParam = "";
            accSel.GetParameter("PROJECTS", ref projetosParam);

            if (string.IsNullOrEmpty(projetosParam))
            {
                EplanDialog.MostrarAviso("Nenhum projeto selecionado.");
                return;
            }

            string[] projetos = projetosParam.Split(
                new char[] { ';' },
                StringSplitOptions.RemoveEmptyEntries);

            int sucesso = 0;
            int erro = 0;

            foreach (string projetoPath in projetos)
            {
                string projectName = Path.GetFileNameWithoutExtension(projetoPath);

                Progress progress = new Progress("SimpleProgress");
                progress.SetAllowCancel(false);
                progress.SetTitle("Backup: " + projectName);
                progress.ShowImmediately();

                try
                {
                    progress.BeginPart(100, projectName);

                    progress.SetActionText("Ativando projeto...");
                    cli.Execute(
                        "projectaction /PROJECTNAME:\"" + projetoPath + "\" /ACTION:activate");

                    System.Threading.Thread.Sleep(800);

                    string pasta = PastaExportacao.Garantir(ExportBasePath, projetoPath);
                    string backupFile = "$(PROJPROP_EPLAN.Project.UserSupplementaryField46).zw1";

                    progress.SetActionText("Realizando backup...");

                    ActionCallingContext accBackup = new ActionCallingContext();
                    accBackup.AddParameter("TYPE", "PROJECT");
                    accBackup.AddParameter("PROJECTNAME", projetoPath);
                    accBackup.AddParameter("DESTINATIONPATH", pasta);
                    accBackup.AddParameter("ARCHIVENAME", backupFile);
                    accBackup.AddParameter("BACKUPMETHOD", "BACKUP");
                    accBackup.AddParameter("BACKUPMEDIA", "DISK");
                    accBackup.AddParameter("BACKUPAMOUNT", "BACKUPAMOUNT_ALL");
                    accBackup.AddParameter("COMPRESSPRJ", "0");
                    accBackup.AddParameter("INCLEXTDOCS", "1");
                    accBackup.AddParameter("INCLIMAGES", "1");

                    if (!cli.Execute("backup", accBackup))
                        throw new InvalidOperationException("O EPLAN não concluiu o backup em: " + pasta);

                    System.Threading.Thread.Sleep(2000);

                    progress.EndPart(true);
                    sucesso++;
                }
                catch (Exception ex)
                {
                    progress.EndPart(false);
                    erro++;

                    EplanDialog.MostrarErro("Erro ao exportar:\n" + projectName + "\n\n" + ex.Message);
                }
            }

            if (erro > 0)
                EplanDialog.MostrarAviso("Exportação finalizada.\n\n✔ Sucesso: " + sucesso + "\n✖ Erros: " + erro);
            else
                EplanDialog.MostrarSucesso("Exportação finalizada.\n\n✔ Sucesso: " + sucesso);

        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro("Erro geral: " + ex.Message);
        }
    }
}
#endregion

#region LISTAPLAQUETAS
public class ExportListaPlaquetas
{
    private const string ExportBasePath =
    @"Z:\09 - Controles de Projeto\$(PROJPROP_10013)\Listas de Plaquetas";

    [DeclareAction("Exportar_Lista_Plaquetas")]
    public void Run(ActionCallingContext ctx)
    {
        try
        {
            ActionCallingContext accSel = new ActionCallingContext();
            accSel.AddParameter("TYPE", "PROJECTS");

            CommandLineInterpreter cli = new CommandLineInterpreter();
            cli.Execute("selectionset", accSel);

            string projetosParam = "";
            accSel.GetParameter("PROJECTS", ref projetosParam);

            if (string.IsNullOrEmpty(projetosParam))
            {
                EplanDialog.MostrarAviso("Nenhum projeto selecionado.");
                return;
            }

            string[] projetos = projetosParam.Split(
                new char[] { ';' },
                StringSplitOptions.RemoveEmptyEntries);

            int sucesso = 0;
            int erro = 0;

            foreach (string projetoPath in projetos)
            {
                string projectName = Path.GetFileNameWithoutExtension(projetoPath);

                Progress progress = new Progress("SimpleProgress");
                progress.SetAllowCancel(false);
                progress.SetTitle("Exportando: " + projectName);
                progress.ShowImmediately();

                try
                {
                    progress.BeginPart(100, projectName);

                    progress.SetActionText("Ativando projeto...");
                    cli.Execute(
                        "projectaction /PROJECTNAME:\"" + projetoPath + "\" /ACTION:activate");

                    System.Threading.Thread.Sleep(800);

                    string pasta = PastaExportacao.Garantir(ExportBasePath, projetoPath);
                    string exportFile = Path.Combine(pasta, "Lista de Plaquetas - " + projectName + ".xlsx");

                    progress.SetActionText("Exportando Plaquetas...");

                    ActionCallingContext accLabel = new ActionCallingContext();
                    accLabel.AddParameter("PROJECTNAME", projetoPath);
                    accLabel.AddParameter("configscheme", "APTA - Lista de Plaquetas");
                    accLabel.AddParameter("filterscheme", "");
                    accLabel.AddParameter("sortscheme", "");
                    accLabel.AddParameter("language", "pt_BR");
                    accLabel.AddParameter("destinationfile", exportFile);
                    accLabel.AddParameter("recrepeat", "1");
                    accLabel.AddParameter("taskrepeat", "1");
                    accLabel.AddParameter("showoutput", "0");
                    accLabel.AddParameter("type", "PROJECT");

                    if (!cli.Execute("label", accLabel))
                        throw new InvalidOperationException(EplanDialog.DetalharFalha(accLabel,
                            "O EPLAN não concluiu a exportação da lista de plaquetas. Esquema: APTA - Lista de Plaquetas."));
                    System.Threading.Thread.Sleep(2000);
                    if (!File.Exists(exportFile))
                        throw new FileNotFoundException("A lista de plaquetas não foi gravada em: " + exportFile, exportFile);
                    progress.EndPart(true);
                    sucesso++;
                }
                catch (Exception ex)
                {
                    progress.EndPart(false);
                    erro++;

                    EplanDialog.MostrarErro("Erro ao exportar:\n" + projectName + "\n\n" + ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro("Erro geral: " + ex.Message);
        }
    }
}
#endregion

#region PLAQUETATECNICA


public class ExportPlaquetaTecnica
{
    private const string ExportBasePath =
     @"Z:\09 - Controles de Projeto\$(PROJPROP_10013)\Plaquetas Técnicas";

    [DeclareAction("ExportarPLAQUETA_TECNICA")]
    public void Run(ActionCallingContext ctx)
    {
        try
        {
            ActionCallingContext accSel = new ActionCallingContext();
            accSel.AddParameter("TYPE", "PROJECTS");
            CommandLineInterpreter cli = new CommandLineInterpreter();
            cli.Execute("selectionset", accSel);
            string projetosParam = "";
            accSel.GetParameter("PROJECTS", ref projetosParam);

            if (string.IsNullOrEmpty(projetosParam))
            {
                EplanDialog.MostrarAviso("Nenhum projeto selecionado.");
                return;
            }

            string[] projetos = projetosParam.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            int sucesso = 0;
            int erro = 0;

            foreach (string projetoPath in projetos)
            {
                string projectName = Path.GetFileNameWithoutExtension(projetoPath);
                Progress progress = new Progress("SimpleProgress");
                progress.SetAllowCancel(false);
                progress.SetTitle("Exportando: " + projectName);
                progress.ShowImmediately();

                string pastaTemporaria = null;
                try
                {
                    progress.BeginPart(100, projectName);
                    progress.SetActionText("Ativando projeto...");

                    LogArquivo("Ativando projeto: " + projetoPath);
                    cli.Execute("projectaction /PROJECTNAME:\"" + projetoPath + "\" /ACTION:activate");
                    System.Threading.Thread.Sleep(2500);
                    LogArquivo("Ativação concluída (sleep 2500ms). Iniciando export com esquema APTA-Plaqueta Tecnica...");

                    string codigoProjeto = Path.GetFileName(projetoPath).Split('-')[0];

                    string pastaExportacao = Path.Combine(@"Z:\09 - Controles de Projeto", codigoProjeto, @"Plaquetas Técnicas", projectName);
                    Directory.CreateDirectory(pastaExportacao);

                    // Cada tentativa usa uma pasta própria para aceitar o mesmo
                    // nome numa reexportação e só substituir o resultado após o recorte.
                    pastaTemporaria = Path.Combine(pastaExportacao, "_temp_" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(pastaTemporaria);

                    progress.SetActionText("Exportando DWG...");
                    ActionCallingContext accExport = new ActionCallingContext();
                    accExport.AddParameter("TYPE", "DXFDWGPROJECTSCHEME");
                    accExport.AddParameter("PROJECTNAME", projetoPath);
                    accExport.AddParameter("EXPORTSCHEME", "APTA-Plaqueta Tecnica");
                    accExport.AddParameter("FORMAT", "DWG");
                    accExport.AddParameter("TARGET", "Disk");
                    accExport.AddParameter("DESTINATIONPATH", pastaTemporaria);
                    // O esquema gera um nome por folha e pode criar subpastas.
                    accExport.AddParameter("EXPORTFILE", pastaTemporaria + Path.DirectorySeparatorChar);
                    LogArquivo("Exportando DWGs para: " + pastaTemporaria);
                    if (!cli.Execute("export", accExport))
                        throw new InvalidOperationException(EplanDialog.DetalharFalha(accExport,
                            "O EPLAN não concluiu a exportação DWG da plaqueta técnica."));

                    string[] arquivosNovos = AguardarNovosArquivosDWG(pastaTemporaria, 60);
                    if (arquivosNovos.Length == 0)
                        throw new IOException("Nenhum DWG da plaqueta foi gerado e liberado na pasta: " + pastaTemporaria);

                    List<string> listaArquivos = new List<string>(arquivosNovos);

                    // Se o export gerou mais de 1 arquivo —
                    // projeto com mais de uma página de plaqueta técnica — mantemos só a
                    // PRIMEIRA (pela ordem de gravação em disco, que reflete a ordem das
                    // páginas no projeto) e descartamos as demais antes do recorte/PDF,
                    // independente de quantas existirem.
                    if (listaArquivos.Count > 1)
                    {
                        listaArquivos.Sort((a, b) =>
                        {
                            int porData = File.GetLastWriteTime(a).CompareTo(File.GetLastWriteTime(b));
                            return porData != 0 ? porData : string.CompareOrdinal(a, b);
                        });

                        string primeiraPagina = listaArquivos[0];
                        for (int i = 1; i < listaArquivos.Count; i++)
                        {
                            try { File.Delete(listaArquivos[i]); } catch { }
                            LogArquivo("Pagina de plaqueta extra descartada (mantendo so a 1a pagina): " + listaArquivos[i]);
                        }
                        listaArquivos = new List<string> { primeiraPagina };
                        LogArquivo("Export produziu " + arquivosNovos.Length + " pagina(s) nova(s). Mantendo so a primeira: " + primeiraPagina);
                    }

                    progress.SetActionText("Recortando plaquetas...");

                    GstarPlaquetaHelper.RecortarPlaquetas(listaArquivos, GstarPlaquetaHelper.PLAQUETA_X0, GstarPlaquetaHelper.PLAQUETA_Y0, GstarPlaquetaHelper.PLAQUETA_LARGURA, GstarPlaquetaHelper.PLAQUETA_ALTURA);

                    string dwgRecortado = listaArquivos[0];
                    string destinoDwg = Path.Combine(pastaExportacao, Path.GetFileName(dwgRecortado));
                    string pdfRecortado = Path.ChangeExtension(dwgRecortado, ".pdf");
                    File.Move(dwgRecortado, destinoDwg, true);
                    File.Move(pdfRecortado, Path.ChangeExtension(destinoDwg, ".pdf"), true);
                    foreach (string antigo in Directory.GetFiles(pastaExportacao, "*.dwg"))
                    {
                        if (!antigo.Equals(destinoDwg, StringComparison.OrdinalIgnoreCase))
                        {
                            try { File.Delete(antigo); } catch { }
                        }
                    }

                    // Fecha o projeto depois de gravar o DWG e o PDF recortados.
                    progress.SetActionText("Fechando projeto...");
                    cli.Execute("projectaction /PROJECTNAME:\"" + projetoPath + "\" /ACTION:close");

                    progress.EndPart(true);
                    sucesso++;
                }
                catch (Exception ex)
                {
                    progress.EndPart(false);
                    erro++;

                    EplanDialog.MostrarErro("Erro ao exportar:\n" + projectName + "\n\n" + ex.Message);
                }
                finally
                {
                    if (pastaTemporaria != null && Directory.Exists(pastaTemporaria))
                    {
                        try { Directory.Delete(pastaTemporaria, true); }
                        catch (Exception ex) { LogArquivo("Falha ao remover pasta temporária: " + ex.Message); }
                    }
                }
            }

            // Fecha o GstarCAD só aqui, uma vez, depois de processar todos os
            // projetos do lote — não a cada projeto (ver comentário em
            // GstarPlaquetaHelper.RecortarPlaquetas).
            GstarPlaquetaHelper.FecharGstarCAD();

            if (erro > 0)
                EplanDialog.MostrarAviso("Exportação finalizada.\n\n✔ Sucesso: " + sucesso + "\n✖ Erros: " + erro);
            else
                EplanDialog.MostrarSucesso("Exportação finalizada.\n\n✔ Sucesso: " + sucesso);
        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro("Erro geral: " + ex.Message);
        }
    }
    private static void LogArquivo(string mensagem)
    {
        try
        {
            File.AppendAllText(@"D:\Repositorios\_export_debug.log",
                DateTime.Now.ToString("HH:mm:ss.fff") + " - " + mensagem + Environment.NewLine);
        }
        catch { }
    }

    // Espera pelos DWGs na pasta temporária. Se estiverem ausentes ou
    // bloqueados ao fim do prazo, devolve um array vazio.
    private static string[] AguardarNovosArquivosDWG(string pastaExportacao, int tentativasMax)
    {
        for (int tentativa = 0; tentativa < tentativasMax; tentativa++)
        {
            Thread.Sleep(1000);
            if (!Directory.Exists(pastaExportacao))
                continue;

            string[] todos = Directory.GetFiles(pastaExportacao, "*.dwg", SearchOption.AllDirectories);
            string[] novos = todos.Where(x => !x.EndsWith("_FINAL.dwg", StringComparison.OrdinalIgnoreCase)).ToArray();

            if (novos.Length == 0)
                continue;

            bool todosLiberados = true;
            foreach (string arquivo in novos)
            {
                try
                {
                    using (FileStream fs = new FileStream(arquivo, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }
                catch
                {
                    todosLiberados = false;
                    break;
                }
            }
            if (todosLiberados)
            {
                return novos;
            }
        }
        return new string[0];
    }
}

public static class GstarPlaquetaHelper
{
    private static bool abertoPeloRecorte;

    public const double PLAQUETA_X0 = 290.0;
    public const double PLAQUETA_Y0 = 65.0;
    public const double PLAQUETA_LARGURA = 105.0;
    public const double PLAQUETA_ALTURA = 62.0;

    // Cliente Aura usa uma origem diferente na mesma exportação (mesmo
    // tamanho de plaqueta, posição diferente na folha). Detectado pelo
    // texto "Aura..." dentro do próprio desenho exportado.
    public const double PLAQUETA_X0_AURA = 124.0;
    public const double PLAQUETA_Y0_AURA = 94.0;

    public static void RecortarPlaquetas(List<string> arquivos, double x0, double y0, double largura, double altura)
    {
        object gcad = null;
        object documents = null;
        // Primeiro arquivo válido é passado como argumento na abertura do
        // GstarCAD, para ele já iniciar direto nesse DWG em vez de criar um
        // "Drawing1.dwg" em branco por conta própria.
        string primeiroArquivoValido = null;
        foreach (string a in arquivos)
        {
            if (File.Exists(a)) { primeiroArquivoValido = a; break; }
        }

        try
        {
            try
            {
                gcad = ComHelper.GetActiveObject("Gcad.Application");

                // GetActiveObject só confirma que existe uma entrada no ROT
                // (Running Object Table) com esse ProgID — não que o processo
                // por trás dela ainda está vivo. Se um gcad.exe anterior
                // morreu (crash, encerrado pelo Gerenciador de Tarefas) antes
                // do Windows limpar essa entrada, a chamada acima "funciona"
                // mas qualquer uso real do objeto falha com RPC_S_SERVER_
                // UNAVAILABLE. Uma leitura leve aqui expõe isso já de cara.
                gcad.GetType().InvokeMember("Visible", System.Reflection.BindingFlags.GetProperty, null, gcad, null);

                DebugLog.Log("GSTARCAD", "Instância existente encontrada.");
            }
            catch
            {
                SafeRelease(ref gcad);

                string exePath = @"C:\Program Files\Gstarsoft\GstarCAD2026\gcad.exe";

                if (!File.Exists(exePath))
                {
                    throw new Exception("Executável do GstarCAD não encontrado:\n" + exePath);
                }

                if (primeiroArquivoValido != null)
                    System.Diagnostics.Process.Start(exePath, "\"" + primeiroArquivoValido + "\"");
                else
                    System.Diagnostics.Process.Start(exePath);
                abertoPeloRecorte = true;
                DebugLog.Log("GSTARCAD", "Aguardando inicialização...");
                bool conectado = false;

                for (int i = 0; i < 60; i++)
                {
                    Thread.Sleep(2000);
                    try
                    {
                        gcad = ComHelper.GetActiveObject("Gcad.Application");
                        gcad.GetType().InvokeMember("Visible", System.Reflection.BindingFlags.GetProperty, null, gcad, null);
                        conectado = true;
                        DebugLog.Log("GSTARCAD", "Conectado ao COM.");

                        break;
                    }
                    catch { SafeRelease(ref gcad); }
                }
                if (!conectado || gcad == null)
                {
                    throw new Exception("Não foi possível conectar ao GstarCAD.");
                }

                // Logo após o registro COM aparecer, o GstarCAD ainda pode estar
                // finalizando a inicialização do ambiente de trabalho e rejeitar
                // chamadas de automação (ex.: Documents.Open) por alguns segundos.
                DebugLog.Log("GSTARCAD", "Aguardando estabilização pós-conexão (3s)...");
                Thread.Sleep(3000);
            }

            // Visível de propósito durante o recorte: além de deixar o usuário
            // acompanhar o que está sendo removido, diálogos bloqueantes (ex.:
            // aviso de licença) ficam visíveis em vez de travar escondidos.
            gcad.GetType().InvokeMember("Visible", System.Reflection.BindingFlags.SetProperty, null, gcad, new object[] { true });
            documents = gcad.GetType().InvokeMember("Documents", System.Reflection.BindingFlags.GetProperty, null, gcad, null);

            foreach (string arquivo in arquivos)
            {
                if (!File.Exists(arquivo))
                    throw new FileNotFoundException("DWG da plaqueta não encontrado.", arquivo);

                // Abre o próprio arquivo exportado e recorta nele diretamente
                // (sem criar um segundo desenho em branco para inserir/explodir
                // o bloco).
                object doc = null;
                object model = null;
                try
                {
                    doc = ObterDocumentoJaAbertoOuAbrir(gcad, documents, arquivo);

                    // Aplica no documento que a gente mesmo abriu — nunca no
                    // ActiveDocument genérico, pra não sujar (e disparar aviso
                    // de salvar depois) um documento que já estava aberto sem
                    // ter nada a ver com este recorte.
                    AplicarSysVarsRecorte(doc);

                    model = doc.GetType().InvokeMember("ModelSpace", System.Reflection.BindingFlags.GetProperty, null, doc, null);

                    // Enquadra a página inteira antes de começar a remover,
                    // para o usuário acompanhar visualmente o recorte.
                    try { gcad.GetType().InvokeMember("ZoomExtents", System.Reflection.BindingFlags.InvokeMethod, null, gcad, null); }
                    catch { }

                    RecortarEntidadesForaDaJanela(gcad, model, x0, y0, PLAQUETA_X0_AURA, PLAQUETA_Y0_AURA, largura, altura);

                    DebugLog.Log("GSTARCAD", "Iniciando gravação: " + arquivo);
                    doc.GetType().InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, doc, null);
                    DebugLog.Log("GSTARCAD", "Plaqueta recortada e salva: " + arquivo);

                    // PDF gerado a partir do desenho JÁ recortado (não da página
                    // original do EPLAN) — reflete só a plaqueta, igual ao .dwg.
                    string pdfFile = Path.ChangeExtension(arquivo, ".pdf");
                    try
                    {
                        // Document.Export("...", "pdf"/"PDF", ...) deu DISP_E_TYPEMISMATCH
                        // tanto com SelectionSet quanto com array de entidades — a API real
                        // do AutoCAD (que o GstarCAD replica) nunca suportou "PDF" como
                        // FileType desse método (só WMF/SAT/BMP/EPS); PDF sempre foi feito
                        // via plotagem. Usamos Document.Plot.PlotToFile com o driver de
                        // impressora virtual "DWG To PDF.pc3", que é o caminho padrão e
                        // documentado para exportar PDF via automação COM.
                        //
                        // Sem configurar a área/escala de plotagem, o layout usa as
                        // configurações antigas da página inteira (de antes do recorte),
                        // fazendo a plaqueta (já recortada e pequena) sair minúscula no
                        // canto do PDF. Ajustamos o AcadLayout ativo para plotar pelos
                        // EXTENTS do desenho (que agora é só a plaqueta) escalado para
                        // ocupar a página inteira e centralizado.
                        object layoutObj = doc.GetType().InvokeMember("ActiveLayout", System.Reflection.BindingFlags.GetProperty, null, doc, null);
                        try
                        {
                            layoutObj.GetType().InvokeMember("PlotType", System.Reflection.BindingFlags.SetProperty, null, layoutObj, new object[] { 1 }); // AcPlotType.acExtents
                            layoutObj.GetType().InvokeMember("UseStandardScale", System.Reflection.BindingFlags.SetProperty, null, layoutObj, new object[] { true });
                            layoutObj.GetType().InvokeMember("StandardScale", System.Reflection.BindingFlags.SetProperty, null, layoutObj, new object[] { 0 }); // AcPlotScale.acScaleToFit
                            layoutObj.GetType().InvokeMember("CenterPlot", System.Reflection.BindingFlags.SetProperty, null, layoutObj, new object[] { true });
                            DebugLog.Log("GSTARCAD", "Layout ajustado para plotar por extents, escala 'ajustar à página', centralizado.");
                        }
                        catch (Exception exLayout)
                        {
                            DebugLog.Log("AVISO AJUSTE LAYOUT", "Não foi possível ajustar área/escala de plotagem (PDF pode sair fora do tamanho esperado) -> " + exLayout.Message);
                        }
                        finally
                        {
                            SafeRelease(ref layoutObj);
                        }

                        object plotObj = doc.GetType().InvokeMember("Plot", System.Reflection.BindingFlags.GetProperty, null, doc, null);
                        try
                        {
                            object plotou = plotObj.GetType().InvokeMember(
                                "PlotToFile",
                                System.Reflection.BindingFlags.InvokeMethod,
                                null,
                                plotObj,
                                new object[] { pdfFile, "DWG To PDF.pc3" });
                            if (plotou is bool && !(bool)plotou)
                                throw new IOException("O GstarCAD recusou a plotagem.");
                        }
                        finally
                        {
                            SafeRelease(ref plotObj);
                        }

                        if (new FileInfo(pdfFile).Length == 0)
                            throw new IOException("O PDF da plaqueta está vazio.");
                        DebugLog.Log("GSTARCAD", "PDF da plaqueta recortada exportado: " + pdfFile);
                    }
                    catch (Exception exPdf)
                    {
                        // ex.Message em chamadas COM tardias costuma ser só o texto
                        // genérico do wrapper ("uma exceção foi acionada..."). O
                        // motivo real geralmente está na InnerException.
                        string detalhe = exPdf.Message;
                        Exception interna = exPdf.InnerException;
                        while (interna != null)
                        {
                            detalhe += " | InnerException: " + interna.GetType().Name + ": " + interna.Message;
                            interna = interna.InnerException;
                        }
                        DebugLog.Log("ERRO EXPORTAR PDF", pdfFile + " -> " + detalhe);
                        throw new IOException("Falha ao gerar o PDF da plaqueta: " + detalhe, exPdf);
                    }
                }
                catch (Exception ex)
                {
                    DebugLog.Log("ERRO RECORTE", arquivo + " -> " + ex.Message);
                    throw;
                }
                finally
                {
                    if (doc != null)
                    {
                        try
                        {
                            doc.GetType().InvokeMember("Close", System.Reflection.BindingFlags.InvokeMethod, null, doc, new object[] { false });
                        }
                        catch { }
                    }

                    SafeRelease(ref model);
                    SafeRelease(ref doc);
                }
            }

            // Não fecha o GstarCAD aqui de propósito. ExportPlaquetaTecnica.Run
            // chama RecortarPlaquetas uma vez POR PROJETO — se fechássemos ao
            // final de cada chamada, o próximo projeto teria que relançar e
            // esperar o GstarCAD inicializar de novo (10-20s), em vez de
            // reaproveitar a instância já aberta no início deste método.
        }
        finally
        {
            SafeRelease(ref documents);
            SafeRelease(ref gcad);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }

    // Chamado uma vez, depois de processar todos os projetos do lote (não
    // dentro de RecortarPlaquetas, que roda uma vez por projeto — ver
    // comentário lá). Se não houver instância aberta, não faz nada.
    public static void FecharGstarCAD()
    {
        if (!abertoPeloRecorte)
            return;

        object gcad = null;
        try
        {
            gcad = ComHelper.GetActiveObject("Gcad.Application");
            gcad.GetType().InvokeMember("Quit", System.Reflection.BindingFlags.InvokeMethod, null, gcad, null);
            DebugLog.Log("GSTARCAD", "Encerrado ao final do lote.");
        }
        catch (Exception ex)
        {
            DebugLog.Log("GSTARCAD", "Nada a encerrar (ou falha ao encerrar) -> " + ex.Message);
        }
        finally
        {
            abertoPeloRecorte = false;
            SafeRelease(ref gcad);
        }
    }

    // Com Visible=false (ou até com true), qualquer caixa de diálogo modal
    // (aviso de objetos proxy, recuperação de desenho, etc.) pode travar a
    // automação esperando um clique que nunca vem. Suprime essas notificações
    // no documento que estamos processando.
    private static void AplicarSysVarsRecorte(object doc)
    {
        DefinirVariavel(doc, "FILEDIA", 0);
        DefinirVariavel(doc, "CMDDIA", 0);
        DefinirVariavel(doc, "PROXYNOTICE", 0);
        DefinirVariavel(doc, "PROXYSHOW", 0);
        DefinirVariavel(doc, "ATTDIA", 0);
        DefinirVariavel(doc, "NOMUTT", 1);
        // Textos com campos dinâmicos (FIELD) do EPLAN podem travar o
        // GstarCAD tentando reavaliá-los ao salvar. Não precisamos do
        // valor atualizado do campo, só da geometria — desliga.
        DefinirVariavel(doc, "FIELDEVAL", 0);
        // Não precisamos do backup .bak a cada gravação — é uma cópia
        // do arquivo original que este script já reexporta do zero a
        // cada execução, então só gera I/O desnecessário.
        DefinirVariavel(doc, "ISAVEBAK", 0);
    }

    private static void DefinirVariavel(object doc, string nome, object valor)
    {
        try
        {
            doc.GetType().InvokeMember(
                "SetVariable",
                System.Reflection.BindingFlags.InvokeMethod,
                null,
                doc,
                new object[] { nome, valor });
        }
        catch (Exception ex)
        {
            DebugLog.Log("SETVAR", nome + "=" + valor + " -> " + ex.Message);
        }
    }

    // Se o GstarCAD já abriu este arquivo direto (passado como argumento na
    // inicialização), o ActiveDocument já É esse arquivo — chamar Open de
    // novo poderia falhar ("já está aberto") ou duplicar. Reaproveita o
    // documento ativo quando o caminho coincide; só abre de fato se for
    // outro arquivo (ou se não conseguir confirmar o caminho ativo).
    private static object ObterDocumentoJaAbertoOuAbrir(object gcad, object documents, string arquivo)
    {
        object ativo = null;
        try
        {
            ativo = gcad.GetType().InvokeMember("ActiveDocument", System.Reflection.BindingFlags.GetProperty, null, gcad, null);
            string fullName = ativo.GetType().InvokeMember("FullName", System.Reflection.BindingFlags.GetProperty, null, ativo, null) as string;
            if (fullName != null && string.Equals(fullName, arquivo, StringComparison.OrdinalIgnoreCase))
            {
                DebugLog.Log("GSTARCAD", "Reaproveitando documento já ativo: " + arquivo);
                return ativo;
            }
        }
        catch { }

        SafeRelease(ref ativo);
        return AbrirDocumentoComRetry(documents, arquivo, 6, 1500);
    }

    // Chamadas de automação logo após a inicialização do GstarCAD podem ser
    // rejeitadas pelo COM (ex.: RPC_E_CALL_REJECTED) mesmo com a instância já
    // conectada. Tenta novamente algumas vezes antes de desistir.
    private static object AbrirDocumentoComRetry(object documents, string arquivo, int tentativas, int delayMs)
    {
        Exception ultimaFalha = null;
        for (int t = 1; t <= tentativas; t++)
        {
            try
            {
                return documents.GetType().InvokeMember(
                    "Open",
                    System.Reflection.BindingFlags.InvokeMethod,
                    null,
                    documents,
                    new object[] { arquivo, false });
            }
            catch (Exception ex)
            {
                ultimaFalha = ex;
                DebugLog.Log("RETRY OPEN", arquivo + " (tentativa " + t + "/" + tentativas + ") -> " + ex.Message);
                Thread.Sleep(delayMs);
            }
        }
        throw ultimaFalha;
    }

    // Efeito visual só — a entidade em si já é excluída imediatamente; isto
    // só controla de quanto em quanto tempo a tela é redesenhada. Forçar
    // redraw (Update) a cada exclusão tem custo de COM próprio; redesenhando
    // só a cada N exclusões, o lote ainda parece "sumindo" progressivamente,
    // mas processa bem mais rápido. Intervalo maior = menos chamadas de
    // Update() = mais rápido, mas com "saltos" mais visíveis na animação.
    private const int IntervaloRedrawEntidades = 200;
    private const int AtrasoVisualExclusaoMs = 1;

    // ObjectName e Layer só servem para a linha "DIAG ENTIDADE" do log — cada
    // um é uma chamada COM própria (round-trip até o GstarCAD), então pedi-los
    // para TODAS as ~900 entidades da plaqueta é o maior custo do recorte.
    // Desligado por padrão: mantém só o resumo final (Mantidos/Removidos) e
    // os avisos de erro, que já bastam no dia a dia. Ligue de novo só quando
    // precisar depurar a regra de recorte (ver exatamente o que foi
    // removido/mantido e por quê).
    private static readonly bool LogDiagnosticoDetalhadoEntidades = false;

    private static void RecortarEntidadesForaDaJanela(object gcad, object model, double x0Padrao, double y0Padrao, double x0Aura, double y0Aura, double largura, double altura)
    {
        const double tolerancia = 0.5;

        int total = (int)model.GetType().InvokeMember("Count", System.Reflection.BindingFlags.GetProperty, null, model, null);
        int removidos = 0;
        int mantidos = 0;

        // Fase 1: captura TODAS as referências por índice antes de excluir
        // qualquer entidade. Entidades apagadas ficam como "tumbas" na base
        // até um PURGE — se a exclusão acontecesse dentro deste mesmo loop
        // por índice, cada Item(i) subsequente teria que varrer um número
        // crescente de tumbas para achar o i-ésimo item vivo, ficando cada
        // vez mais lento até parecer travado. Coletando tudo primeiro (sem
        // nenhuma exclusão ainda), cada Item(i) aqui é sempre O(1)/estável.
        //
        // De brinde, já que estamos visitando cada entidade mesmo, aproveita
        // pra detectar se é uma plaqueta do cliente Aura (texto começando com
        // "aura", em qualquer caixa) — evita uma segunda passada só pra isso.
        var entidades = new List<object>(total);
        bool clienteAura = false;
        for (int i = 0; i < total; i++)
        {
            object entidade = null;
            try
            {
                entidade = model.GetType().InvokeMember("Item", System.Reflection.BindingFlags.InvokeMethod, null, model, new object[] { i });
                entidades.Add(entidade);

                if (!clienteAura)
                {
                    try
                    {
                        string tipoTexto = entidade.GetType().InvokeMember("ObjectName", System.Reflection.BindingFlags.GetProperty, null, entidade, null) as string;
                        if (tipoTexto == "AcDbText" || tipoTexto == "AcDbMText")
                        {
                            string texto = entidade.GetType().InvokeMember("TextString", System.Reflection.BindingFlags.GetProperty, null, entidade, null) as string;
                            if (texto != null && texto.Trim().StartsWith("aura", StringComparison.OrdinalIgnoreCase))
                            {
                                clienteAura = true;
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        double x0 = clienteAura ? x0Aura : x0Padrao;
        double y0 = clienteAura ? y0Aura : y0Padrao;
        if (clienteAura)
        {
            DebugLog.Log("GSTARCAD", "Cliente Aura detectado — usando origem alternativa (" + x0 + "," + y0 + ").");
        }

        double xMin = x0 - tolerancia;
        double xMax = x0 + largura + tolerancia;
        double yMin = y0 - tolerancia;
        double yMax = y0 + altura + tolerancia;

        // Fase 2: classifica e exclui usando as referências já capturadas —
        // nunca mais consulta a coleção por índice. O log de cada entidade é
        // acumulado em memória e gravado em um único I/O ao final — abrir e
        // fechar o arquivo por entidade era o maior custo do loop.
        var logBuffer = new List<string>(entidades.Count + 1);

        foreach (object entidadeRef in entidades)
        {
            object entidade = entidadeRef;
            string tipo = "?";
            string layer = "?";
            if (LogDiagnosticoDetalhadoEntidades)
            {
                try { tipo = entidade.GetType().InvokeMember("ObjectName", System.Reflection.BindingFlags.GetProperty, null, entidade, null).ToString(); } catch { }
                try { layer = entidade.GetType().InvokeMember("Layer", System.Reflection.BindingFlags.GetProperty, null, entidade, null).ToString(); } catch { }
            }

            bool foraDaJanela;
            double[] minPoint = null;
            double[] maxPoint = null;
            try
            {
                foraDaJanela = EntidadeForaDaJanela(entidade, xMin, xMax, yMin, yMax, out minPoint, out maxPoint);
            }
            catch (Exception ex)
            {
                logBuffer.Add(DebugLog.Formatar("AVISO BOUNDINGBOX", tipo + "/" + layer + " -> " + ex.Message));
                foraDaJanela = false;
            }

            if (LogDiagnosticoDetalhadoEntidades)
            {
                string bboxTxt = (minPoint != null && maxPoint != null)
                    ? "min(" + minPoint[0].ToString("0.00", CultureInfo.InvariantCulture) + "," + minPoint[1].ToString("0.00", CultureInfo.InvariantCulture) + ") max(" + maxPoint[0].ToString("0.00", CultureInfo.InvariantCulture) + "," + maxPoint[1].ToString("0.00", CultureInfo.InvariantCulture) + ")"
                    : "sem bbox";

                logBuffer.Add(DebugLog.Formatar("DIAG ENTIDADE", "tipo=" + tipo + " layer=" + layer + " bbox=" + bboxTxt + " -> " + (foraDaJanela ? "REMOVIDO" : "MANTIDO")));
            }

            if (foraDaJanela)
            {
                try
                {
                    entidade.GetType().InvokeMember("Delete", System.Reflection.BindingFlags.InvokeMethod, null, entidade, null);
                    removidos++;

                    if (removidos % IntervaloRedrawEntidades == 0)
                    {
                        try { gcad.GetType().InvokeMember("Update", System.Reflection.BindingFlags.InvokeMethod, null, gcad, null); }
                        catch { }
                        Thread.Sleep(AtrasoVisualExclusaoMs);
                    }
                }
                catch (Exception ex)
                {
                    logBuffer.Add(DebugLog.Formatar("ERRO AO EXCLUIR ENTIDADE", ex.Message));
                }
            }
            else
            {
                mantidos++;
            }

            SafeRelease(ref entidade);
        }

        // Redraw final: com o redesenho a cada N exclusões, as últimas podem
        // não ter sido refletidas na tela ainda.
        try { gcad.GetType().InvokeMember("Update", System.Reflection.BindingFlags.InvokeMethod, null, gcad, null); }
        catch { }

        logBuffer.Add(DebugLog.Formatar("GSTARCAD", "Recorte concluído. Mantidos: " + mantidos + " | Removidos: " + removidos));
        DebugLog.LogMany(logBuffer);
    }

    private static bool EntidadeForaDaJanela(object entidade, double xMin, double xMax, double yMin, double yMax, out double[] minPoint, out double[] maxPoint)
    {
        object[] args = new object[] { null, null };
        System.Reflection.ParameterModifier pm = new System.Reflection.ParameterModifier(2);

        pm[0] = true;
        pm[1] = true;

        System.Reflection.ParameterModifier[] mods = new System.Reflection.ParameterModifier[] { pm };

        entidade.GetType().InvokeMember(
            "GetBoundingBox",
            System.Reflection.BindingFlags.InvokeMethod,
            null,
            entidade,
            args,
            mods,
            null,
            null);

        minPoint = (double[])args[0];
        maxPoint = (double[])args[1];

        return maxPoint[0] < xMin || minPoint[0] > xMax || maxPoint[1] < yMin || minPoint[1] > yMax;
    }

    private static void SafeRelease(ref object obj)
    {
        try
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                Marshal.ReleaseComObject(obj);
            }
        }
        catch { }
        obj = null;
    }
}
#endregion

#region CLONEPROJETO
public class ClonarProjeto
{
    [DeclareAction("ClonarProjeto")]
    public void Run(ActionCallingContext ctx)
    {
        try
        {
            ActionCallingContext accSel = new ActionCallingContext();
            accSel.AddParameter("TYPE", "PROJECTS");

            CommandLineInterpreter cli = new CommandLineInterpreter();
            cli.Execute("selectionset", accSel);

            string projetosParam = "";
            accSel.GetParameter("PROJECTS", ref projetosParam);

            if (string.IsNullOrEmpty(projetosParam))
            {
                EplanDialog.MostrarAviso("Nenhum projeto selecionado.");
                return;
            }

            string[] projetos = projetosParam.Split(
                new char[] { ';' },
                StringSplitOptions.RemoveEmptyEntries);

            if (projetos.Length != 1)
            {
                EplanDialog.MostrarAviso("Selecione exatamente um projeto para clonar.");
                return;
            }

            string projetoPath = projetos[0];
            string projectName = Path.GetFileNameWithoutExtension(projetoPath);
            string extensao = Path.GetExtension(projetoPath);
            string pasta = Path.GetDirectoryName(projetoPath);

            var form = new ClonarProjetoForm(projectName);
            if (form.ShowDialog() != DialogResult.OK)
            {
                // Usuário fechou com X ou clicou em Cancelar — encerra silenciosamente
                return;
            }

            string[] nomesCopias = form.NomesCopias;

            int sucesso = 0;
            int erro = 0;

            foreach (string nomeCopia in nomesCopias)
            {
                Progress progress = new Progress("SimpleProgress");
                progress.SetAllowCancel(false);
                progress.SetTitle("Clonando: " + nomeCopia);
                progress.ShowImmediately();

                try
                {
                    progress.BeginPart(100, nomeCopia);
                    progress.SetActionText("Gerando cópia...");

                    string arquivoDestino = Path.Combine(pasta, nomeCopia + extensao);

                    if (File.Exists(arquivoDestino))
                        throw new Exception("Já existe um arquivo com este nome:\n" + arquivoDestino);

                    ActionCallingContext accClone = new ActionCallingContext();
                    accClone.AddParameter("TYPE", "CREATESNAPSHOTCOPY");
                    accClone.AddParameter("PROJECTNAME", projetoPath);
                    accClone.AddParameter("FILENAME", arquivoDestino);

                    if (!cli.Execute("projectmanagement", accClone))
                        throw new InvalidOperationException("O EPLAN não criou a cópia: " + arquivoDestino);

                    progress.SetActionText("Aguardando liberação do arquivo...");
                    AguardarArquivoLiberado(arquivoDestino);

                    progress.EndPart(true);
                    sucesso++;
                }
                catch (Exception ex)
                {
                    progress.EndPart(false);
                    erro++;

                    EplanDialog.MostrarErro("Erro ao clonar:\n" + nomeCopia + "\n\n" + ex.Message);
                }
            }

            if (erro > 0)
                EplanDialog.MostrarAviso("Clonagem finalizada.\n\n✔ Sucesso: " + sucesso + "\n✖ Erros: " + erro);
            else
                EplanDialog.MostrarSucesso("Clonagem finalizada.\n\n✔ Sucesso: " + sucesso);
        }
        catch (Exception ex)
        {
            EplanDialog.MostrarErro("Erro geral: " + ex.Message);
        }
    }

    // Espera em polling curto (em vez de um Thread.Sleep fixo) até o EPLAN
    // liberar o arquivo recém-clonado, tentando abri-lo com FileShare.None —
    // mesma técnica já usada em ExportDWGEmissao.Run para não adiantar o
    // próximo passo antes do arquivo estar realmente pronto.
    private static void AguardarArquivoLiberado(string caminhoArquivo)
    {
        const int intervaloMs = 200;
        const int tentativasMax = 150; // 150 * 200ms = 30s de teto de segurança

        for (int tentativa = 0; tentativa < tentativasMax; tentativa++)
        {
            Thread.Sleep(intervaloMs);

            if (!File.Exists(caminhoArquivo))
                continue;

            try
            {
                using (FileStream fs = new FileStream(caminhoArquivo, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                return;
            }
            catch
            {
                // Ainda em uso pelo EPLAN — tenta de novo
            }
        }

        throw new IOException("Tempo limite aguardando a criação e liberação da cópia: " + caminhoArquivo);
    }
}

public class ClonarProjetoForm : Form
{
    public string[] NomesCopias { get; private set; }

    private readonly string projectName;

    // Mesma paleta usada em SelecionarEsquemaForm / EplanDialog
    private readonly Color corFundo = Color.FromArgb(45, 45, 48);
    private readonly Color corFundoInput = Color.FromArgb(30, 30, 30);
    private readonly Color corBorda = Color.FromArgb(70, 70, 75);
    private readonly Color corTexto = Color.FromArgb(220, 220, 220);
    private readonly Color corTextoLabel = Color.FromArgb(180, 180, 180);
    private readonly Color corBotaoOk = Color.FromArgb(30, 30, 30);
    private readonly Color corBotaoOkHover = Color.FromArgb(50, 50, 50);
    private readonly Color corBotaoCan = Color.FromArgb(63, 63, 70);
    private readonly Color corBotaoCanHov = Color.FromArgb(85, 85, 92);

    private NumericUpDown numQuantidade;
    private RadioButton radioSim;
    private RadioButton radioNao;
    private Panel painelNomes;
    private Panel separador;
    private Panel painelBotoes;
    private Button btnOk;
    private Button btnCancelar;
    private List<TextBox> camposNomes = new List<TextBox>();

    private const int ALTURA_BASE = 232;
    private const int ALTURA_PAINEL_NOMES = 160;

    public ClonarProjetoForm(string projectName)
    {
        this.projectName = projectName;

        Text = "Clonar projeto";
        ClientSize = new Size(440, ALTURA_BASE);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = corFundo;
        ForeColor = corTexto;

        var lblTitulo = new Label
        {
            Text = "Clonar projeto: " + projectName,
            Left = 16,
            Top = 16,
            Width = 400,
            Height = 18,
            Font = new Font("Segoe UI", 9f, FontStyle.Regular),
            ForeColor = corTextoLabel,
            BackColor = Color.Transparent
        };

        var lblQtd = new Label
        {
            Text = "Quantidade de cópias:",
            Left = 16,
            Top = 50,
            Width = 160,
            Height = 22,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = corTextoLabel,
            BackColor = Color.Transparent
        };

        numQuantidade = new NumericUpDown
        {
            Left = 184,
            Top = 47,
            Width = 70,
            Height = 24,
            Minimum = 1,
            Maximum = 20,
            Value = 1,
            Font = new Font("Segoe UI", 9f),
            BackColor = corFundoInput,
            ForeColor = corTexto,
            BorderStyle = BorderStyle.FixedSingle
        };
        numQuantidade.ValueChanged += (s, e) => AtualizarCamposNomes();

        var lblNomear = new Label
        {
            Text = "Nomear cada cópia individualmente?",
            Left = 16,
            Top = 84,
            Width = 300,
            Height = 18,
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = corTextoLabel,
            BackColor = Color.Transparent
        };

        radioSim = new RadioButton
        {
            Text = "Sim",
            Left = 16,
            Top = 106,
            Width = 60,
            ForeColor = corTexto,
            Font = new Font("Segoe UI", 9f)
        };

        radioNao = new RadioButton
        {
            Text = "Não",
            Left = 90,
            Top = 106,
            Width = 60,
            Checked = true,
            ForeColor = corTexto,
            Font = new Font("Segoe UI", 9f)
        };

        radioSim.CheckedChanged += (s, e) => { if (radioSim.Checked) MostrarCamposNomes(); };
        radioNao.CheckedChanged += (s, e) => { if (radioNao.Checked) EsconderCamposNomes(); };

        painelNomes = new Panel
        {
            Left = 16,
            Top = 134,
            Width = 392,
            Height = ALTURA_PAINEL_NOMES,
            AutoScroll = true,
            BackColor = corFundoInput,
            Visible = false
        };

        separador = new Panel
        {
            Left = 0,
            Top = ALTURA_BASE - 58,
            Width = 440,
            Height = 1,
            BackColor = corBorda
        };

        painelBotoes = new Panel
        {
            Left = 0,
            Top = ALTURA_BASE - 57,
            Width = 440,
            Height = 58,
            BackColor = Color.FromArgb(37, 37, 38)
        };

        btnOk = new Button
        {
            Text = "OK",
            Width = 88,
            Height = 30,
            Left = 224,
            Top = 13,
            FlatStyle = FlatStyle.Flat,
            BackColor = corBotaoOk,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 9f),
            Cursor = Cursors.Hand
        };
        btnOk.FlatAppearance.BorderSize = 1;
        btnOk.FlatAppearance.MouseOverBackColor = corBotaoOkHover;

        btnCancelar = new Button
        {
            Text = "Cancelar",
            Width = 88,
            Height = 30,
            Left = 322,
            Top = 13,
            FlatStyle = FlatStyle.Flat,
            BackColor = corBotaoCan,
            ForeColor = corTexto,
            Font = new Font("Segoe UI", 9f),
            Cursor = Cursors.Hand
        };
        btnCancelar.FlatAppearance.BorderSize = 0;
        btnCancelar.FlatAppearance.MouseOverBackColor = corBotaoCanHov;

        btnOk.Click += BtnOk_Click;
        btnCancelar.Click += (s, e) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        FormClosing += (s, e) =>
        {
            if (DialogResult != DialogResult.OK && DialogResult != DialogResult.Cancel)
                DialogResult = DialogResult.Cancel;
        };

        painelBotoes.Controls.Add(btnOk);
        painelBotoes.Controls.Add(btnCancelar);

        Controls.Add(lblTitulo);
        Controls.Add(lblQtd);
        Controls.Add(numQuantidade);
        Controls.Add(lblNomear);
        Controls.Add(radioSim);
        Controls.Add(radioNao);
        Controls.Add(painelNomes);
        Controls.Add(separador);
        Controls.Add(painelBotoes);
    }

    private void MostrarCamposNomes()
    {
        painelNomes.Visible = true;
        ClientSize = new Size(ClientSize.Width, ALTURA_BASE + ALTURA_PAINEL_NOMES);
        RepositionarRodape();
        AtualizarCamposNomes();
    }

    private void EsconderCamposNomes()
    {
        painelNomes.Visible = false;
        ClientSize = new Size(ClientSize.Width, ALTURA_BASE);
        RepositionarRodape();
    }

    private void RepositionarRodape()
    {
        int topoRodape = painelNomes.Visible
            ? painelNomes.Top + painelNomes.Height + 10
            : ALTURA_BASE - 58;

        separador.Top = topoRodape;
        painelBotoes.Top = topoRodape + 1;
    }

    // Recria os campos de nome sempre que a quantidade muda com "Sim"
    // selecionado, pré-preenchendo com o nome padrão (Projeto - Cópia N)
    // para que o usuário só precise ajustar o que quiser.
    private void AtualizarCamposNomes()
    {
        if (!radioSim.Checked)
            return;

        painelNomes.Controls.Clear();
        camposNomes.Clear();

        int quantidade = (int)numQuantidade.Value;

        for (int i = 0; i < quantidade; i++)
        {
            var lbl = new Label
            {
                Text = "Cópia " + (i + 1) + ":",
                Left = 8,
                Top = 8 + i * 32,
                Width = 70,
                Height = 20,
                ForeColor = corTextoLabel,
                Font = new Font("Segoe UI", 8.5f),
                BackColor = Color.Transparent
            };

            var txt = new TextBox
            {
                Left = 84,
                Top = 6 + i * 32,
                Width = 280,
                Font = new Font("Segoe UI", 9f),
                BackColor = corFundo,
                ForeColor = corTexto,
                BorderStyle = BorderStyle.FixedSingle,
                Text = projectName + " - Cópia " + (i + 1)
            };

            painelNomes.Controls.Add(lbl);
            painelNomes.Controls.Add(txt);
            camposNomes.Add(txt);
        }
    }

    private void BtnOk_Click(object sender, EventArgs e)
    {
        int quantidade = (int)numQuantidade.Value;

        if (radioSim.Checked)
        {
            var nomes = new List<string>();
            foreach (var txt in camposNomes)
            {
                string nome = txt.Text.Trim();
                if (string.IsNullOrEmpty(nome))
                {
                    MessageBox.Show(
                        "Preencha o nome de todas as cópias ou selecione \"Não\" para usar o nome padrão.",
                        "Aviso",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }
                nomes.Add(nome);
            }
            NomesCopias = nomes.ToArray();
        }
        else
        {
            var nomes = new string[quantidade];
            for (int i = 0; i < quantidade; i++)
            {
                nomes[i] = quantidade == 1
                    ? projectName + " - Cópia"
                    : projectName + " - Cópia " + (i + 1);
            }
            NomesCopias = nomes;
        }

        DialogResult = DialogResult.OK;
        Close();
    }
}
#endregion

#region ESTILIZACAO
/// <summary>
/// Caixa de diálogo estilizada no tema escuro do EPLAN.
/// Substitui MessageBox.Show em todos os scripts de exportação.
/// </summary>
public static class EplanDialog
{
    public static string DetalharFalha(ActionCallingContext contexto, string resumo)
    {
        if (contexto.SysMessages == null)
            return resumo;

        var mensagens = contexto.SysMessages.GetSysMsgEnumerator();
        while (mensagens.MoveNext())
        {
            string mensagem = (mensagens.Current as Exception)?.Message;
            if (!string.IsNullOrWhiteSpace(mensagem))
                return resumo + "\n\n" + mensagem;
        }
        return resumo;
    }

    // ── Paleta ────────────────────────────────────────────────────
    private static readonly Color CorFundo = Color.FromArgb(45, 45, 48);
    private static readonly Color CorFundoRodape = Color.FromArgb(37, 37, 38);
    private static readonly Color CorBorda = Color.FromArgb(70, 70, 75);
    private static readonly Color CorTexto = Color.FromArgb(200, 200, 200);
    private static readonly Color CorBotaoPrim = Color.FromArgb(30, 30, 30);
    private static readonly Color CorBotaoPrimH = Color.FromArgb(50, 50, 50);
    private static readonly Color CorBotaoSec = Color.FromArgb(63, 63, 70);
    private static readonly Color CorBotaoSecH = Color.FromArgb(85, 85, 92);

    private static readonly Color CorErro = Color.FromArgb(224, 85, 85);
    private static readonly Color CorAviso = Color.FromArgb(220, 168, 0);
    private static readonly Color CorSucesso = Color.FromArgb(61, 184, 112);
    private static readonly Color CorInfo = Color.FromArgb(0, 122, 204);

    // ── API pública ───────────────────────────────────────────────

    public static void MostrarErro(string mensagem, string titulo = "Erro")
    {
        Mostrar(mensagem, titulo, CorErro, "✖", "OK", null);
    }

    public static void MostrarAviso(string mensagem, string titulo = "Aviso")
    {
        Mostrar(mensagem, titulo, CorAviso, "⚠", "OK", null);
    }

    public static void MostrarSucesso(string mensagem, string titulo = "Concluído")
    {
        Mostrar(mensagem, titulo, CorSucesso, "✔", "OK", null);
    }

    /// <summary>Pergunta Sim/Não. Retorna true somente se o usuário clicar em "Sim".</summary>
    public static bool Perguntar(string mensagem, string titulo = "Confirmação")
    {
        return Mostrar(mensagem, titulo, CorInfo, "?", "Sim", "Não") == DialogResult.Yes;
    }

    // ── Construção interna ────────────────────────────────────────

    private static DialogResult Mostrar(
        string mensagem, string titulo,
        Color corAcento, string icone,
        string textoBotaoPrim, string textoBotaoSec)
    {
        const int ALTURA_BARRA = 32;

        Color fundoIcone = Color.FromArgb(
            Blend(corAcento.R, 45, 0.18),
            Blend(corAcento.G, 45, 0.18),
            Blend(corAcento.B, 45, 0.18));

        var form = new Form();
        form.FormBorderStyle = FormBorderStyle.None;   // <-- APENAS ESTA, sem sobrescrever
        form.StartPosition = FormStartPosition.CenterScreen;
        form.BackColor = CorFundo;
        form.ForeColor = CorTexto;
        form.AutoSize = false;
        form.Width = 400;

        // ── Barra de título customizada ───────────────────────
        var barra = new Panel();
        barra.BackColor = Color.FromArgb(0, 0, 0);
        barra.Size = new Size(400, ALTURA_BARRA);
        barra.Location = new Point(0, 0);

        int raio = 6;

        var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddArc(0, 0, raio * 2, raio * 2, 180, 90);           // canto superior esquerdo
        path.AddArc(barra.Width - raio * 2, 0, raio * 2, raio * 2, 270, 90); // canto superior direito
        path.AddLine(barra.Width, raio, barra.Width, barra.Height); // lado direito (reto)
        path.AddLine(barra.Width, barra.Height, 0, barra.Height);   // base (reta)
        path.AddLine(0, barra.Height, 0, raio);                     // lado esquerdo (reto)
        path.CloseFigure();

        barra.Region = new Region(path);

        var lblBarraTitulo = new Label();
        lblBarraTitulo.Text = titulo;
        lblBarraTitulo.ForeColor = Color.FromArgb(220, 220, 220);
        lblBarraTitulo.BackColor = Color.Transparent;
        lblBarraTitulo.Font = new Font("Segoe UI", 9f);
        lblBarraTitulo.Location = new Point(10, 8);
        lblBarraTitulo.AutoSize = true;

        var btnFechar = new Button();
        btnFechar.Text = "✕";
        btnFechar.Size = new Size(32, ALTURA_BARRA);
        btnFechar.Location = new Point(368, 0);
        btnFechar.FlatStyle = FlatStyle.Flat;
        btnFechar.BackColor = Color.Transparent;
        btnFechar.ForeColor = Color.FromArgb(180, 180, 180);
        btnFechar.Font = new Font("Segoe UI", 9f);
        btnFechar.Cursor = Cursors.Hand;
        btnFechar.FlatAppearance.BorderSize = 0;
        btnFechar.FlatAppearance.MouseOverBackColor = Color.FromArgb(196, 43, 28);
        btnFechar.Click += delegate (object s, EventArgs e)
        {
            form.DialogResult = string.IsNullOrEmpty(textoBotaoSec)
                ? DialogResult.Cancel
                : DialogResult.No;
            form.Close();
        };

        barra.Controls.Add(lblBarraTitulo);
        barra.Controls.Add(btnFechar);

        // Arrastar janela pela barra
        bool arrastando = false;
        Point origem = Point.Empty;
        barra.MouseDown += delegate (object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { arrastando = true; origem = e.Location; }
        };
        barra.MouseMove += delegate (object s, MouseEventArgs e)
        {
            if (arrastando)
                form.Location = new Point(
                    form.Left + e.X - origem.X,
                    form.Top + e.Y - origem.Y);
        };
        barra.MouseUp += delegate (object s, MouseEventArgs e) { arrastando = false; };

        // Borda fina
        form.Paint += delegate (object s, PaintEventArgs e)
        {
            ControlPaint.DrawBorder(e.Graphics, form.ClientRectangle,
                CorBorda, ButtonBorderStyle.Solid);
        };

        // ── Conteúdo (todos com +ALTURA_BARRA no Y) ───────────
        var painelIcone = new Panel();
        painelIcone.Size = new Size(40, 40);
        painelIcone.Location = new Point(20, 20 + ALTURA_BARRA);
        painelIcone.BackColor = fundoIcone;

        string iconeC = icone;
        Color acentoC = corAcento;
        Color fundoC = fundoIcone;
        painelIcone.Paint += delegate (object s, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.FillEllipse(new SolidBrush(fundoC), new Rectangle(0, 0, 39, 39));
            var sf = new StringFormat();
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            e.Graphics.DrawString(iconeC,
                new Font("Segoe UI", 13f, FontStyle.Bold),
                new SolidBrush(acentoC),
                new RectangleF(0, 0, 40, 40), sf);
        };

        var lblTitulo = new Label();
        lblTitulo.Text = titulo.ToUpper();
        lblTitulo.Location = new Point(72, 20 + ALTURA_BARRA);
        lblTitulo.Size = new Size(295, 16);
        lblTitulo.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
        lblTitulo.ForeColor = corAcento;
        lblTitulo.BackColor = Color.Transparent;

        var lblMensagem = new Label();
        lblMensagem.Text = mensagem;
        lblMensagem.Location = new Point(72, 42 + ALTURA_BARRA);
        lblMensagem.Size = new Size(295, 60);
        lblMensagem.Font = new Font("Segoe UI", 9f);
        lblMensagem.ForeColor = CorTexto;
        lblMensagem.BackColor = Color.Transparent;
        lblMensagem.AutoSize = false;
        using (Graphics g = lblMensagem.CreateGraphics())
        {
            SizeF sz = g.MeasureString(mensagem, lblMensagem.Font, lblMensagem.Width);
            lblMensagem.Height = (int)Math.Ceiling(sz.Height) + 8;
        }

        int yCorpo = Math.Max(painelIcone.Bottom, lblMensagem.Bottom) + 16;

        var separador = new Panel();
        separador.Location = new Point(0, yCorpo);
        separador.Size = new Size(400, 1);
        separador.BackColor = CorBorda;

        var painelRodape = new Panel();
        painelRodape.Location = new Point(0, yCorpo + 1);
        painelRodape.Size = new Size(400, 46);
        painelRodape.BackColor = CorFundoRodape;

        var btnPrim = CriarBotao(textoBotaoPrim, CorBotaoPrim, CorBotaoPrimH, Color.White);
        btnPrim.Location = new Point(400 - btnPrim.Width - 12, 8);
        btnPrim.Click += delegate (object s, EventArgs e)
        {
            form.DialogResult = textoBotaoPrim == "Sim"
                ? DialogResult.Yes
                : DialogResult.OK;
            form.Close();
        };
        painelRodape.Controls.Add(btnPrim);

        if (!string.IsNullOrEmpty(textoBotaoSec))
        {
            var btnSec = CriarBotao(textoBotaoSec, CorBotaoSec, CorBotaoSecH, CorTexto);
            btnSec.Location = new Point(btnPrim.Left - btnSec.Width - 6, 8);
            btnSec.Click += delegate (object s, EventArgs e)
            {
                form.DialogResult = DialogResult.No;
                form.Close();
            };
            painelRodape.Controls.Add(btnSec);
        }

        form.ClientSize = new Size(400, painelRodape.Bottom);

        // barra DEVE ser adicionada por último para ficar na frente
        form.Controls.Add(painelIcone);
        form.Controls.Add(lblTitulo);
        form.Controls.Add(lblMensagem);
        form.Controls.Add(separador);
        form.Controls.Add(painelRodape);
        form.Controls.Add(barra);

        return form.ShowDialog();
    }

    // ── Helpers ───────────────────────────────────────────────────

    private static Button CriarBotao(
        string texto, Color corFundo, Color corHover, Color corTexto)
    {
        var btn = new Button();
        btn.Text = texto;
        btn.Size = new Size(88, 30);
        btn.FlatStyle = FlatStyle.Flat;
        btn.BackColor = corFundo;
        btn.ForeColor = corTexto;
        btn.Font = new Font("Segoe UI", 9f);
        btn.Cursor = Cursors.Hand;
        btn.UseVisualStyleBackColor = false;
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.MouseOverBackColor = corHover;
        return btn;
    }

    /// <summary>Mistura um canal de cor com o fundo escuro sem usar alpha.</summary>
    private static int Blend(int canal, int fundo, double opacidade)
    {
        return (int)Math.Round(canal * opacidade + fundo * (1.0 - opacidade));
    }
}
#endregion

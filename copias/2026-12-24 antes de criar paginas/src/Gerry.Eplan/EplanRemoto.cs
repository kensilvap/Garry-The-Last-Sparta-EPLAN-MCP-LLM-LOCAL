using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Gerry.Contratos;

namespace Gerry.Eplan;

/// <summary>
/// EPLAN de verdade: Remote Client da própria instalação + script Gerry_EPLAN.cs carregado no EPLAN.
/// As DLLs são carregadas em tempo de execução, então a Gerry compila e testa sem o EPLAN.
/// </summary>
public sealed class EplanRemoto(int? pidDesejado = null) : IEplanGateway
{
    private const int ProtocoloEsperado = 2;
    private static readonly TimeSpan LimiteConexao = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LimiteLeitura = TimeSpan.FromMinutes(5);
    public static string Pasta => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gerry");

    private static readonly Lock TravaCarga = new();
    private static string? _bin;
    private static Assembly? _dll;

    private readonly SemaphoreSlim _umPorVez = new(1, 1);
    private object? _cliente;
    private int? _pidConectado;
    private Task? _presa;
    private string? _projetoDaLeitura;

    private sealed record RespostaScript
    {
        public int Protocolo { get; init; }
        public string Status { get; init; } = "";
        public string Mensagem { get; init; } = "";
        public int? ProcessoId { get; init; }
        public string? VersaoEplan { get; init; }
        public string? Projeto { get; init; }
        public string? CaminhoProjeto { get; init; }
        public string? ValorLido { get; init; }
        public string? PastaFormularios { get; init; }
        public string? PastaQuadros { get; init; }
        public List<Pagina>? Paginas { get; init; }
        public List<Dispositivo>? Dispositivos { get; init; }
        public List<ObjetoGrafico>? Objetos { get; init; }
        public List<AvisoEplan>? Avisos { get; init; }
        public List<Material>? Materiais { get; init; }
        public List<CampoTexto>? Campos { get; init; }
        public List<string>? Falhas { get; init; }
    }

    public async Task<EstadoConexao> ObterEstadoAsync(CancellationToken ct = default)
    {
        try
        {
            var r = await PedirAsync(new() { ["operacao"] = "estado" }, TimeSpan.FromSeconds(30), ct);
            return new(true, Situacoes.Conectado, "Conectado ao EPLAN.", r.VersaoEplan, r.ProcessoId, r.Projeto, r.CaminhoProjeto);
        }
        catch (EplanIndisponivelException ex) { return ex.Estado; }
    }

    public async Task<ProjetoLido> LerAsync(Leitura partes, string? pagina = null, CancellationToken ct = default)
    {
        var nomes = Enum.GetValues<Leitura>().Where(l => l != Leitura.Tudo && partes.HasFlag(l)).Select(l => l.ToString().ToLowerInvariant());
        var r = await PedirAsync(new() { ["operacao"] = "ler", ["partes"] = string.Join(',', nomes), ["pagina"] = pagina ?? "" }, LimiteLeitura, ct);
        _projetoDaLeitura = r.CaminhoProjeto;
        var falhas = r.Falhas ?? [];
        return new ProjetoLido
        {
            Projeto = r.Projeto ?? "", Paginas = r.Paginas ?? [], Dispositivos = r.Dispositivos ?? [],
            Objetos = r.Objetos ?? [], Avisos = r.Avisos ?? [], Falhas = falhas,
            ArquivosPadrao = partes.HasFlag(Leitura.Formularios)
                ? [.. Biblioteca(r.PastaFormularios, "formulario", "*.f*", falhas), .. Biblioteca(r.PastaQuadros, "quadro", "*.fn1", falhas)] : [],
        };
    }

    public async Task<ResultadoCorrecao> CorrigirAsync(Correcao c, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(c.Depois)) return new(false, "Faltou informar o novo valor.");
        if (_projetoDaLeitura is null) return new(false, "Faça a verificação do projeto antes de corrigir.");
        var r = await PedirAsync(new()
        {
            ["operacao"] = "corrigir", ["correcao"] = c.Operacao, ["id"] = c.IdAlvo,
            ["antes"] = c.Antes, ["depois"] = c.Depois, ["caminhoProjeto"] = _projetoDaLeitura,
        }, LimiteLeitura, ct, exigirOk: false);
        return new(r.Status == "ok", r.Mensagem, r.ValorLido);
    }

    public async Task<ResultadoCorrecao> CorrigirLoteAsync(IReadOnlyList<Correcao> lote, CancellationToken ct = default)
    {
        if (lote.Count == 0 || lote.Any(c => string.IsNullOrWhiteSpace(c.Depois))) return new(false, "Faltou informar o novo valor.");
        if (_projetoDaLeitura is null) return new(false, "Faça o pedido de novo antes de confirmar.");
        var pedido = new Dictionary<string, string> { ["operacao"] = "corrigir", ["quantos"] = lote.Count.ToString(), ["caminhoProjeto"] = _projetoDaLeitura };
        for (var i = 0; i < lote.Count; i++)
            (pedido["correcao." + i], pedido["id." + i], pedido["antes." + i], pedido["depois." + i], pedido["detalhe." + i]) = (lote[i].Operacao, lote[i].IdAlvo, lote[i].Antes, lote[i].Depois!, lote[i].Detalhe);
        var r = await PedirAsync(pedido, LimiteLeitura, ct, exigirOk: false);
        return new(r.Status == "ok", r.Mensagem, r.ValorLido);
    }

    public async Task<(List<Material>, List<string>)> MateriaisAsync(IReadOnlyList<string> pistas, CancellationToken ct = default)
    {
        var r = await PedirAsync(new() { ["operacao"] = "materiais", ["pistas"] = string.Join('\n', pistas) }, LimiteLeitura, ct);
        return (r.Materiais ?? [], r.Falhas ?? []);
    }

    public async Task<(List<CampoTexto>, List<string>)> TextosAsync(string procurar, IReadOnlyCollection<OndeTrocar> onde, CancellationToken ct = default)
    {
        var r = await PedirAsync(new() { ["operacao"] = "textos", ["procurar"] = procurar, ["onde"] = string.Join(',', onde) }, LimiteLeitura, ct);
        _projetoDaLeitura = r.CaminhoProjeto;
        return (r.Campos ?? [], r.Falhas ?? []);
    }

    private static List<ArquivoPadrao> Biblioteca(string? pasta, string tipo, string padrao, List<string> falhas)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(pasta) || !Directory.Exists(pasta)) { falhas.Add($"Pasta da biblioteca não encontrada ({tipo}): {pasta}"); return []; }
            return Directory.EnumerateFiles(pasta, padrao, SearchOption.AllDirectories)
                .Select(f => new ArquivoPadrao(Path.GetFileNameWithoutExtension(f), tipo, File.GetLastWriteTime(f))).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { falhas.Add($"Biblioteca não lida ({tipo}): {ex.Message}"); return []; }
    }

    // ------------------------------------------------------------ conversa com o script

    private async Task<RespostaScript> PedirAsync(Dictionary<string, string> pedido, TimeSpan limite, CancellationToken ct, bool exigirOk = true)
    {
        if (!await _umPorVez.WaitAsync(TimeSpan.FromSeconds(2), ct))
            throw Falha(Situacoes.Ocupado, "O EPLAN ainda está terminando o pedido anterior. Aguarde um pouco.");
        try
        {
            // Uma chamada abandonada continua dentro do EPLAN; mandar outra só aumentaria a fila.
            if (_presa is { IsCompleted: false }) throw Falha(Situacoes.Ocupado, "O EPLAN não respondeu ao pedido anterior. Veja se há uma janela aberta esperando resposta no EPLAN.");
            _presa = null;
            await ConectarAsync(ct);

            var trocas = Directory.CreateDirectory(Path.Combine(Pasta, "trocas")).FullName;
            var arquivo = Path.Combine(trocas, Guid.NewGuid().ToString("N") + ".pedido");
            var resposta = Path.ChangeExtension(arquivo, ".resposta");
            try
            {
                await File.WriteAllLinesAsync(arquivo, pedido.Select(p => p.Key + "=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(p.Value))), ct);
                await ChamarAsync("ExecuteAction", limite, [typeof(string)], $"GERRY_CONSULTA /PEDIDO:\"{arquivo}\"");
                if (!File.Exists(resposta))
                    throw Falha(Situacoes.ScriptNaoCarregado, "O EPLAN respondeu, mas o script da Gerry não está carregado nele. Carregue o arquivo Gerry_EPLAN.cs no EPLAN.");
                var r = JsonSerializer.Deserialize<RespostaScript>(await File.ReadAllTextAsync(resposta, ct), JsonGerry.Opcoes)!;
                if (r.Protocolo != ProtocoloEsperado) throw Falha(Situacoes.ScriptNaoCarregado, "O script carregado no EPLAN é de outra versão da Gerry. Carregue o arquivo Gerry_EPLAN.cs atual.");
                if (pidDesejado is { } pid && r.ProcessoId != pid) throw Falha(Situacoes.InstanciaDiferente, "A resposta veio de outro EPLAN aberto, não daquele em que o botão foi clicado.");
                if (r.Status == "sem_projeto") throw new EplanIndisponivelException(new(false, Situacoes.SemProjeto, "O EPLAN está aberto, mas nenhum projeto está selecionado.", r.VersaoEplan, r.ProcessoId));
                if (exigirOk && r.Status != "ok") throw Falha(Situacoes.Erro, "O EPLAN não conseguiu atender: " + r.Mensagem);
                return r;
            }
            finally
            {
                // Se a chamada ficou presa, o EPLAN ainda pode precisar do pedido.
                if (_presa is null) { File.Delete(arquivo); File.Delete(resposta); }
            }
        }
        finally { _umPorVez.Release(); }
    }

    private async Task ConectarAsync(CancellationToken ct)
    {
        if (_cliente is not null)
        {
            try { if (_pidConectado is not { } p || Vivo(p)) if (await ChamarAsync("Ping", LimiteConexao, []) is true) return; }
            catch (EplanIndisponivelException ex) when (ex.Estado.Situacao != Situacoes.Ocupado) { }
            Soltar();
        }

        var abertos = Process.GetProcessesByName("EPLAN");
        try
        {
            if (abertos.Length == 0) throw Falha(Situacoes.EplanFechado, "O EPLAN não está aberto. Abra o EPLAN e um projeto e tente de novo.");
            var alvo = pidDesejado is { } pid ? abertos.FirstOrDefault(p => p.Id == pid) : abertos.Length == 1 ? abertos[0] : null;
            if (alvo is null)
                throw pidDesejado is null
                    ? Falha(Situacoes.VariasInstancias, "Há mais de um EPLAN aberto. Clique no botão da Gerry dentro do EPLAN que você quer usar.")
                    : Falha(Situacoes.EplanFechado, "O EPLAN em que o botão foi clicado foi fechado. Clique no botão da Gerry de novo.");

            Carregar(CaminhoDe(alvo));
            var portas = await Task.Run(() => PortasDe(alvo.Id), ct);
            if (portas.Count == 0) throw SemAcessoRemoto();
            foreach (var porta in portas)
            {
                var c = Activator.CreateInstance(_dll!.GetType("Eplan.EplApi.RemoteClient.EplanRemoteClient", true)!)!;
                _cliente = c;
                try
                {
                    await ChamarAsync("Connect", LimiteConexao + LimiteConexao, [typeof(string), typeof(string), typeof(TimeSpan)], "localhost", porta.ToString(), LimiteConexao);
                    if (await ChamarAsync("Ping", LimiteConexao, []) is true) { _pidConectado = alvo.Id; return; }
                }
                catch (EplanIndisponivelException ex) when (ex.Estado.Situacao == Situacoes.Erro) { }
                Soltar();
            }
            throw SemAcessoRemoto();
        }
        finally { foreach (var p in abertos) p.Dispose(); }
    }

    private static EplanIndisponivelException SemAcessoRemoto() => Falha(Situacoes.AcessoRemotoDesligado,
        "O EPLAN está aberto, mas não aceita a conexão da Gerry. Ligue a opção de acesso remoto em Arquivo > Configurações > Estação de trabalho > Interfaces > Acesso remoto.");

    /// <summary>A lista oficial informa o processo de cada porta. Logo após abrir, ela pode vir vazia; aí vale a tabela do Windows.</summary>
    private static List<int> PortasDe(int pid)
    {
        var portas = new List<int>();
        try
        {
            var tipo = _dll!.GetType("Eplan.EplApi.RemoteClient.EplanRemoteClient", true)!;
            using var temp = (IDisposable)Activator.CreateInstance(tipo)!;
            object?[] saida = [null];
            tipo.GetMethod("GetActiveEplanServersOnLocalMachine")!.Invoke(temp, saida);
            foreach (var s in (IEnumerable?)saida[0] ?? Array.Empty<object>())
                if ((int)s.GetType().GetProperty("EplanProcessID")!.GetValue(s)! == pid)
                    portas.Add((int)s.GetType().GetProperty("ServerPort")!.GetValue(s)!);
        }
        catch (TargetInvocationException) { }
        return portas.Union(PortasTcp.Escutando(pid)).ToList();
    }

    private static string CaminhoDe(Process p)
    {
        try { return Path.GetDirectoryName(p.MainModule!.FileName)!; }
        catch (Exception ex) { throw Falha(Situacoes.Erro, "O Windows não deixou a Gerry identificar o EPLAN aberto. Abra os dois com o mesmo tipo de permissão. " + ex.Message); }
    }

    /// <summary>Carrega o Remote Client da pasta informada. Público para o teste que confirma o .NET 10.</summary>
    public static Assembly Carregar(string pastaDoExecutavel)
    {
        lock (TravaCarga)
        {
            var bin = File.Exists(Path.Combine(pastaDoExecutavel, "Eplan.EplApi.RemoteClientu.dll")) ? pastaDoExecutavel : BinDaPlataforma(pastaDoExecutavel);
            if (_dll is not null)
                return string.Equals(_bin, bin, StringComparison.OrdinalIgnoreCase) ? _dll
                    : throw Falha(Situacoes.VersaoNaoSuportada, "A Gerry já estava usando outra versão do EPLAN. Feche e abra a Gerry para trocar.");
            // As versões até 2026 usam o .NET antigo e precisariam de um processo auxiliar.
            if (!File.Exists(Path.Combine(bin, "Grpc.Net.Client.dll")))
                throw Falha(Situacoes.VersaoNaoSuportada, "Esta versão do EPLAN é anterior à 2027 e ainda não é atendida pela Gerry.");
            // O Remote Client escreve no console, e o console é o canal do MCP.
            Console.SetOut(Console.Error);
            AssemblyLoadContext.Default.Resolving += (ctx, nome) =>
            {
                var f = Path.Combine(bin, nome.Name + ".dll");
                return File.Exists(f) ? ctx.LoadFromAssemblyPath(f) : null;
            };
            _bin = bin;
            return _dll = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(bin, "Eplan.EplApi.RemoteClientu.dll"));
        }
    }

    // O Electric P8 e a Plataforma ficam em pastas vizinhas, com a mesma versão no nome.
    private static string BinDaPlataforma(string pasta)
    {
        var versao = Path.GetFileName(Path.GetDirectoryName(pasta));
        var raiz = Environment.GetEnvironmentVariable("EPLAN_PLATFORM_ROOT") ?? @"C:\Program Files\EPLAN\Platform";
        var bin = Path.Combine(raiz, versao ?? "", "Bin");
        return File.Exists(Path.Combine(bin, "Eplan.EplApi.RemoteClientu.dll")) ? bin
            : throw Falha(Situacoes.VersaoNaoSuportada, "Não encontrei os arquivos de conexão desta instalação do EPLAN.");
    }

    /// <summary>As chamadas do EPLAN não têm limite de tempo próprio: uma janela aberta lá travaria a Gerry para sempre.</summary>
    private async Task<object?> ChamarAsync(string metodo, TimeSpan limite, Type[] tipos, params object[] args)
    {
        var c = _cliente!;
        var m = c.GetType().GetMethod(metodo, tipos)!;
        var t = Task.Factory.StartNew(() => m.Invoke(c, args), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        if (await Task.WhenAny(t, Task.Delay(limite)) != t)
        {
            _presa = t;
            _ = t.ContinueWith(x => _ = x.Exception, TaskContinuationOptions.OnlyOnFaulted);
            throw Falha(Situacoes.Ocupado, "O EPLAN não respondeu a tempo. Ele pode estar ocupado ou com uma janela aberta esperando resposta. O pedido ainda pode terminar.");
        }
        try { return await t; }
        catch (TargetInvocationException ex) { throw Falha(Situacoes.Erro, "Falha na conversa com o EPLAN: " + (ex.InnerException ?? ex).Message); }
    }

    private static EplanIndisponivelException Falha(string situacao, string mensagem) => new(new(false, situacao, mensagem));

    private static bool Vivo(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; } catch (ArgumentException) { return false; }
    }

    private void Soltar()
    {
        var c = _cliente as IDisposable;
        _cliente = null; _pidConectado = null;
        if (c is not null) _ = Task.Run(() => { try { c.Dispose(); } catch { /* cliente já perdido */ } });
    }

    public void Dispose() => Soltar();
}

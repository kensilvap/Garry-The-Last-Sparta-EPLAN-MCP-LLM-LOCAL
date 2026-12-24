using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Gerry.Contratos;
using Gerry.Nucleo;

namespace Gerry.Desktop;

public partial class MainWindow : Window
{
    private readonly bool _simulado;
    private string? _arquivo; // projeto exportado (.epj), só para consulta
    private readonly IModeloLocal _modelo = OllamaCliente.Local();
    private readonly ObservableCollection<Mensagem> _conversa = [];
    private bool _soConsulta => _arquivo is not null && !_simulado;
    private int? _pid;
    private ClienteMcp _mcp;
    private Orquestrador _gerry;
    private Dictionary<string, object?> _ultimaVerificacao = [];
    private bool _ocupado, _conectado;
    private bool _emTroca; // a confirmação aberta é de uma troca em massa: vale tudo ou nada

    public MainWindow(int? pid, bool simulado, string? arquivo = null)
    {
        InitializeComponent();
        Tema.Vestir(this);
        (_pid, _simulado, _arquivo) = (pid, simulado, arquivo);
        Conversa.ItemsSource = _conversa;
        (_mcp, _gerry) = Criar();
        Loaded += async (_, _) =>
        {
            Dizer("Olá! Sou a Gerry. Pergunte, por exemplo: \"Quais dispositivos estão na página 10?\" ou \"Tem algum dispositivo sem material?\" Também troco materiais e textos: \"troque 5SL6110 por MDW-C10\".");
            await ConectarAsync();
            if (await _modelo.ConferirAsync() is { } falta) Dizer(falta + " A conversa só funciona com ele, mas os botões desta tela já podem ser usados.");
            TxPergunta.Focus();
        };
        Closed += async (_, _) => await _mcp.DisposeAsync();
    }

    private (ClienteMcp, Orquestrador) Criar()
    {
        string[] args = _simulado ? ["--simulado"] : _pid is { } p ? ["--eplan-pid", p.ToString()] : [];
        var m = new ClienteMcp(Path.Combine(AppContext.BaseDirectory, "Gerry.ServidorMcp.exe"), args) { Arquivo = _simulado ? null : _arquivo };
        return (m, new Orquestrador(_modelo, m));
    }

    /// <summary>Segundo clique no botão: traz a janela e, se o clique veio de outro EPLAN, muda para ele.</summary>
    public async Task TrazerParaFrenteAsync(int? pid)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show(); Activate(); Topmost = true; Topmost = false;
        if (_simulado || pid is null || pid == _pid) return;
        if (_ocupado) { Dizer("Terminando o pedido anterior. Depois, clique no botão do EPLAN de novo para trocar de EPLAN."); return; }
        (_pid, _arquivo) = (pid, null);
        FecharConfirmacao(); Mostrar(null, "");
        var antigo = _mcp;
        (_mcp, _gerry) = Criar();
        await antigo.DisposeAsync();
        _ = ConectarAsync();
    }

    private Task ConectarAsync() => TrabalharAsync("Conectando ao EPLAN…", async () =>
    {
        var r = await _gerry.ExecutarAsync(Ferramentas.Conectar);
        MostrarEstado(r.Estado ?? new(false, Situacoes.Erro, r.Texto));
        if (r.Status != StatusResposta.Ok) Dizer(r.Texto);
    });

    private void MostrarEstado(EstadoConexao e)
    {
        _conectado = e.Conectado;
        TxProjeto.Text = e.Conectado ? e.Projeto : "EPLAN indisponível";
        TxProjeto.ToolTip = e.CaminhoProjeto;
        TxVersao.Text = !e.Conectado ? e.Mensagem : e.Simulado ? "Dados simulados, sem o EPLAN" : _arquivo is not null ? "Arquivo exportado, só para consulta" : $"Conectado ao EPLAN {e.VersaoEplan}";
        TxVersao.ToolTip = TxVersao.Text + (e.ProcessoId is { } p ? $" (janela nº {p})" : "");
        TxVazioTitulo.Text = "EPLAN indisponível";
        TxVazio.Text = e.Conectado ? "Faça uma pergunta ou clique em Verificar projeto." : e.Mensagem;
        TxVazioTitulo.Visibility = BtReconectar.Visibility = e.Conectado ? Visibility.Collapsed : Visibility.Visible;
        if (!e.Conectado) Mostrar(null, "");
    }

    private void Tratar(RespostaGerry r)
    {
        var opcoes = r.Opcoes?.Take(20).Select(p => new OpcaoPagina(p.Descricao.Length > 0 ? $"{p.Nome}: {p.Descricao}" : p.Nome, p.Nome, r.Ferramenta!, r.Argumentos)).ToList();
        if (r.Troca is { Escolhas: { } escolhas, CampoDaEscolha: { } campo })
            opcoes = escolhas.Select(m => new OpcaoPagina(m.Descricao.Length > 0 ? $"{m.Codigo}: {m.Descricao}" : m.Codigo, m.Codigo, r.Ferramenta!, new(r.Argumentos), campo)).ToList();
        Dizer(r.Texto, opcoes);
        if (r.Estado is not null) MostrarEstado(r.Estado);
        else if (r.Status == StatusResposta.Indisponivel && r.Ferramenta is not null) MostrarEstado(new(false, Situacoes.Erro, r.Texto));
        if (r.Troca is { Itens.Count: > 0 } troca) { AbrirConfirmacao(troca.Itens.Select(i => new LinhaProposta(i)).ToList(), r.Texto[..(r.Texto.IndexOf(". ", StringComparison.Ordinal) + 1)] + string.Concat(troca.Avisos.Select(a => "\n" + a)), true); return; }
        if (r.Troca is not null) return; // esperando a escolha do material: a tabela atual continua
        if (r.Ferramenta == Ferramentas.Verificar) _ultimaVerificacao = r.Argumentos;
        if (r.Paginas is { } pg) { GrPaginas.ItemsSource = pg; Mostrar(GrPaginas, r.Texto); }
        else if (r.Dispositivos is { } d) { GrDispositivos.ItemsSource = d; Mostrar(GrDispositivos, r.Texto); }
        else if (r.Verificacao is { } v)
        {
            var linhas = v.Problemas.Select(p => new LinhaProblema(p)).ToList();
            foreach (var l in linhas) l.PropertyChanged += (_, _) => ContarMarcados(linhas);
            GrProblemas.ItemsSource = linhas; ContarMarcados(linhas);
            Mostrar(v.Problemas.Count > 0 ? GrProblemas : null, r.Texto);
            if (v.Falhas.Count > 0) Dizer("Partes que não consegui conferir por completo:\n" + string.Join('\n', v.Falhas.Take(5)));
        }
        // Resultado antigo com pergunta nova confunde: sem dados novos de uma consulta, a tabela é limpa.
        else if (r.Ferramenta is not null and not (Ferramentas.Conectar or Ferramentas.ProjetoAtivo)) Mostrar(null, "");
    }

    private void ContarMarcados(List<LinhaProblema> linhas)
    {
        var n = linhas.Count(l => l.Marcado);
        TxMarcados.Text = (n switch { 0 => "Marque o que quer corrigir.", 1 => "1 item marcado.", _ => n + " itens marcados." }) + " Nada muda antes da sua confirmação.";
    }

    private void Mostrar(DataGrid? grade, string titulo)
    {
        foreach (var g in new[] { GrPaginas, GrDispositivos, GrProblemas }) g.Visibility = g == grade ? Visibility.Visible : Visibility.Collapsed;
        Vazio.Visibility = grade is null ? Visibility.Visible : Visibility.Collapsed;
        Barra.Visibility = grade == GrProblemas ? Visibility.Visible : Visibility.Collapsed;
        // O detalhe completo fica na conversa; aqui vai só a primeira frase.
        TxTitulo.Text = titulo.IndexOf(". ", StringComparison.Ordinal) is > 0 and var fim ? titulo[..(fim + 1)] : titulo;
    }

    private void Dizer(string texto, IReadOnlyList<OpcaoPagina>? opcoes = null, bool pessoa = false)
    {
        _conversa.Add(new(texto, pessoa, opcoes));
        Dispatcher.BeginInvoke(Rolagem.ScrollToEnd, System.Windows.Threading.DispatcherPriority.Background);
    }

    private async Task TrabalharAsync(string aviso, Func<Task> acao)
    {
        if (_ocupado) return;
        _ocupado = true; Travar(false); TxAguarde.Text = aviso; TxAguarde.Visibility = Visibility.Visible;
        try { await acao(); }
        catch (Exception ex) { Dizer("Algo deu errado: " + ex.Message); }
        finally { _ocupado = false; Travar(true); TxAguarde.Visibility = Visibility.Collapsed; }
    }

    private void Travar(bool livre)
    {
        foreach (var b in new[] { BtVerificar, BtPaginas, BtConectar, BtEnviar, BtCorrigir, BtExplicar, BtConfirmar, BtCancelar, BtReconectar }) b.IsEnabled = livre;
        BtConfirmar.IsEnabled = livre && !_soConsulta;
        BtVerificar.IsEnabled = BtPaginas.IsEnabled = livre && _conectado;
        Conversa.IsEnabled = livre; GrProblemas.IsEnabled = livre;
    }

    private async void Enviar_Click(object s, RoutedEventArgs e)
    {
        var p = TxPergunta.Text.Trim();
        if (p.Length == 0 || _ocupado) return;
        TxPergunta.Clear(); Dizer(p, pessoa: true);
        await TrabalharAsync("Pensando…", async () => Tratar(await _gerry.PerguntarAsync(p)));
        if (Confirmacao.IsVisible) BtCancelar.Focus(); else TxPergunta.Focus();
    }

    private void Pergunta_KeyDown(object s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true; Enviar_Click(s, e);
    }

    private async void Verificar_Click(object s, RoutedEventArgs e) => await TrabalharAsync("Procurando problemas no projeto…", async () => Tratar(await _gerry.ExecutarAsync(Ferramentas.Verificar)));
    private async void Paginas_Click(object s, RoutedEventArgs e) => await TrabalharAsync("Lendo as páginas…", async () => Tratar(await _gerry.ExecutarAsync(Ferramentas.ListarPaginas)));
    private async void Conectar_Click(object s, RoutedEventArgs e) => await ConectarAsync();

    private async void Opcao_Click(object s, RoutedEventArgs e)
    {
        var o = (OpcaoPagina)((FrameworkElement)s).DataContext;
        Dizer(o.Nome, pessoa: true);
        await TrabalharAsync("Consultando…", async () => Tratar(await _gerry.ExecutarAsync(o.Ferramenta, new(o.Argumentos) { [o.Campo] = o.Nome })));
    }

    private async void Explicar_Click(object s, RoutedEventArgs e)
    {
        if (GrProblemas.SelectedItem is not LinhaProblema l) { Dizer("Clique na linha de um problema e depois em Explicar."); return; }
        await TrabalharAsync("Preparando a explicação…", async () => Dizer(await _gerry.ExplicarAsync(l.Problema)));
    }

    private async void Corrigir_Click(object s, RoutedEventArgs e)
    {
        var marcados = (GrProblemas.ItemsSource as List<LinhaProblema> ?? []).Where(l => l.Marcado).ToList();
        if (marcados.Count == 0) { Dizer("Marque na lista pelo menos um problema para corrigir."); return; }
        await TrabalharAsync("Preparando…", async () =>
        {
            var prontas = new List<LinhaProposta>(); var recusas = new StringBuilder(); var modelosJaIncluidos = false;
            foreach (var l in marcados)
            {
                // Atualizar modelos vale para o projeto inteiro: uma vez basta, mesmo com várias páginas marcadas.
                if (l.Problema.Correcao!.Operacao == Operacoes.AtualizarFormularios) { if (modelosJaIncluidos) continue; modelosJaIncluidos = true; }
                var r = await _gerry.PrepararAsync(l.Problema.Id, l.NovoValor);
                if (r.Dados is { } p) prontas.Add(new(p)); else recusas.AppendLine($"{l.Problema.Alvo}: {r.Mensagem}");
            }
            if (recusas.Length > 0) Dizer(recusas.ToString().TrimEnd());
            if (prontas.Count == 0) return;
            AbrirConfirmacao(prontas, "", false);
        });
        if (Confirmacao.IsVisible) BtCancelar.Focus();
    }

    private void AbrirConfirmacao(List<LinhaProposta> linhas, string avisos, bool troca)
    {
        _emTroca = troca;
        Propostas.ItemsSource = linhas; Rolar.ScrollToTop();
        TxAlvoCorrecao.Text = $"{TxProjeto.Text}. {TxVersao.Text}. Desmarque o que não quiser alterar." + (_soConsulta ? " Aqui dá para conferir, mas não para alterar: isso só com o projeto aberto no EPLAN." : "");
        TxAvisos.Text = avisos; TxAvisos.Visibility = avisos.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CbTodos.IsChecked = true; CbTodos.Visibility = linhas.Count > 1 ? Visibility.Visible : Visibility.Collapsed; TxTodos.Text = $"Marcar todos ({linhas.Count})"; System.Windows.Automation.AutomationProperties.SetName(CbTodos, TxTodos.Text);
        BtConfirmar.Content = troca ? "Confirmar troca" : "Confirmar e corrigir";
        Confirmacao.Visibility = Visibility.Visible;
    }

    private void Todos_Click(object s, RoutedEventArgs e) { foreach (var l in (List<LinhaProposta>)Propostas.ItemsSource) l.Marcado = CbTodos.IsChecked == true; }

    private void Cancelar_Click(object s, RoutedEventArgs e) { FecharConfirmacao(); Dizer("Cancelado. Nada foi alterado."); }
    private void FecharConfirmacao() { Confirmacao.Visibility = Visibility.Collapsed; Propostas.ItemsSource = null; }

    private async void Confirmar_Click(object s, RoutedEventArgs e)
    {
        var escolhidas = ((List<LinhaProposta>)Propostas.ItemsSource).Where(p => p.Marcado).ToList();
        if (escolhidas.Count == 0) return;
        if (_emTroca)
        {
            await TrabalharAsync("Trocando…", async () => { FecharConfirmacao(); Dizer((await _gerry.AplicarTrocaAsync(escolhidas.Select(p => p.Proposta.Codigo))).Mensagem); Mostrar(null, ""); });
            return;
        }
        await TrabalharAsync("Corrigindo…", async () =>
        {
            FecharConfirmacao();
            var certas = 0; var falhas = new StringBuilder();
            foreach (var p in escolhidas)
            {
                var r = await _gerry.AplicarAsync(p.Proposta.Codigo);
                if (r.Dados is { Aplicada: true }) certas++; else falhas.AppendLine($"{p.Proposta.Alvo}: {r.Mensagem}");
            }
            Dizer((certas == 1 ? "1 correção aplicada." : $"{certas} correções aplicadas.") + (falhas.Length > 0 ? "\nNão foram aplicadas:\n" + falhas.ToString().TrimEnd() : ""));
            Tratar(await _gerry.ExecutarAsync(Ferramentas.Verificar, new(_ultimaVerificacao)));
        });
    }
}

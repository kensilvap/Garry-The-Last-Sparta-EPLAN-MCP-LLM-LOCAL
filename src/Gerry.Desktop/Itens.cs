using System.ComponentModel;
using System.Runtime.CompilerServices;
using Gerry.Contratos;

namespace Gerry.Desktop;

public sealed record Mensagem(string Texto, bool DaPessoa, IReadOnlyList<OpcaoPagina>? Opcoes = null);
public sealed record OpcaoPagina(string Rotulo, string Nome, string Ferramenta, Dictionary<string, object?> Argumentos, string Campo = "pagina");

public sealed class LinhaProblema(Problema p) : INotifyPropertyChanged
{
    private bool _marcado; private string _novo = p.Correcao?.Depois ?? "";
    public Problema Problema { get; } = p;
    public bool Corrigivel => Problema.Correcao is not null;
    public bool Editavel => Problema.Correcao is { Operacao: not (Operacoes.RemoverObjeto or Operacoes.AtualizarFormularios) };
    public string TipoTexto => Nome(Problema.Tipo);
    public string GravidadeTexto => Problema.Gravidade switch { Gravidade.Alta => "Alta", Gravidade.Media => "Média", _ => "Baixa" };
    public string PaginaTexto => Problema.Pagina.Length == 0 ? "—" : Problema.Pagina;
    public bool Marcado { get => _marcado; set { _marcado = value; Mudou(); } }
    public string NovoValor { get => _novo; set { _novo = value; Mudou(); if (value.Trim().Length > 0) Marcado = true; } }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Mudou([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new(n));

    public static string Nome(TipoProblema t) => t switch
    {
        TipoProblema.IdentificacaoRepetida => "Nome repetido", TipoProblema.SemPeca => "Sem material", TipoProblema.SemDescricao => "Sem descrição",
        TipoProblema.AvisoEplan => "Aviso do EPLAN", TipoProblema.FormularioDesatualizado => "Modelo desatualizado", TipoProblema.LinhaOuTextoPerdido => "Linha ou texto perdido",
        TipoProblema.ObjetoPerdido => "Objeto perdido", _ => "Fora do padrão",
    };
}

public sealed class LinhaProposta(Proposta p) : INotifyPropertyChanged
{
    private bool _marcado = true;
    public event PropertyChangedEventHandler? PropertyChanged;
    public Proposta Proposta { get; } = p;
    public bool Marcado { get => _marcado; set { _marcado = value; PropertyChanged?.Invoke(this, new(nameof(Marcado))); } }
    public string Titulo => $"{Proposta.Acao}: {Proposta.Alvo}" + (Proposta.Pagina.Length > 0 ? $"  (página {Proposta.Pagina})" : "");
    public bool TemObservacao => Proposta.Observacao.Length > 0;
}

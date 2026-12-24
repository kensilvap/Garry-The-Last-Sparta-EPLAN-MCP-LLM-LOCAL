using System.ComponentModel;
using System.Text.Json;
using Gerry.Contratos;
using Gerry.Eplan;
using ModelContextProtocol.Server;

namespace Gerry.ServidorMcp;

/// <summary>O que o servidor publica. Cada resposta é um JSON de Resposta&lt;T&gt;.</summary>
[McpServerToolType]
public sealed class FerramentasEplan(ServicoGerry servico)
{
    private static string Json<T>(Resposta<T> r) => JsonSerializer.Serialize(r, JsonGerry.Opcoes);

    [McpServerTool(Name = Ferramentas.Conectar, Title = "Conectar ao EPLAN", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Conecta ao EPLAN aberto e informa se a conexão funciona.")]
    public async Task<string> Conectar(CancellationToken ct) => Json(await servico.EstadoAsync(ct));

    [McpServerTool(Name = Ferramentas.ProjetoAtivo, Title = "Projeto ativo", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Informa qual projeto está ativo no EPLAN e a versão do EPLAN.")]
    public async Task<string> ProjetoAtivo(CancellationToken ct) => Json(await servico.EstadoAsync(ct));

    [McpServerTool(Name = Ferramentas.ListarPaginas, Title = "Listar páginas", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lista as páginas do projeto ativo, com nome, descrição e tipo.")]
    public async Task<string> ListarPaginas([Description("Palavra para filtrar as páginas. Omita para listar todas.")] string? filtro = null, CancellationToken ct = default) =>
        Json(await servico.PaginasAsync(filtro, ct));

    [McpServerTool(Name = Ferramentas.DispositivosPagina, Title = "Dispositivos de uma página", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lista os dispositivos (componentes) que estão em uma página.")]
    public async Task<string> Dispositivos([Description("Número ou nome da página, exatamente como a pessoa escreveu. Exemplo: 10")] string pagina, CancellationToken ct = default) =>
        Json(await servico.DispositivosAsync(pagina, ct));

    [McpServerTool(Name = Ferramentas.Verificar, Title = "Verificar problemas", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Procura problemas no projeto ou em uma página e sugere correções. Não altera nada.")]
    public async Task<string> Verificar(
        [Description("Tipos de problema a procurar. Omita para procurar todos.")] TipoProblema[]? tipos = null,
        [Description("Número ou nome da página. Omita para o projeto inteiro.")] string? pagina = null, CancellationToken ct = default) =>
        Json(await servico.VerificarAsync(tipos, pagina, ct));

    [McpServerTool(Name = Ferramentas.PrepararCorrecao, Title = "Preparar correção", ReadOnly = true, OpenWorld = false)]
    [Description("Mostra o antes e o depois de uma correção, sem alterar o projeto.")]
    public string Preparar([Description("Código do problema na última verificação, como P3.")] string problemaId,
        [Description("Novo valor, quando a pessoa informou um.")] string? novoValor = null) => Json(servico.Preparar(problemaId, novoValor));

    [McpServerTool(Name = Ferramentas.AplicarCorrecao, Title = "Aplicar correção confirmada", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("ALTERA O PROJETO. Só pode ser chamada depois que a pessoa viu o antes e o depois e confirmou.")]
    public async Task<string> Aplicar([Description("Código da correção preparada.")] string codigo, CancellationToken ct = default) => Json(await servico.AplicarAsync(codigo, ct));

    [McpServerTool(Name = Ferramentas.TrocarMaterial, Title = "Preparar troca de material", ReadOnly = true, OpenWorld = false)]
    [Description("Prepara a troca de um material (disjuntor, contator, relé, peça, código) por outro em todos os dispositivos. A pessoa confirma depois na tela.")]
    public async Task<string> TrocarMaterial([Description("Material atual, como a pessoa escreveu. Exemplo: 5sl6 110")] string de,
        [Description("Material novo, como a pessoa escreveu. Exemplo: mdw 110")] string para, CancellationToken ct = default) => Json(await servico.TrocarMaterialAsync(de, para, ct));

    [McpServerTool(Name = Ferramentas.TrocarTexto, Title = "Preparar troca de texto", ReadOnly = true, OpenWorld = false)]
    [Description("Prepara a troca de um texto, número de documento ou nome por outro nas propriedades do projeto, páginas, descrições e textos do desenho. A pessoa confirma depois na tela.")]
    public async Task<string> TrocarTexto([Description("Texto atual, exatamente como a pessoa escreveu.")] string de, [Description("Texto novo, exatamente como a pessoa escreveu.")] string para,
        [Description("Onde trocar. Omita para o projeto inteiro.")] OndeTrocar[]? onde = null, CancellationToken ct = default) => Json(await servico.TrocarTextoAsync(de, para, onde, ct));

    [McpServerTool(Name = Ferramentas.AplicarTroca, Title = "Aplicar troca confirmada", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
    [Description("ALTERA O PROJETO. Só pode ser chamada depois que a pessoa viu a lista de antes e depois e confirmou.")]
    public async Task<string> AplicarTroca([Description("Códigos dos itens confirmados.")] string[] codigos, CancellationToken ct = default) => Json(await servico.AplicarTrocaAsync(codigos, ct));
}

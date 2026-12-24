using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gerry.Contratos;

/// <summary>Formato único de JSON entre o script do EPLAN, o servidor MCP e a janela.</summary>
public static class JsonGerry
{
    public static readonly JsonSerializerOptions Opcoes = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };
}

public static class Situacoes
{
    public const string Conectado = "conectado";
    public const string EplanFechado = "eplan_fechado";
    public const string AcessoRemotoDesligado = "acesso_remoto_desligado";
    public const string VariasInstancias = "varias_instancias";
    public const string InstanciaDiferente = "instancia_diferente";
    public const string ScriptNaoCarregado = "script_nao_carregado";
    public const string SemProjeto = "sem_projeto";
    public const string Ocupado = "ocupado";
    public const string VersaoNaoSuportada = "versao_nao_suportada";
    public const string Erro = "erro";
}

public sealed record EstadoConexao(
    bool Conectado, string Situacao, string Mensagem,
    string? VersaoEplan = null, int? ProcessoId = null,
    string? Projeto = null, string? CaminhoProjeto = null, bool Simulado = false);

public sealed record Pagina(
    string Id, string Nome, string Numero, string Descricao, string Tipo, int TipoNumero,
    string Formulario = "", string Quadro = "", DateTime? AlteradaEm = null,
    double? Largura = null, double? Altura = null);

public sealed record Dispositivo(
    string Id, string Identificacao, string Descricao, string Peca, string Pagina,
    bool Principal, bool Colocado, bool PodeTerPeca, string Categoria = "", string Simbolo = "",
    double? X = null, double? Y = null);

/// <summary>Linha, texto ou outro desenho que não é dispositivo.</summary>
public sealed record ObjetoGrafico(
    string Id, string Tipo, string Pagina, double X1, double Y1, double X2, double Y2,
    string Texto = "", double? AlturaTexto = null, string Camada = "");

public sealed record AvisoEplan(int Numero, string Texto, string Gravidade, string Pagina = "", string Objeto = "", bool Resolvido = false);

/// <summary>Arquivo de formulário ou quadro da biblioteca da empresa.</summary>
public sealed record ArquivoPadrao(string Nome, string Tipo, DateTime AlteradoEm);

public sealed record ProjetoLido
{
    public string Projeto { get; init; } = "";
    public List<Pagina> Paginas { get; init; } = [];
    public List<Dispositivo> Dispositivos { get; init; } = [];
    public List<ObjetoGrafico> Objetos { get; init; } = [];
    public List<AvisoEplan> Avisos { get; init; } = [];
    public List<ArquivoPadrao> ArquivosPadrao { get; init; } = [];
    /// <summary>Partes que o EPLAN não conseguiu entregar; nunca somem em silêncio.</summary>
    public List<string> Falhas { get; init; } = [];
}

[Flags]
public enum Leitura { Paginas = 1, Dispositivos = 2, Objetos = 4, Avisos = 8, Formularios = 16, Tudo = 31 }

public enum TipoProblema
{
    IdentificacaoRepetida, SemPeca, SemDescricao, AvisoEplan,
    FormularioDesatualizado, LinhaOuTextoPerdido, ObjetoPerdido, ForaDoPadrao,
}

public enum Gravidade { Alta, Media, Baixa }

public static class Operacoes
{
    public const string DefinirDescricao = "definir_descricao";
    public const string AdicionarPeca = "adicionar_peca";
    public const string Renomear = "renomear";
    public const string RemoverObjeto = "remover_objeto";
    public const string DescricaoPagina = "descricao_pagina";
    public const string DefinirQuadro = "definir_quadro";
    public const string AlturaTexto = "altura_texto";
    public const string AtualizarFormularios = "atualizar_formularios";
    public const string TrocarPeca = "trocar_peca";
    public const string TrocarTexto = "trocar_texto";
}

/// <param name="Depois">Valor sugerido; nulo quando a pessoa precisa informar.</param>
/// <param name="Detalhe">Troca de material: novo, variante e antigos, um por linha. Troca de texto: qual propriedade.</param>
public sealed record Correcao(string Operacao, string IdAlvo, string Antes, string? Depois, bool PrecisaValor, string Observacao = "", string Detalhe = "");

public sealed record Problema(
    string Id, TipoProblema Tipo, Gravidade Gravidade, string Pagina, string Alvo,
    string Descricao, string Sugestao, Correcao? Correcao = null);

public sealed record Verificacao(string Projeto, List<Problema> Problemas, int Total, List<string> Falhas);

/// <summary>Correção pronta, ainda NÃO aplicada. O código só vale uma vez.</summary>
public sealed record Proposta(string Codigo, string ProblemaId, string Alvo, string Pagina, string Acao, string Antes, string Depois, string Observacao);

/// <summary>Material da base do EPLAN.</summary>
public sealed record Material(string Codigo, string Variante = "1", string Descricao = "", string Fabricante = "", string Tipo = "", string Pedido = "");

public enum OndeTrocar { PropriedadesProjeto, Paginas, Dispositivos, TextosDesenho }

/// <summary>Um lugar do projeto que contém o texto procurado. Valor vem como o EPLAN guarda, com todos os idiomas.</summary>
public sealed record CampoTexto(string IdAlvo, OndeTrocar Onde, string Alvo, string Pagina, string Propriedade, string Nome, string Valor, bool Protegido = false);

/// <summary>Troca em massa pronta para a pessoa conferir. Nada foi alterado ainda.</summary>
/// <param name="CampoDaEscolha">"de" ou "para" quando a pessoa precisa escolher um dos materiais.</param>
public sealed record Troca(string De, string Para, List<Proposta> Itens, List<string> Avisos, List<Material>? Escolhas = null, string? CampoDaEscolha = null);

public sealed record ResultadoCorrecao(bool Aplicada, string Mensagem, string? ValorLido = null);

public static class StatusResposta
{
    public const string Ok = "ok";
    public const string PaginaAmbigua = "pagina_ambigua";
    public const string MaterialAmbiguo = "material_ambiguo";
    public const string NaoEncontrada = "nao_encontrada";
    public const string Indisponivel = "indisponivel";
    public const string Recusada = "recusada";
    public const string Erro = "erro";
}

public sealed record Resposta<T>(string Status, string Mensagem, T? Dados = default, List<Pagina>? Opcoes = null);

public static class Ferramentas
{
    public const string Conectar = "conectar_eplan";
    public const string ProjetoAtivo = "projeto_ativo";
    public const string ListarPaginas = "listar_paginas";
    public const string DispositivosPagina = "consultar_dispositivos_pagina";
    public const string Verificar = "verificar_projeto";
    public const string PrepararCorrecao = "preparar_correcao";
    public const string AplicarCorrecao = "aplicar_correcao";
    public const string TrocarMaterial = "trocar_material";
    public const string TrocarTexto = "trocar_texto";
    public const string AplicarTroca = "aplicar_troca";
}

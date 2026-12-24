using System.Text.RegularExpressions;

namespace Gerry.Nucleo;

/// <summary>
/// O que dizer quando o modelo não consultou o EPLAN. O texto livre dele nunca aparece como fato do projeto:
/// numa conversa em sequência ele chegou a inventar os dispositivos de uma página.
/// </summary>
public static class RespostaSemConsulta
{
    public const string Ajuda = "Posso listar as páginas, mostrar os dispositivos de uma página, procurar problemas e trocar materiais ou textos. Por exemplo: \"Quais dispositivos estão na página 10?\" ou \"Tem algum dispositivo sem material?\"";
    public const string NaoConsultei = "Não consultei o projeto, então não vou arriscar uma resposta. " + Ajuda;
    public const string NaoAltero = "Isso eu ainda não faço. Posso trocar materiais e textos em todo o projeto e corrigir problemas da tabela, sempre depois da sua confirmação.";
    public const string Aviso = "\n\n(Explicação geral da inteligência local; não veio do seu projeto.)";

    private const RegexOptions Op = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Resposta pronta para cumprimento, ajuda ou ordem de alterar. Nulo quando não é nenhum desses.</summary>
    public static string? Pronta(string p)
    {
        if (Regex.IsMatch(p, @"^\W*(muito\s+)?(obrigad[oa]|valeu|agradeço)\b[^?\d]{0,30}$", Op)) return "De nada!";
        if (Regex.IsMatch(p, @"^\W*(oi|ol[áa]|bom dia|boa tarde|boa noite)\b[\s,!.]*(gerry)?[\s,!.]*(tudo (bem|bom)|como vai)?\W*$", Op)) return "Olá! " + Ajuda;
        if (Regex.IsMatch(p, @"\b(o que|no que|como)\s+(é que\s+)?(você|vc|voce)\s+(sabe|faz|consegue|pode)\b|^\W*ajuda\W*$", Op)) return Ajuda;
        if (Regex.IsMatch(p, @"^\W*(gerry\W+)?(por favor\W+)?(apag|exclu|delet|remov|cri[ae]|adicion|insir|inser|desenh[ae]|mov[ae]|copi)", Op)) return NaoAltero;
        return null;
    }

    /// <summary>Só dúvida de conceito ("o que é", "para que serve"), sem número e sem apontar para o projeto aberto.</summary>
    public static bool DuvidaGeral(string p) =>
        Regex.IsMatch(p, @"^\W*(gerry\W+)?(o que (é|são|significa|quer dizer)|para que serve|pra que serve|como funciona|qual a diferença)\b", Op)
        && !Regex.IsMatch(p, @"\d|\b(p[áa]g\w*|folhas?|projeto|aqui|aberto|meus?|minhas?|n?est[ea]s?|n?ess[ea]s?|d[ea]st[ea]s?)\b", Op);
}

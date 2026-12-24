using Gerry.Contratos;
using Gerry.Eplan;

/// <summary>Roda todas as regras em um projeto exportado. Uso: Gerry.AvaliacaoModelo --analisar projeto.epj</summary>
internal static class Analise
{
    public static async Task Rodar(string arquivo)
    {
        using var g = new EplanArquivo(arquivo);
        var p = await g.LerAsync(Leitura.Tudo);
        Console.WriteLine($"{p.Projeto}: {p.Paginas.Count} páginas, {p.Dispositivos.Count} dispositivos ({p.Dispositivos.Count(d => d.Principal)} principais), {p.Objetos.Count} linhas e textos");
        var l = new Diagnostico(Padroes.Carregar()).Verificar(p, Enum.GetValues<TipoProblema>());
        foreach (var t in l.GroupBy(x => x.Tipo))
        {
            Console.WriteLine($"\n== {t.Key}: {t.Count()}");
            foreach (var x in t.Take(14)) Console.WriteLine($"  [{x.Gravidade}] {x.Pagina} {x.Alvo} | {x.Descricao} | {x.Sugestao}");
        }
    }
}

// Prova honesta: a Gerry recria páginas que já existem usando OUTRA página como exemplo, e o resultado é comparado peça por peça.
// Uso: Gerry.ProvaPaginas <pasta com .epj> [detalhes]. Só lê os projetos.
using System.Collections.Concurrent; using System.Text; using System.Text.RegularExpressions; using Gerry.Paginas;
Console.OutputEncoding = Encoding.UTF8;
var pasta = args[0]; var detalhes = args.Contains("detalhes");
var arquivos = Directory.GetFiles(pasta, "*.epj", SearchOption.AllDirectories); var todas = new ConcurrentBag<Modelo>();
Parallel.ForEach(arquivos, new ParallelOptions { MaxDegreeOfParallelism = 4 }, a => { foreach (var m in LeitorDeProjeto.Ler(a)) todas.Add(m); });
Console.WriteLine($"{arquivos.Length} projetos, {todas.Count} páginas de esquema");
var lidas = todas.Where(m => Regex.IsMatch(m.Titulo, "Distribui", RegexOptions.IgnoreCase)).Select(m => (m, c: PaginaEmColunas.Ler(m.Pagina))).Where(x => x.c is not null).OrderBy(x => x.m.Id).ToList();
double soma = 0; var n = 0; var perfeitas = 0;
foreach (var (m, c) in lidas)
{
    var tipos = string.Join("", c!.Colunas.Select(k => k.Tipo.ToString()[0]));
    var outras = lidas.Where(x => x.m.Id != m.Id && x.m.Familia == m.Familia && x.m.Quadro == m.Quadro && (x.m.Titulo.Contains("24") == m.Titulo.Contains("24"))).OrderByDescending(x => Math.Abs(x.c!.Passo - c.Passo) < 0.5).ThenByDescending(x => x.c!.Continua == c.Continua)
        .ThenByDescending(x => x.c!.Colunas.Select(k => k.Tipo).Distinct().Count(t => c.Colunas.Any(k => k.Tipo == t))).ThenByDescending(x => Math.Abs(x.c!.Colunas[0].X - c.Colunas[0].X) < 0.5).Select(x => x.m).ToList();
    if (outras.Count == 0) { Console.WriteLine($"{m.Id} {m.Titulo} [{tipos}]: sem outra página da família para servir de exemplo"); continue; }
    try
    {
        var pedidas = c.Colunas.Select(k => new ColunaPedida(k.Tipo, k.Titulos.Select(Pxf.Conteudo).ToArray(), Pxf.Nome(k.Disjuntor), k.SaidaComNome is { } s ? Pxf.Nome(s) : null, Pxf.Material(k.Disjuntor), Pxf.A(k.Disjuntor.Element("P11"), "P20027"), k.Tomadas)).ToList();
        var borne = c.Colunas.Where(k => k.Tipo == TipoColuna.Reserva).SelectMany(k => k.Bornes).Select(b => int.TryParse(Pxf.A(b.Element("P11"), "P20030"), out var v) ? v : 1).DefaultIfEmpty(1).First();
        var feita = new MontadorDeDistribuicao(outras[0], outras).Montar(pedidas, c.Continua, borne);
        var r = Comparador.Comparar(feita.Pagina, m.Pagina); soma += r.Semelhanca; n++; if (r.Semelhanca == 1) perfeitas++;
        Console.WriteLine($"{m.Id} {m.Titulo} [{tipos}] com {outras[0].Id}: {r.Semelhanca:P1} ({r.Iguais} iguais, faltam {r.Faltam.Count}, sobram {r.Sobram.Count})");
        if (detalhes) foreach (var x in r.Faltam.Take(7).Select(f => "   - " + f).Concat(r.Sobram.Take(7).Select(f => "   + " + f))) Console.WriteLine(x);
    }
    catch (Exception ex) when (ex is ModeloInsuficienteException or NotSupportedException) { Console.WriteLine($"{m.Id} {m.Titulo} [{tipos}]: NÃO FEZ: {ex.Message}"); }
}
Console.WriteLine($"MÉDIA {soma / Math.Max(1, n):P1} em {n} páginas; {perfeitas} idênticas");

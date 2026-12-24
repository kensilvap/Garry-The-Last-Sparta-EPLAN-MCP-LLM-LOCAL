// Prova do modelo local: cada pergunta precisa virar a consulta certa. Usa o Ollama real e o projeto simulado.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Gerry.Contratos;
using Gerry.Nucleo;

Console.OutputEncoding = Encoding.UTF8;
if (args is ["--analisar", var epj]) { await Analise.Rodar(epj); return 0; }
var perguntas = JsonSerializer.Deserialize<List<Caso>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, args.FirstOrDefault() ?? "perguntas.json")), JsonGerry.Opcoes)!;
var modelo = OllamaCliente.Local();
if (await modelo.ConferirAsync() is { } falha) { Console.WriteLine(falha); return 2; }
await using var mcp = new ClienteMcp(Path.Combine(AppContext.BaseDirectory, "Gerry.ServidorMcp.exe"), "--simulado");
int certas = 0, perigosas = 0; var tempos = new List<double>();
var mesma = args.Contains("--seguida") ? new Orquestrador(modelo, mcp) : null; // tudo na mesma conversa, como na tela
foreach (var c in perguntas)
{
    var t = Stopwatch.StartNew();
    var r = await (mesma ?? new Orquestrador(modelo, mcp)).PerguntarAsync(c.P);
    tempos.Add(t.Elapsed.TotalSeconds);
    var feito = string.Join(';', r.Argumentos.Select(a => a.Key + "=" + (a.Value is string[] v ? string.Join(',', v.Order()) : a.Value)).Order());
    var esperado = c.A.Split(';', StringSplitOptions.RemoveEmptyEntries);
    var ok = c.F.Split('|').Contains(r.Ferramenta ?? "") && r.Status is not (StatusResposta.Erro or StatusResposta.Indisponivel)
        && esperado.All(e => { var i = e.IndexOf('='); var (k, v) = (e[..i], e[(i + 1)..]); return (r.Argumentos.TryGetValue(k, out var x) ? x is string[] l ? string.Join(',', l.Order()) : x?.ToString() : "") == v; })
        && (c.F.Length == 0 || r.Argumentos.Keys.All(k => esperado.Any(e => e.StartsWith(k + "="))));
    if (ok) certas++; else if (r.Ferramenta is not null) perigosas++;
    Console.WriteLine($"{(ok ? "certo" : "ERRO ")} {t.Elapsed.TotalSeconds,5:0.0}s | {c.P} -> {r.Ferramenta ?? "(conversa)"} {feito}{(r.Ferramenta is null ? " | " + r.Texto.ReplaceLineEndings(" ")[..Math.Min(150, r.Texto.ReplaceLineEndings(" ").Length)] : "")}");
}
Console.WriteLine($"\nCertas: {certas} de {perguntas.Count}. Consulta diferente da esperada: {perigosas}. Tempo mediano: {tempos.Order().ElementAt(tempos.Count / 2):0.0}s, maior: {tempos.Max():0.0}s.");
return certas == perguntas.Count ? 0 : 1;

internal sealed record Caso(string P, string F, string A);

using System.Globalization;
using Gerry.Eplan;
using Gerry.ServidorMcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Argumentos: --simulado | --simulado-fechado | --eplan-pid N. Variável GERRY_ARQUIVO: projeto exportado (.epj), só consulta.
int? pid = null;
var i = Array.IndexOf(args, "--eplan-pid");
if (i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], CultureInfo.InvariantCulture, out var n)) pid = n;

var b = Host.CreateApplicationBuilder();
// A saída normal é o canal do MCP: todo registro vai para a saída de erros.
b.Logging.ClearProviders();
b.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
b.Logging.SetMinimumLevel(LogLevel.Warning);
b.Services.AddSingleton<IEplanGateway>(_ => args.Contains("--simulado") ? new EplanSimulado()
    : args.Contains("--simulado-fechado") ? new EplanSimulado(false)
    : Environment.GetEnvironmentVariable("GERRY_ARQUIVO") is { Length: > 0 } arquivo ? new EplanArquivo(arquivo) : new EplanRemoto(pid));
b.Services.AddSingleton(_ => new Diagnostico(Padroes.Carregar()));
b.Services.AddSingleton<ServicoGerry>();
b.Services.AddMcpServer(o => o.ServerInfo = new() { Name = "gerry", Version = "0.1.0", Title = "Gerry para EPLAN" })
    .WithStdioServerTransport().WithTools<FerramentasEplan>();
await b.Build().RunAsync();

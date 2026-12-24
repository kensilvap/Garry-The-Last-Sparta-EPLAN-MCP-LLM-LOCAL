using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Gerry.Desktop;

public partial class App : Application
{
    private static readonly string Canal = "GERRY_Janela_" + Process.GetCurrentProcess().SessionId + "_" + Environment.UserName;
    private Mutex? _unico;

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AllowSetForegroundWindow(int pid);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Tema.Aplicar(this, e.Args.SkipWhile(a => a != "--tema").Skip(1).FirstOrDefault());
        var i = Array.IndexOf(e.Args, "--eplan-pid");
        int? pid = i >= 0 && i + 1 < e.Args.Length && int.TryParse(e.Args[i + 1], CultureInfo.InvariantCulture, out var n) ? n : null;

        _unico = new Mutex(true, @"Local\" + Canal, out var primeira);
        if (!primeira) { AvisarJanelaAberta(pid); Shutdown(); return; }

        RegistrarInstalacao();
        var janela = new MainWindow(pid, e.Args.Contains("--simulado"), pid is null ? e.Args.FirstOrDefault(a => a.EndsWith(".epj", StringComparison.OrdinalIgnoreCase)) : null);
        MainWindow = janela;
        janela.Show();
        _ = EscutarAsync(janela);
    }

    /// <summary>O botão do EPLAN lê este arquivo para saber onde a Gerry está.</summary>
    private static void RegistrarInstalacao()
    {
        try
        {
            var pasta = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gerry"));
            File.WriteAllText(Path.Combine(pasta.FullName, "instalacao.txt"), Environment.ProcessPath!, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* o botão avisa se não achar o programa */ }
    }

    private static void AvisarJanelaAberta(int? pid)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", Canal, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            c.Connect(4000);
            using var r = new StreamReader(c, leaveOpen: true); using var w = new StreamWriter(c) { AutoFlush = true };
            // O Windows só deixa trazer a janela para a frente com a licença de quem acabou de ser aberto.
            if (int.TryParse(r.ReadLine(), CultureInfo.InvariantCulture, out var dono)) AllowSetForegroundWindow(dono);
            w.WriteLine(pid?.ToString(CultureInfo.InvariantCulture) ?? "");
            r.ReadLine();
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        { MessageBox.Show("A Gerry já está aberta, mas não respondeu. Feche a janela dela e tente de novo.", "Gerry"); }
    }

    private static async Task EscutarAsync(MainWindow janela)
    {
        while (true)
        {
            try
            {
                await using var s = new NamedPipeServerStream(Canal, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await s.WaitForConnectionAsync();
                using var r = new StreamReader(s, leaveOpen: true); var w = new StreamWriter(s, leaveOpen: true) { AutoFlush = true };
                await w.WriteLineAsync(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
                var linha = await r.ReadLineAsync();
                await janela.TrazerParaFrenteAsync(int.TryParse(linha, CultureInfo.InvariantCulture, out var pid) ? pid : null);
                await w.WriteLineAsync("ok");
            }
            catch (IOException) { await Task.Delay(300); }
        }
    }
}

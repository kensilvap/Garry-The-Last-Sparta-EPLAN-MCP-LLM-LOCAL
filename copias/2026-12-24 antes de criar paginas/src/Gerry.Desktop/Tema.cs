using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Gerry.Desktop;

/// <summary>Cores do manual de identidade. Segue o tema claro ou escuro escolhido no Windows.</summary>
internal static partial class Tema
{
    private static readonly Dictionary<string, string> CoresEscuras = new()
    {
        ["Fundo"] = "#211923", ["Painel"] = "#2A202D", ["Destaque"] = "#392C3D", ["Tinta"] = "#F3ECF5", ["Suave"] = "#C3B4C9",
        ["Borda"] = "#4A3B4F", ["Marca"] = "#F3ECF5", ["BotaoTexto"] = "#38263C",
    };

    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint janela, int atributo, ref int valor, int tamanho);

    public static bool Escuro { get; private set; }

    public static void Aplicar(Application app, string? pedido)
    {
        Escuro = pedido is null ? WindowsEscuro() : pedido == "escuro";
        if (!Escuro) return;
        foreach (var (nome, cor) in CoresEscuras)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(cor)); b.Freeze();
            app.Resources[nome] = b;
        }
    }

    /// <summary>Barra de título escura e a carapaça na cor que aparece sobre ela.</summary>
    public static void Vestir(Window w)
    {
        if (Escuro) w.SourceInitialized += (_, _) => { var sim = 1; _ = DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 20, ref sim, sizeof(int)); };
        var d = new DrawingVisual();
        using (var c = d.RenderOpen()) { c.PushTransform(new ScaleTransform(64 / 96.0, 64 / 96.0)); c.DrawGeometry((Brush)w.FindResource("Marca"), null, (Geometry)w.FindResource("GeoSimbolo")); }
        var icone = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32); icone.Render(d); icone.Freeze();
        w.Icon = icone;
    }

    private static bool WindowsEscuro()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0; }
        catch (Exception ex) when (ex is System.Security.SecurityException or System.IO.IOException) { return false; }
    }
}

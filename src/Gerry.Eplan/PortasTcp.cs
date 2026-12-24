using System.Runtime.InteropServices;

namespace Gerry.Eplan;

/// <summary>Portas em escuta de um processo, pela tabela do Windows (funciona em qualquer idioma).</summary>
internal static partial class PortasTcp
{
    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(IntPtr tabela, ref int tamanho, [MarshalAs(UnmanagedType.Bool)] bool ordenar, int familia, int classe, uint reservado);

    public static List<int> Escutando(int pid)
    {
        const int IPv4 = 2, ListenerComPid = 3, Linha = 24;
        var portas = new List<int>();
        var tamanho = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref tamanho, false, IPv4, ListenerComPid, 0);
        var mem = Marshal.AllocHGlobal(tamanho += 1024);
        try
        {
            if (GetExtendedTcpTable(mem, ref tamanho, false, IPv4, ListenerComPid, 0) != 0) return portas;
            for (int i = 0, n = Marshal.ReadInt32(mem); i < n; i++)
            {
                var l = mem + 4 + i * Linha;
                if (Marshal.ReadInt32(l, 20) == pid) portas.Add(Marshal.ReadByte(l, 8) << 8 | Marshal.ReadByte(l, 9));
            }
        }
        finally { Marshal.FreeHGlobal(mem); }
        return portas.Distinct().ToList();
    }
}

#!/bin/sh
# Compila e roda os grupos de teste ao mesmo tempo. Uso: sh testes/testar.sh
cd "$(dirname "$0")/.." || exit 1
dotnet build testes/Gerry.Testes -v q --nologo > /tmp/gerry-build.txt 2>&1 || { grep -E "error" /tmp/gerry-build.txt | sort -u | head -20; exit 1; }
T=testes/Gerry.Testes/bin/Debug/net10.0-windows/Gerry.Testes.exe
G="RegrasTestes TrocasTestes ProjetoExportadoTestes PontaAPontaTestes ScriptEplanTestes EplanInstaladoTestes"; erro=0
for c in $G; do (timeout 90 $T -class Gerry.Testes.$c > /tmp/gerry-$c.txt 2>&1; echo $? > /tmp/gerry-$c.rc) & done; wait
for c in $G; do echo "=== $c (saida $(cat /tmp/gerry-$c.rc))"; [ "$(cat /tmp/gerry-$c.rc)" = 0 ] || erro=1; grep -v "^ *at \|Discover\|Starting\|Finished\|^ *$" /tmp/gerry-$c.txt | tail -40 | cut -c1-500; done
exit $erro

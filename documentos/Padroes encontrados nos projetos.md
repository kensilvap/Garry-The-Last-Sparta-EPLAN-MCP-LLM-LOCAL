# Padrões encontrados nos projetos

Análise de 24/12/2026. Foram lidos 19 projetos, com 455 páginas de esquema. Nada foi alterado neles.

## Páginas muito parecidas

| Assunto | Páginas | Projetos | O quanto se repete |
|---|---|---|---|
| Entrada digital | 136 | 8 | Quase idênticas dentro da mesma família de projeto |
| Entrada analógica | 62 | 6 | Quase idênticas dentro da família |
| Saída digital | 44 | 8 | Quase idênticas dentro da família |
| Entrada analógica RTD | 14 | 5 | Idênticas, com 2 versões |
| Saída analógica | 14 | 6 | 13 idênticas, com 2 versões; a do 0469/015 é diferente |
| Distribuição 24 V | 24 | 14 | 23 seguem o mesmo desenho; muda a quantidade |
| Entrada de alimentação | 27 | 17 | Dois modelos quase iguais: um em 5 projetos e outro em 6 |

Das 455 páginas, 344 têm pelo menos outras duas quase iguais.

## Distribuição 24 V

**Sempre igual (23 das 24 páginas; a exceção é a página 10 do 0444/0004, que traz as fontes)**
- L+ entra em 60/254, com cabo de 1,5 mm².
- Todos os disjuntores ficam na altura 225. São no máximo 9 por página.
- Cada saída leva cabo de 0,75 mm² e um nome (L1+, L2+...).
- Títulos em cima de cada coluna: "Alimentação" e, embaixo, o que é alimentado.
- Disjuntor reserva costuma terminar em borne, não em saída com nome.

**Muda conforme o projeto**

| | 0444 | 0451 | 0469/003 e 004 | 0469/015 |
|---|---|---|---|---|
| Distância entre disjuntores | 30 mm | 33 mm | 30 mm | 33 mm |
| Disjuntor | 5SL6 110-7 ou EZ9F56110 | 5SL6 110-7 | EZ9F33102 | EZ9F56110 |
| Cor do 24 V / 0 V | VM / PT | VM / AZ ESC | PT / BR | PT / (0 V não aparece) |
| Altura do nome da saída | 137 | 163 | 159 | 163 |
| Nome das saídas | em sequência | pelo uso | L+ | em sequência |

**Nome das saídas pelo uso (0451)**: L0 CPU, L1 cabeça da remota, L2 a L5 entradas digitais, L6 saídas digitais,
L8 e L9 entradas analógicas, L11 RTD, L12 saídas analógicas, L20 e L21 switches. No segundo rack soma 100 (L101, L102...).
Cada saída alimenta até 3 cartões. Exceção: L4 do 0451/0003 alimenta 4.

## Para conferir nos projetos

1. **0451/0002**: a distribuição (página 16) manda L20+ para o switch, mas a página do switch (17) pede L21+. O mesmo com L20- (página 14) e L21-.
2. **0451/0004**: mesmo caso. L20+ na página 15 e L20- na 14; o switch (página 17) pede L21+ e L21-.
3. **0444/0013**, página 12, disjuntor Q13: os títulos "Reserva" e "Switch" parecem trocados.

## Macros

As 67 macros são desenhos de peças, quase todas de fabricante. Nenhuma é uma página inteira.
As bibliotecas Macros_2026 e Macros_2027 só abrem no EPLAN e não foram analisadas.

## Serviço auxiliar (um pedaço de página)

Aparece em 15 projetos. Em 11 deles é o mesmo desenho: um disjuntor alimentando chave de porta (CH1), luminária (L1), exaustor (EX1) e tomada (TM1).

- **Duas tomadas (TM1 e TM2)**: 0444/0001, 0009, 0013, 0014, 0015 e 0451/0005.
- **Uma tomada (TM1)**: 0451/0001, 0002, 0003, 0004 e 0469/015.
- **Versão menor, sem exaustor**: 0469/003 e 004 (luminária LED33 e outra tomada).
- O 0469/001 e o 0469/014 têm só tomadas, em outro desenho.

## O que você decidiu (24/12/2026)

- A Gerry deve aprender todas: distribuição 24 V, entradas e saídas, entrada de alimentação e serviço auxiliar. Pode ficar algum ajuste para você fazer.
- Distância entre disjuntores: a que o projeto do cliente já usa.
- Nome das saídas: em sequência (L1, L2, L3...).
- Disjuntor não informado: perguntar toda vez.

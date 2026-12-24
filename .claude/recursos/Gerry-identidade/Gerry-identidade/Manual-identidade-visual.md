# Gerry · Manual de identidade visual

Versão 1.0

![Logo horizontal da Gerry](gerry-logo-horizontal.png)

## Nome e conceito

Escreva **Gerry**. Na primeira apresentação ao público brasileiro, use **Gerry (lê-se Guéri)** quando for útil indicar a pronúncia.

A Gerry é um assistente de IA local para o EPLAN. A carapaça abstrata remete ao nome e serve de símbolo do aplicativo. A espiral vazada e a composição monocromática dão à marca uma leitura sóbria em telas de engenharia.

## Logo

- **Composição horizontal.** Use carapaça à esquerda e Gerry à direita na janela do aplicativo, no README e na documentação.
- **Símbolo isolado.** Use a carapaça no botão do EPLAN e no ícone do aplicativo. Exporte o símbolo a partir da arte aprovada, preservando a espiral vazada.
- **Área de proteção.** Reserve em cada lado pelo menos ¼ da altura da carapaça, medindo a partir da borda visível da marca.
- **Tamanho inicial.** Comece com 140 px de largura para a composição horizontal e 24 px para o símbolo. Confira o símbolo também a 16 px na faixa do EPLAN, em escala de 100% e 150%. Ajuste se a espiral perder definição.
- **Integridade.** Use escala proporcional, cor sólida e fundo transparente. Evite efeitos, contornos extras, rotação e alterações na espiral.

O pacote inclui a composição horizontal aprovada em PNG. As versões em vetor, o símbolo isolado e a variante clara são exportações futuras.

## Paleta

| Cor | HEX | Aplicação |
|---|---|---|
| Ameixa | `#38263C` | Logo sobre fundos claros, botões primários no tema claro e títulos |
| Lilás claro | `#F3ECF5` | Logo e texto no tema escuro, superfície de destaque no tema claro |
| Violeta suave | `#8B6B9D` | Indicadores, seleção e detalhes gráficos |
| Branco | `#FFFFFF` | Superfície principal no tema claro e texto de botões ameixa |
| Ameixa profundo | `#211923` | Fundo escuro e texto principal sobre superfícies claras |
| Cinza ameixa | `#625666` | Texto secundário sobre branco |
| Contorno claro | `#DCD4DF` | Divisórias e contornos decorativos no tema claro |

**Combinações para texto.** Ameixa sobre branco oferece contraste de 13,9:1. Lilás claro sobre ameixa profundo oferece 14,8:1. Violeta suave sobre branco fica em 4,48:1. Reserve esse violeta para destaques gráficos e use ameixa ou cinza ameixa para texto pequeno.

## Tipografia

O lettering aprovado tem traços inspirados na **Instrument Sans Medium** e faz parte da arte da marca. Use o PNG fornecido para reproduzir a composição.

Na interface WPF, use **Instrument Sans**, quando empacotada com o aplicativo, ou **Segoe UI** como fonte disponível no Windows.

| Elemento | Tamanho inicial | Peso |
|---|---|---|
| Título da janela | 24 DIP | Semibold |
| Título de seção | 18 DIP | Semibold |
| Chat, botões e tabela | 14 DIP | Regular ou Medium |
| Rótulos auxiliares | 12 DIP | Regular |

## Aplicação no sistema

- Na janela principal, use a logo horizontal no cabeçalho. Mostre o projeto ativo e a conexão com o EPLAN em texto.
- No botão do EPLAN, use a carapaça sobre fundo transparente. Use **Abrir Gerry** como texto ou dica do botão. Valide a versão ameixa em fundos claros e a versão lilás claro em fundos escuros.
- Nas mensagens de estado, combine texto com um ícone quando necessário. Exemplos de rótulos são **Conectado ao EPLAN**, **Conectando ao EPLAN** e **EPLAN indisponível**.
- Use o violeta suave para realces pontuais. Reserve a maior área da janela para fundos neutros e conteúdo do projeto.

## Cores para WPF

```xml
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <SolidColorBrush x:Key="GerryBrandBrush" Color="#38263C"/>
    <SolidColorBrush x:Key="GerryBrandLightBrush" Color="#F3ECF5"/>
    <SolidColorBrush x:Key="GerryAccentBrush" Color="#8B6B9D"/>
    <SolidColorBrush x:Key="GerryLightSurfaceBrush" Color="#FFFFFF"/>
    <SolidColorBrush x:Key="GerryDarkSurfaceBrush" Color="#211923"/>
    <SolidColorBrush x:Key="GerrySecondaryTextBrush" Color="#625666"/>
    <SolidColorBrush x:Key="GerryLightDividerBrush" Color="#DCD4DF"/>
</ResourceDictionary>
```

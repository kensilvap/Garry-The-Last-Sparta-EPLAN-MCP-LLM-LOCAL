# Teste da Gerry no EPLAN: segunda-feira, 28/12/2026

Use uma **cópia** de um projeto, nunca o original. A Gerry já analisou um projeto exportado, mas ainda não foi testada com o EPLAN aberto.

Se um passo falhar, anote a mensagem (ou tire uma foto da tela) e siga a tabela "Se der errado".

## Ensaio sem o EPLAN

Arraste um projeto exportado (`.epj`) para cima do atalho `pronto\Abrir Gerry`. Ela analisa o arquivo sem mudar nada. Feche antes de testar com o EPLAN.

## Antes de começar

- [ ] Fechar a Gerry de demonstração, se estiver aberta. Com ela aberta, o botão do EPLAN só traz a demonstração para a frente.
- [ ] Conferir se o Ollama está aberto (ícone perto do relógio).
- [ ] Abrir o EPLAN 2027 e a cópia do projeto.
- [ ] No EPLAN, ligar o acesso remoto: Arquivo > Configurações > Estação de trabalho > Interfaces > Acesso remoto.
- [ ] Rodar a verificação do próprio EPLAN no projeto. A Gerry mostra os avisos que ela deixou gravados.

## Parte 1: o botão

- [ ] Carregar no EPLAN o arquivo `pronto\Gerry\EPLAN\Gerry_EPLAN.cs`, do mesmo jeito que você carrega o script da APTA.
- [ ] Procurar o botão **Abrir Gerry**, com a carapaça, na aba de extensões. O desenho aparece nítido?
- [ ] Clicar no botão. A janela abre e mostra a versão do EPLAN e o nome do projeto certos.
- [ ] Minimizar a Gerry e clicar no botão de novo. A mesma janela volta para a frente, sem abrir outra.

**Só continue se o nome do projeto estiver certo.**

## Parte 2: comparar com o EPLAN (nada é alterado)

- [ ] **Ver páginas**: a quantidade e os nomes batem com o EPLAN?
- [ ] Perguntar "Quais dispositivos estão na página 10?" (use uma página que exista). Os nomes, as descrições e os materiais batem?
- [ ] Perguntar por um número de página que se repete no projeto. Ela pede para você escolher?
- [ ] **Verificar projeto**: anote quanto tempo levou e confira pelo menos 2 itens de cada tipo.

| Tipo de problema | Quantos achou | Os 2 conferidos estavam certos? | Observação |
|---|---|---|---|
| Nome repetido | | | |
| Sem material | | | |
| Sem descrição | | | |
| Aviso do EPLAN | | | |
| Modelo desatualizado | | | |
| Linha ou texto perdido | | | |
| Objeto perdido | | | |
| Fora do padrão | | | |

"Modelo desatualizado" é uma estimativa feita pelas datas dos arquivos. Confirme no EPLAN antes de atualizar.

## Parte 3: corrigir (só na cópia, uma correção por vez)

- [ ] Marcar **um** item "Sem descrição", escrever o texto e clicar em **Ver antes e depois**.
- [ ] Clicar em **Cancelar** e conferir no EPLAN que nada mudou.
- [ ] Repetir e clicar em **Confirmar e corrigir**. O texto mudou no EPLAN?
- [ ] Usar o desfazer do EPLAN. O texto antigo voltou?
- [ ] Fazer o mesmo com um item "Sem material" e depois com um "Nome repetido". No nome repetido, veja se os contatos em outras páginas continuam certos.
- [ ] Deixar por último a remoção de linha ou texto e a atualização de modelos.

## Parte 4: trocar em massa (só na cópia)

A troca é feita inteira ou não é feita. Se um item falhar, todos voltam.

- [ ] Escrever "troque todos os disjuntores 5SL6 110 pelo MDW 110", com materiais que existam no projeto e na base. Se houver mais de uma opção, ela pergunta qual. Anote o tempo que levou.
- [ ] Conferir a lista de antes e depois, desmarcar **um** item e clicar em **Confirmar troca**. No EPLAN, só os marcados mudaram? A quantidade e os acessórios continuam certos?
- [ ] Abrir um dispositivo trocado. Fabricante e descrição são do material novo?
- [ ] Usar o desfazer do EPLAN **uma vez**. Todos voltaram?
- [ ] Escrever "troque nas propriedades do projeto todas as menções a 0469-SW-01 para 0469-SW-02", com um número que exista no projeto. As propriedades mudaram? O desfazer funciona também aqui?
- [ ] Depois de trocar materiais, atualizar os relatórios no EPLAN e ver se a lista de materiais mudou.

## Parte 5: situações ruins

- [ ] Fechar o projeto e clicar em **Conectar de novo**. Ela avisa que não há projeto?
- [ ] Com dois EPLAN abertos, clicar no botão de um deles. A Gerry mostra o projeto desse EPLAN?
- [ ] Fechar o EPLAN e fazer uma pergunta. Ela avisa, em vez de inventar uma resposta?

## Se der errado

| O que aconteceu | O que fazer |
|---|---|
| O botão não apareceu | Ver se o EPLAN mostrou erro ao carregar o arquivo e fotografar |
| "Não encontrei o programa da Gerry" | Abrir uma vez pelo atalho `pronto\Abrir Gerry` e clicar no botão de novo |
| "Não aceita a conexão" | Conferir o acesso remoto e reiniciar o EPLAN |
| "O script é de outra versão" | Carregar de novo o arquivo `pronto\Gerry\EPLAN\Gerry_EPLAN.cs`; ele mudou em 24/12 |
| "Não encontrei na base de materiais" | Ver se o material está cadastrado no EPLAN e escrever o código igual ao de lá |
| "O script da Gerry não está carregado" | Carregar o arquivo de novo |
| Mensagem falando de licença | Parar e me mandar a foto: pode faltar uma licença do EPLAN para programas externos |
| "Partes que não consegui ler" | Copiar a mensagem inteira; o resto do resultado continua valendo |
| Ela acusa muita coisa que está certa | Anotar 3 exemplos; as regras podem ser ajustadas |

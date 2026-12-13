# QuotaBuddy

Um canarinho na Área de Trabalho para acompanhar o saldo disponível do Claude e do ChatGPT no Codex, com uma média combinada. Aplicativo local para Windows, criado para este computador.

## Começar

Faça login uma vez no Claude Code pelo terminal (`claude` → `/login`) com a conta Pro ou Max. Depois abra o atalho **QuotaBuddy** na Área de Trabalho. O uso do Claude aparece em poucos segundos. Para o Codex, faça login no aplicativo Codex com sua conta ChatGPT.

Os percentuais representam **saldo disponível**: 100 menos o percentual consumido. Há três seções: **Claude**, **ChatGPT · Codex** e **Combinado**, cada uma com as janelas de 5 horas e semanal. Os limites do Codex pertencem ao uso do Codex na conta ChatGPT, não às conversas gerais no ChatGPT.

## Controles

- Arraste o canarinho ou o cabeçalho para mover.
- Clique em **−** para recolher. Clique no canarinho compacto para abrir o painel.
- O ponto no canto superior alterna **Sempre visível**.
- **Botão direito → Opacidade:** arraste o controle entre 20% (mais transparente) e 100% (opaco). O ajuste vale para o painel e o canarinho compacto e é salvo ao fechar.
- O botão direito abre as opções, inclusive **Iniciar com o Windows** (desativado inicialmente).
- **×** fecha o widget. O atalho da Área de Trabalho abre novamente.
- **Atualizar agora** (botão direito) consulta o uso na hora.
- **Abrir uso no Claude** leva à página oficial no seu navegador.

A posição, o modo compacto e a opção de ficar sobre as outras janelas são salvos.

## Média combinada (50/50)

Para cada janela, `disponível combinado = (disponível Claude + disponível Codex) / 2`.

Exemplo: Claude com 80% disponível e Codex com 40% disponível resultam em 60% no combinado. Isso é um índice para comparação: cada serviço mantém sua própria cota, capacidade e horário de reset. Não equivale a somar tokens ou mensagens entre serviços.

A média exige duas leituras válidas, recebidas há no máximo 10 minutos e com reset ainda não vencido. Se faltar um dos dados, aparece **—**, sem assumir zero nem usar somente o outro serviço. As janelas de 5 horas e semanal são calculadas de forma independente. O modo compacto mostra três linhas: Claude, Codex e Média. As colunas identificam o disponível de 5 horas e da semana. Leituras antigas ficam esmaecidas.

## Atualização do Codex

O widget consulta a interface oficial `codex app-server` → `account/rateLimits/read`, usando o login já configurado no Codex. A consulta ocorre a cada 5 minutos, separadamente do Claude. Não envia prompts, não cria tarefas, não consome créditos de reset e não lê ou copia os tokens de autenticação do Codex.

Abra o Codex e faça login com a conta ChatGPT se a seção indicar que a conexão está indisponível. Uma chave de API não representa a cota da assinatura. Janelas não informadas pela conta ficam indisponíveis no painel.

O caminho do executável e a pasta de configuração do Codex são registrados em `location.json` na instalação. Se o Codex mudar de localização, execute o instalador novamente. O widget também procura o executável no PATH, na pasta local do aplicativo e dentro do pacote da Microsoft Store do app Codex (`app\resources\codex.exe`), que ele reencontra depois de cada atualização do Codex.

Referência: [Codex App Server — limites da conta](https://learn.chatgpt.com/docs/app-server#6-rate-limits-chatgpt).

## Atualização do Claude

A cada 5 minutos o widget consulta `https://api.anthropic.com/api/oauth/usage`, o mesmo endpoint que o comando `/usage` do Claude Code usa, com o login salvo pelo Claude Code em `%USERPROFILE%\.claude\.credentials.json`. O endpoint não é documentado e pode mudar sem aviso. Ele também limita consultas por login (cerca de uma a cada 2,5 minutos); ao receber HTTP 429 o widget mantém a última leitura e espera o dobro do tempo, até 30 minutos.

Quando o token expira, o widget o renova e grava os novos tokens no mesmo arquivo, no mesmo formato, para o Claude Code continuar usando o mesmo login. Para não disputar a renovação com uma sessão aberta, ele não renova enquanto houver um processo `claude` do Claude Code em execução (o app desktop do Claude é ignorado); nesse caso espera o Claude Code renovar. Se algum dia o Claude Code pedir login de novo, rode `claude` e `/login`.

A integração pela status line continua instalada: quando você usa o Claude Code no terminal, cada resposta também atualiza o widget.

Após dez minutos sem leitura nova, o widget destaca que ela pode estar desatualizada. Quando um horário de reset passa, mostra **aguardando leitura** até a próxima consulta; não presume que o uso zerou.

Se aparecer uma mensagem de login, rode `claude` no terminal, faça `/login` com a conta Pro ou Max e aguarde a próxima consulta (ou use **Atualizar agora**).

## Arquivos e privacidade

Aplicativo instalado na pasta local de aplicativos do Windows. O instalador resolve o caminho físico, inclusive quando executado por um aplicativo MSIX como o Codex, para que o Claude Code e o atalho fora do Codex acessem os mesmos arquivos. Use **botão direito → Abrir pasta de dados** para encontrar a pasta exata; os caminhos também ficam em `location.json`. O widget lê e, ao renovar o token, atualiza o login do Claude Code em `.credentials.json`; não lê cookies, transcrições nem o login do app desktop. Os dados de uso ficam em `usage.json`: somente os limites, horários, versão e marcadores locais para evitar que uma leitura repetida pareça nova.

A instalação adiciona apenas `statusLine` às configurações do Claude Code, preservando os demais campos e guardando um backup local. Nenhuma inicialização automática é ativada na instalação.

Para desconectar, execute `Desconectar.ps1` pelo PowerShell. Ele remove a integração se ela ainda for a instalada pelo widget e desativa a inicialização automática, sem substituir suas demais configurações. Feche a janela com **×**.

## Código e reinstalação

`src/` contém o aplicativo WPF (a consulta de uso fica em `src/UsageFetcher.cs`; o Codex usa `src/CodexUsageFetcher.cs`); `capture.cjs` recebe os dados oficiais; `integrate.cjs` configura a conexão local. `bin/QuotaBuddy.exe` é a versão compilada. Requer .NET Desktop Runtime 8 (já presente neste computador) e Node.js para o coletor.

Para recompilar, a partir desta pasta:

```powershell
dotnet publish .\src\QuotaBuddy.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\bin
```

Feche o widget antes de executar `Instalar.ps1` novamente.

Referência: [documentação oficial da status line do Claude Code](https://code.claude.com/docs/en/statusline#rate-limit-usage).

## Verificação

A versão 1.2 adiciona o Codex e a média combinada, preservando a consulta de uso do Claude. Para executar os testes de cálculo, validade de leituras e interpretação dos limites:

```powershell
dotnet run --project .\tests\Checks.csproj
```

Os testes não consultam serviços externos, salvo se a opção explícita `--live-codex` for utilizada com uma pasta de saída.

# Prumo 0.4.0 — EPP no jogo, limpeza ao abrir o jogo, atualizador interno

## Intent

Trazer para o Prumo o que sobrou de útil (mesmo que mínimo) do ParkControl e do ISLC que ainda não
estava aplicado, e permitir que quem já tem o Prumo instalado atualize pelo próprio app, sem baixar
o zip de novo no GitHub.

Contexto verificado na máquina do usuário (Ryzen 7 9800X3D, 32 GB, plano "Prumo Alto Desempenho"):
core parking já desligado (CPMINCORES 100%), mínimo do processador 100%, boost agressivo, EPP AC 10,
timer já em 0,5 ms. Por isso as adições restantes são pequenas por natureza.

## Features

### 1. EPP 0 durante o jogo (estilo ParkControl)

- Config: `AppConfig.GameEppMaxPerformance` (bool, padrão `false`).
- Enquanto um processo com regra de CPU `High` ou `Realtime` roda (`gameRunning`), o motor grava
  EPP AC = 0 no plano ativo (subgrupo `SUB_PROCESSOR`, configuração `PERFEPP`) e reativa o plano para
  valer na hora. Quando nenhum jogo roda (ou ao sair/desligar o Prumo), devolve o valor original.
- Recuperação de queda: o valor original vai para `%ProgramData%\Prumo\epp-before.txt`
  (`guid\nvalor`); na próxima abertura, se o valor atual ainda for 0, é restaurado.
- Só AC (desktop não usa bateria). Log em `EventKind.PowerPlan`/`Info` ao aplicar e restaurar.

### 2. Limpeza ao abrir o jogo (estilo ISLC)

- Config: `SmartTrimSettings.CleanOnGameStart` (bool, padrão `false`).
- Na transição `gameRunning` falso→verdadeiro (o primeiro ciclo depois de abrir o Prumo não conta),
  o motor enfileira o trim dos processos em segundo plano usando os mesmos candidatos/limites do
  SmartTrim (`TrimCandidate`, `MinProcessMb`) e limpa a lista de espera de baixa prioridade
  (`MemoryPurgeLowPriorityStandbyList`). Não depende do limite `MinRamLoadPercent`.
- O trim usa a mesma fila (`_trimQueue`, até 6 processos por ciclo) para não travar o ciclo.
- Log em `EventKind.Memory`.

### 3. Atualizador dentro do app

- `Core/Updater.cs`, sem dependências externas:
  - `CheckAsync`: GET `https://api.github.com/repos/iSamigor/Prumo/releases/latest`
    (User-Agent `Prumo/<versão>`), compara `tag_name` (ex. `v0.4.0`) com a versão do assembly.
    Retorna `UpdateInfo` (versão, tag, notas, nome/URL/tamanho do asset `.zip`) quando há versão
    mais nova; `null` quando já está atualizado; lança em erro de rede/JSON.
  - `ApplyUpdate(zip, exeAtual)`: extrai o `Prumo.exe` do zip para `Prumo.exe.new`, valida (MZ e
    tamanho mínimo), renomeia o exe em uso para `Prumo.exe.old`, move o novo para o lugar. Em falha
    no meio, devolve o `.old`.
  - `RestartInto(exe, pidAntigo)`: inicia `exe --update-wait <pid>`; o Prumo novo espera o antigo
    sair (até 15 s) antes de pegar o mutex, para não haver duas instâncias brigando.
  - `CleanupOldExe`: apaga `Prumo.exe.old` na abertura.
- Fluxo: em **Ajustes > Atualizações**, botão "Procurar atualizações"; se houver versão nova,
  aparece "Atualizar para vX.Y.Z" com as notas; confirma, baixa, troca o exe, registra no log,
  inicia o novo e sai. Se a pasta não permitir escrita (sem admin), mostra erro claro.
- Checagem automática ao abrir o Prumo (8 s depois, em segundo plano): só registra no log e mostra
  um balão na bandeja uma vez por versão (marca em `%ProgramData%\Prumo\.notified-update`). Nunca
  baixa nem instala sozinha.
- Versão do app vai para `0.4.0`. `tools/release.ps1` publica a release (build, zip
  `Prumo-<versão>-win-x64.zip` com o `Prumo.exe` na raiz — mesmo formato das releases antigas,
  tag, push, `gh release create`).

## Non-goals

- Não mexe no timer resolution (já em 0,5 ms), core parking, estado mínimo do processador.
- Não purga a lista de espera inteira ao abrir o jogo (só a de baixa prioridade).
- Não atualiza sozinho sem clique do usuário; não instala do zero (primeira instalação continua no
  `install.ps1`).

## Constraints

- C#/.NET 8 WPF, sem pacotes externos; UI em pt-BR; textos de ajuda em `<ui:Help>`.
- Código do motor (`Core/`) nunca chama a UI; configuração imutável via `View`.
- Edições de texto em UTF-8 pelo Edit/Write (nunca Set-Content do PowerShell 5.1).
- Commits como `Samigor <142616928+iSamigor@users.noreply.github.com>`.

## Approaches considered

1. EPP 0 só no jogo + limpeza ao abrir o jogo + atualizador via API de releases do GitHub (escolhido
   pelo usuário). Menor esforço, usa a infraestrutura que já existe (plano ativo, SmartTrim, releases
   com zip de um exe só).
2. Atualizador lendo um `version.json` próprio no repositório: dispensaria a API (limite de 60
   req/h por IP), mas exigiria manter mais um arquivo em sincronia; a API é de sobra para uso esporádico.
3. Baixar o instalador/zip e rodar `install.ps1` elevado: exigiria UAC a cada atualização; trocar o
   exe diretamente funciona porque o Prumo já roda elevado e o Windows permite renomear um exe em uso.

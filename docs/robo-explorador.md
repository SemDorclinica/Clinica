# Robô explorador noturno (dez/2026 — passo 10 da proposta de CI/homologação)

Proposta completa: `Shared/Clinica/ci-homologacao/PROPOSTA.md` (Arquiteto, 08/12/2026). O passo 10 tinha três
peças opcionais; esta é a **menor versão útil**: o explorador noturno sobre a **prévia** (dados fictícios).

## O que faz

`.github/workflows/robo-explorador.yml`, todo dia às **03:17 (Brasília)** e à mão (Run workflow):

1. compila e sobe a prévia (`tools/PreviaBlazor`) no próprio runner, com a moldura da gestão;
2. `tools/robo-explorador/explorador.mjs` passeia **ao acaso** pelas 112 telas (soltas e da gestão), em 1366,
   1024 e 390 px: clica botões e abas, preenche campos com valores estranhos (vazio, negativo, texto de 600
   caracteres, 31/02, aspas, emoji), escolhe opções, Enter e Escape;
3. **reprova** com: o cartão "Algo deu errado nesta tela" ou qualquer `FalhaDeLeitura`; exceção de JavaScript;
   queda do circuito do Blazor; 5xx. Recusa de regra (um `Aviso`) **não** é defeito;
4. o resumo do run traz cada defeito com os últimos passos e a **semente**; fotos e log da prévia no artefato;
5. **no agendamento**, o defeito abre a issue "Robô explorador: defeitos na prévia" (ou comenta na que já
   está aberta). À mão, não abre issue.

**Reproduzir:** Run workflow com a semente da issue, ou localmente, com a prévia no ar:
`SEMENTE=<n> PASSOS=<n> CATALOGO=src/Clinica.Gestao.Web/catalogo-gestao.json node tools/robo-explorador/explorador.mjs http://127.0.0.1:5199`
(antes: `npm install --prefix tools/robo-explorador`).

**Desligar:** Actions → "Robô explorador (prévia, noturno)" → *Disable workflow*. **Desfazer:** reverter o PR.

## Como foi provado (08/12/2026, local, prévia do commit `e3eb20af`)

- semente `20261208`, 300 passos: 0 defeitos; semente `7`, 300 passos: 0 defeitos (~2,5 s por passo);
- uma página de prova com um botão que mostra o cartão de falha e lança exceção: **reprovado** no primeiro
  clique, com o defeito contado uma vez só.

## UX · DX · CX

- 🧑‍💻 **UX:** o clique e o valor que ninguém testou (o duplo Enter, a data 31/02, o texto colado enorme) são
  achados à noite, na prévia, e não pela recepção.
- 🛠️ **DX:** um arquivo de robô, sem dependência nova além do Playwright que o `responsivo` já usa; a semente
  torna o defeito reproduzível; a issue única não vira enxurrada. A regra do que é defeito mora no topo do script.
- 🤝 **CX:** custo ~20 min de runner Linux por noite (de graça em repositório público). Zero risco em produção:
  o único endereço é o `127.0.0.1` do runner.

## O que não foi feito

- **Robô do roteiro na gestão de homologação:** depende do passo 7 (a gestão web de homologação ainda não existe
  na VPS). O secret `CLINICA_HML_CONTAS` (docs/homologacao.md) já está previsto para ele.
- **Carga pequena depois das 20h:** a homologação divide a VPS com o Postgres da produção; uma carga de lá precisa
  de decisão do dono sobre horário e limite. Não implementada.
- A prévia não tem os apps desktop (WPF); eles continuam cobertos pelo CI Windows (`conferencias`).

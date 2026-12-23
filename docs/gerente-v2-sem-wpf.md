# Gerente v2 sem WPF: o que a direção ainda vê de WPF (dez/2026)

> Pedido do dono: "É proibido WPF no projeto da SemDor" — nenhuma tela, diálogo ou janela
> desenhada em XAML pode aparecer para quem usa o Gerente Geral. A janela continua sendo o host
> WPF de UM navegador Blazor (`JanelaDoApp` + `BlazorWebView`): é infraestrutura e não aparece.
>
> Base: branch `agentes/raio-x-do-codigo/gerente-v2` (onde mora `NavegacaoGerenteV2`).

## 1. Resultado do inventário

- **Todas as telas do mapa do Gerente v2 já são Blazor.** Cada chave de `NavegacaoGerenteV2.Mapa`
  resolve, pelo `CriarTela` do módulo dono, para `HospedagemBlazor.Tela(typeof(Telas.X))` ou
  para `Blazor(typeof(Telas.X))`. Nenhuma chave devolve um `UserControl` ou `Window` de XAML.
  Por isso **não houve troca de ligação a fazer** no passo 2 do pedido.
- O XAML que a direção **ainda encontra** não é tela de menu: são diálogos de pergunta/aviso,
  as janelas de Documentos (pela ponte `DocumentosNoAplicativoWpf`) e a caixa de erro da partida.
  Estão na seção 3, cada uma com o motivo de ainda não ter saído.
- Foram removidos os dois UserControls WPF sem nenhum uso no repositório:
  `src/Clinica.Desktop.Shell/Controls/EditorTextoClinico.cs` (o editor de texto clínico é o
  componente Razor `Componentes/EditorTextoClinico.razor`) e
  `src/Clinica.Desktop.Shell/Controls/BuscaMedicamento.cs` (a busca é `Formularios/Infusao/BuscaDeMedicamento.razor`).

## 2. Tabela: chave do mapa, tela e tecnologia

Módulo de origem entre parênteses quando não é `ModuloGerente`. "Quem mais usa" lista os
outros apps que alcançam a mesma tela pela mesma chave.

| Setor (mapa) | Chave | Tela | Tecnologia | Quem mais usa |
|---|---|---|---|---|
| Visão geral | `painel` (Mesa) | `MesaDaDirecao` | Blazor | — |
| Convênios (desde 21/12/2026) | `gestao-circuito` | `CircuitoDaMesa` | Blazor | — |
| Visão geral | `indicadores` | `IndicadoresDaClinica` | Blazor | — |
| Visão geral | `auditoria-atendimento` | `AuditoriaDoAtendimento` | Blazor | — |
| Agenda | `fila` (Dia) | `AgendaDoDia` (Recepção) | Blazor | Recepção |
| Agenda | `agenda-recepcao` (Grade) | `GradeDaAgenda` (Recepção) | Blazor | Recepção |
| Agenda | `consultorio-semana` | `MinhaSemana` (Clínico) | Blazor | Clínico |
| Agenda | `ocupacao-agenda` | `VisaoGeralDaAgenda` (Recepção) | Blazor | Recepção |
| Agenda | `ocupacao-especialidade` | `OcupacaoPorEspecialidade` (Recepção) | Blazor | Recepção |
| Agenda | `consultorio-registros-pendentes` | `SessoesSemEvolucao` (Clínico) | Blazor | Clínico |
| Contas a pagar/receber (aba Em aberto) | `contas` | `Contas` (Financeiro) | Blazor | Financeiro |
| Fora do menu desde 21/12/2026 (a chave abre) | `contas-receber` | `ContasAReceber` (Financeiro) | Blazor | Financeiro |
| Fora do menu desde 21/12/2026 (a chave abre) | `inadimplencia` | `QuemMeDeve` (Financeiro) | Blazor | Financeiro |
| Contas a pagar/receber | `recebiveis` | `Recebiveis` (Financeiro) | Blazor | Financeiro |
| Fora do menu desde 21/12/2026 (a chave abre) | `custo-transacao` | `CustoDeTaxasEImpostos` | Blazor | — |
| Fora do menu desde 21/12/2026 (a chave abre) | `caixa` | `Caixa` (Financeiro) | Blazor | Financeiro |
| Contas a pagar/receber | `fechamento-caixa` | `FechamentoDeCaixa` (Financeiro) | Blazor | Financeiro |
| Fora do menu desde 21/12/2026 (a chave abre) | `contas-pagar` | `ContasAPagar` (Financeiro) | Blazor | Financeiro |
| Contas a pagar/receber (atalho) | `plano-contas` | `PlanoDeContas` (Financeiro) | Blazor | Financeiro |
| Contas a pagar/receber | `extrato-banco` | `ExtratoDoBanco` (Financeiro) | Blazor | Financeiro |
| Saiu em dez/2026 (a conciliação por guia) | `conciliacao` | `Conciliacao` (Financeiro) | Blazor | Financeiro |
| Contas a pagar/receber (atalho) | `fornecedores` | `Fornecedores` | Blazor | — |
| Contas a pagar/receber (atalho) | `taxas` | `TaxasEImpostos` (Financeiro) | Blazor | Financeiro |
| Fora do menu desde 21/12/2026 (a chave abre) | `caixa-do-dia` | `CaixaDoDia` (Financeiro) | Blazor | Financeiro |
| Guias | `faturamento-guias` | `ConsultaDeGuias` (Faturamento) | Blazor | Faturamento |
| Guias | `faturamento-pendencias` | `PendenciasFaturamento` (Faturamento) | Blazor | Faturamento |
| Guias | `faturamento-tiss` | `LotesTiss` (Faturamento) | Blazor | Faturamento |
| Guias | `faturamento-glosas` | `GlosasERecursos` (Faturamento) | Blazor | Faturamento |
| Guias | `faturamento-nc` | `NaoConformidadesFaturamento` (Faturamento) | Blazor | Faturamento |
| Guias | `faturamento-faturados` | `GuiasFaturadas` (Faturamento) | Blazor | Faturamento |
| Convênios | `gestao-previsao-convenio` | `PrevisaoPorConvenioEFaixa` | Blazor | — |
| Convênios | `demonstrativos-convenio` | `Demonstrativos` | Blazor | — |
| Convênios | `precos-convenio` | `PrecosDoConvenio` | Blazor | — |
| Convênios | `prazos-convenio` | `PrazosPorConvenio` | Blazor | — |
| Convênios | `rentabilidade-convenio` | `RentabilidadePorConvenio` | Blazor | — |
| Convênios | `faturamento-relatorios` | `RelatoriosDeGuias` (Faturamento) | Blazor | Faturamento |
| Equipe e repasse | `equipe` | `ProfissionaisESalas` (Recepção) | Blazor | Recepção |
| Equipe e repasse | `gestao-apuracao` | `AtendimentosEApuracao` | Blazor | — |
| Equipe e repasse | `repasse-do-mes` | `RepasseDoMes` (a tela Repasse; a `Repasses` por guia saiu em 18/12/2026) | Blazor | Financeiro |
| Equipe e repasse | `repasse-medico` | chave antiga, oculta: abre a mesma `RepasseDoMes` (a `TabelaDeRepasse` saiu em 21/12/2026) | Blazor | Financeiro |
| Equipe e repasse | `folgas-ferias` | `FolgasEFerias` | Blazor | — |
| Convênios (nova Gestão, 21/12/2026) | `convenios-a-receber` | `ConveniosAReceber` | Blazor | — |
| Convênios (nova Gestão, 21/12/2026) | `precos-e-prazos` | `PrecosEPrazos` | Blazor | — |
| Equipe e repasse (nova Gestão, 21/12/2026) | `valores-do-repasse` | `ValoresDoRepasse` | Blazor | Financeiro |
| Equipe e repasse (nova Gestão, 21/12/2026) | `profissionais` | `ProfissionaisDaClinica` | Blazor | — |
| Estoque | `estoque-saldos` | `EstoqueSaldos` (Financeiro), a aba Estoque | Blazor | Financeiro |
| Estoque | `estoque-minimo` | chave antiga, oculta (atalho): `EstoqueAbaixoDoMinimo`, a aba Estoque no chip Abaixo do mínimo (21/12/2026) | Blazor | Financeiro |
| Estoque | `estoque-validades` | chave antiga, oculta (atalho): `EstoqueValidades`, a aba Estoque no chip Vence logo (21/12/2026) | Blazor | Financeiro |
| Estoque | `estoque-movimentos` | `EstoqueMovimentos` (Financeiro), a aba Movimentos | Blazor | Financeiro |
| Estoque | `estoque-inventario` | chave antiga, oculta (atalho): `EstoqueInventario`, a aba Movimentos no chip Inventário (21/12/2026) | Blazor | Financeiro |
| Estoque | `estoque-compras` | `EstoqueCompras` (Financeiro) | Blazor | Financeiro |
| Resultados | `resultado` | `ResultadoDoMes` (Financeiro) | Blazor | Financeiro |
| Resultados | `producao` | `Producao` (Financeiro) | Blazor | Financeiro |
| Resultados | `tendencias` | `TendenciasDeAtendimento` | Blazor | Financeiro, Faturamento |
| Resultados | `margem-por-sessao` | `MargemPorSessao` | Blazor | — |
| Resultados | `metas` | `MetasDaClinica` | Blazor | — |
| Resultados | `projecao-caixa` | `ProjecaoEFluxo` | Blazor | — |
| Administração | `configuracoes` | `ConfiguracoesDaClinica` | Blazor | — |
| Administração | `acessos` | `AcessosDaClinica` | Blazor | — |
| Administração | `faturamento-parametros` | `ConfiguracoesFaturamento` (Faturamento) | Blazor | Faturamento |
| Administração | `documentos-emitidos` | `DocumentosEmitidos` | Blazor | — |
| Administração | `auditoria` | `TrilhaDeAuditoria` | Blazor | — |
| Administração | `guarda-prontuario` | `GuardaDoProntuario` | Blazor | — |
| Relacionamento | `campanhas` | `CampanhasDaClinica` | Blazor | — |
| Relacionamento | `origens-pacientes` | `OrigensDosPacientes` | Blazor | — |
| Relacionamento | `comissao-recuperacao` | `ComissaoRecuperacao` | Blazor | — |
| Escondida | `importar-pacientes` | `ImportacaoDePacientes` | Blazor | — |
| Rodapé | `ajuda` | `AjudaESuporte` | Blazor | todos |

Telas que o Gerente alcança por outras portas (Recepção inteira, Financeiro inteiro, Clínico) também
são Blazor pelo `CriarTela` de cada módulo. Fora do mapa, a Recepção mantém o item "Documentos"
(`DocumentosDaRecepcao`), que é Blazor mas abre atos WPF (seção 3, item 2).

## 3. O que ainda é WPF e o Gerente alcança (atualizado na rodada 2)

| # | Onde (arquivo) | Quando aparece para o Gerente | Situação | Estimativa / motivo |
|---|---|---|---|---|
| 1 | (retirado na rodada 4) `Shell/Controls/Dialogo.cs`: `MessageBox` e `PromptWindow` | Pergunta sync (`IDialogoService`) feita de dentro de janela WPF ou no meio de evento do Blazor | Os atos de Documento (Cancelar, Tirar do ar) SAÍRAM daqui na rodada 2. Restam os usos WPF que ainda pedem sync | Trocar o contrato síncrono dos ViewModels restantes; a caixa nativa fica para o caso de dentro de janela WPF modal (comentário da classe) |
| 2 | `Desktop.Blazor/DocumentosNoAplicativoWpf.cs` + `Shell/Componentes/AcoesDoDocumento.cs` | Recepção → Documentos | Cancelar e Tirar do ar: a PERGUNTA é da tela (`Dialogos` assíncrono, motivo obrigatório; desistir = null = nada grava). Segunda via e Renovar link seguem na ponte | Segunda via por PDF no navegador: pendente |
| 2a | `AcoesDoDocumento.AssinarAsync` (SafeID) | Mesmo caminho do item 2 | **Área congelada** (`docs/safeid-congelado.md`). Não tocado | Só com autorização expressa do dono |
| 3 | `Shell/Shell/SuiteApp.cs` (caixas de partida e de erro) | Falha do banco (tentar de novo / informar conexão / sair), conexão gravada que não pôde ser lida, erro não tratado | Os três diálogos da partida VIRARAM `FalhaDeInicio` (Razor, `Moldura/`), num navegador próprio aberto por `JanelaDoApp.PerguntarFalhaDeInicioAsync`, como a configuração do banco. O erro não tratado vai para o snackbar (sino) quando o host já existe | Caixa nativa mantida APENAS para erro não tratado ANTES de o host existir: não há navegador de telas nesse instante, e o `ShowDialog` nativo é a única forma de avisar. O erro de criar o próprio navegador (WebView2 ausente) não tem caixa a trocar: já falha antes, no runtime |
| 4 | `Modulo.Faturamento/Alertas/AvisoPendenciasWindow.xaml`, `RodadaPendenciasWindow.xaml` | Só o app do Faturamento (`src/Clinica.Desktop/App.xaml.cs`) abre essas janelas; o Gerente não as chama | Intocado | É o faturamento, em produção (regra do CLAUDE.md). Decisão do dono |
| 5 | Diálogos nativos do Windows: `OpenFileDialog`, `SaveFileDialog`, `FolderBrowserDialog` (`Shell/Componentes/ImpressaoPdf.cs`, `Desktop.Blazor/TelaBlazor.cs`, `Modulo.Faturamento/Configuracao/CapaImpressao.cs`) | Escolher arquivo, salvar PDF, escolher pasta | Intocado: são caixas do sistema operacional, não XAML | Decisão do dono se "sem WPF" inclui a caixa do Windows |
| 6 | `Shell/Styles/*.xaml` e `Modulo.Faturamento/Styles/*.xaml` (dicionários de recurso) | Não aparecem; são carregados pelos `App.xaml` | Intocado | Usados por telas WPF que ainda existem nos outros apps |
| 7 | `Shell/Controls/SnackbarPopup.cs` (`Popup`) | Não aparecia | REMOVIDO na rodada 2 (nada o instanciava). O registro `docs/evidencias/prescricoes-2026-10-09/jev.json` ganhou a nota de remoção e manteve o hash revisado | Feito |
| 8 | `Shell/Controls/PromptWindow.xaml` | Só pelo item 1 | Intocado | Sai com o item 1 |

## 4. Mudanças

Rodada 1:
- Removidos `Shell/Controls/EditorTextoClinico.cs` e `Shell/Controls/BuscaMedicamento.cs` (sem referência).
- Este documento.

Rodada 2:
- Cancelar e Tirar do ar de Documentos: a pergunta é da tela (`Dialogos`, em HTML), feita antes da
  ponte. `IDocumentosDaRecepcao.ExecutarAsync` ganhou `motivo` (opcional). A ponte WPF só executa;
  a ponte da Gestão web usa o motivo recebido e, sem ele, pergunta como antes. A permissão é
  conferida ANTES da pergunta (`Exigir` na tela), e a frase do cancelamento e a do tirar do ar
  moram na Application (`EmissaoDeDocumentoNaTela`).
- Partida: `EstadoDaJanela.Falha` + `FalhaDeInicio.razor` (Razor) + `JanelaDoApp.PerguntarFalhaDeInicioAsync`.
  Os três diálogos da partida e a caixa de "conexão não lida" saíram do `SuiteApp`.
- Erro não tratado: snackbar quando o host existe; caixa nativa só antes dele.
- `SnackbarPopup.cs` removido (nada o instanciava); `jev.json` guarda o hash revisado e a nota.

## 5. UX · DX · CX

**UX (quem usa o Gerente).** Hoje a direção quase não vê WPF: as telas, a barra, a moldura e as
abas são todas Blazor. O que ainda aparece é a caixa de pergunta nativa (item 1) quando alguém
cancela um documento ou tira um link do ar — ela tem outra cara e outro botão de "Sim" e "Não".
Os diálogos de Windows (item 5) são esperados por quem salva um PDF. A correção de maior efeito
para a direção é o item 2: a ação de cancelar documento deixaria de sair da janela WPF.

**DX (quem mantém).** A regra para tela nova já é Blazor (`docs/telas-blazor.md`). O que sobra é
dívida conhecida e isolada: `DialogoService` (um lugar), `DocumentosNoAplicativoWpf` (uma ponte) e
`SuiteApp` (partida). Os dois UserControls removidos eram código morto que confundia a busca.
Não se criou nenhuma tela nova, então não há semente de prévia nem foto para gerar.

**CX (a clínica).** Quem atende e quem dirige a clínica não encontra mais tela de WPF no menu do
Gerente. O custo que ainda existe está nos atos de documento e nas caixas de partida e de erro,
e eles pedem decisão (itens 2a, 4 e 5) antes de qualquer mudança. Nenhum risco novo em produção:
esta rodada remove código sem uso e não altera o faturamento nem a assinatura.

## 6. Pendências com a estimativa (rodada 2)

1. Item 2: Segunda via e Renovar link no navegador (Cancelar e Tirar do ar já são da tela).
2. Item 1: tirar o `IDialogoService` síncrono das telas Blazor restantes (depende do item 2).
3. Item 3: página Razor para erro de partida (≈ 1 dia, com teste de partida sem banco).
4. Item 4 e 2a: decisão do dono (faturamento e SafeID ficam fora desta frente sem autorização).
5. Item 5: decisão do dono sobre a caixa de arquivo do Windows.

## 7. Rodada 3: usos síncronos do IDialogoService e Documentos

**Usos síncronos de `IDialogoService` (levantamento completo, `src/`, `tests/`, `tools/`):**

| Uso | Situação |
|---|---|
| `Componentes/AcoesDoDocumento.cs` (Cancelar, Tirar do ar) | Convertido na rodada 2: a tela pergunta pelo `Dialogos` assíncrono |
| `Componentes/ArquivosDaFicha.cs` (`CancelarAsync` com `PerguntarTexto`) | Helper WPF SEM nenhum chamador. Removido na rodada 3. As três portas de anexo (Blazor) já conferem e registram por conta própria (`ArquivoDaFichaForm`, `SecaoExamesEAnexos`, `PainelDeEnfermagem`) |
| `Shell/MolduraDaSuite.cs` (guarda o `DialogoService` para ligar a moldura) | Só liga e desliga; nenhuma pergunta sai por ele |

Resultado: **nenhum chamador de pergunta síncrona sobrou no Gerente**. O que resta é a infraestrutura
(`IDialogoService`, `DialogoService`, `PromptWindow`, `MessageBox`) sem uso. Retirá-la exige tocar os
fakes de `tools/ValidarLayoutWindows` (`DialogoTeste`, `TrocasBlazor.cs`), `tools/verificar-editor-clinico`,
`tools/Clinica.Verificacao.Desktop` e a checagem do `verificar-suite.py` que confere o `PromptWindow` (linha ~3394).
Fica como próxima etapa, com a estimativa de meio dia.

**Segunda via e Renovar link de Documentos:**

- *Renovar link* não tem pergunta nenhuma: a ponte só republica e avisa pelo snackbar (Blazor). Nada a mudar.
- *Segunda via* tem uma única caixa: o "Salvar como" do Windows (item 5 da seção 3). A tela Blazor já
  abre a mesma caixa, pelo `IHostDaTela.SalvarEAbrirAsync`, na reimpressão financeira. Não foi movida
  nesta rodada, porque o mesmo `DocumentosDaRecepcao` é usado pela Gestão web, cujo `SegundaVia` hoje
  abre uma PRÉVIA (`AbrirPreviaAsync`): trocar para salvar mudaria o gesto da gestão. A decisão é do dono:
  (a) manter o "Salvar como" do Windows, ou (b) prévia/abrir no app e na web, como a emissão já faz.
- `AssinarAsync` e o SafeID: intocados.

## 8. Rodada 4: infraestrutura de diálogo WPF retirada

Levantamento (`src/`, `tests/`, `tools/`): depois da rodada 3 nenhum app da suíte tinha chamador
de `IDialogoService`. Retirado:

- `Shell/Controls/Dialogo.cs` (`IDialogoService`, `DialogoService`, `MessageBox` de Sim/Não e de aviso) e
  `Shell/Controls/PromptWindow.xaml(.cs)`.
- O registro em `ShellBootstrap` e a ligação em `MolduraDaSuite` (`Ligar` perde o parâmetro `Dialogos`:
  a moldura só entrega as notificações; as perguntas são do `Dialogos` Blazor, que as telas pedem direto).
- Fakes de `tools/ValidarLayoutWindows` (`DialogoTeste`, em `Program.cs` e `TrocasBlazor.cs`),
  `tools/verificar-editor-clinico` e o registro em `tools/Clinica.Verificacao.Desktop`. Esses três
  projetos são Windows-only e não compilam no Linux: a mudança ali é só remoção de registro e classe.

**Checagem 39 (`tools/verificar-suite.py`)**: a varredura só olhava `PerguntarTexto(` (síncrono), e
o perigo da regra é o mesmo no `Dialogos` Blazor. A varredura passou a casar `PerguntarTexto(Async)?`,
a checagem 39 continua valendo (e o autoteste dela continua), e nenhum chamador atual quebrou.

**Ainda MessageBox na suíte (decisão registrada):**

- `Shell/Shell/SuiteApp.cs`: erro não tratado ANTES de o host existir. Não há navegador de telas nesse
  instante; a caixa nativa é a única forma de avisar. Depois do host, vai ao snackbar.
- `Modulo.Faturamento/Alertas/RodadaPendenciasFluxo.cs` e `RodadaPendenciasWindow.xaml.cs`: são do
  faturamento e só o app do Faturamento abre (`src/Clinica.Desktop`). Fora desta frente, por regra.

**Fora de escopo, sem mudança:** `Clinica.Desktop` (faturamento) e Assinatura/SafeID.

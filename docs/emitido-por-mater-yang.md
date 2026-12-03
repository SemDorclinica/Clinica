# "Emitido por: SemDor | Mater Yang" (dez/2026)

**Pedido da cliente:** receitas, atestados e documentos às vezes saem em nome da **Mater Yang**,
o setor de gestante, acupuntura e fertilidade da própria SemDor. A folha de emissão ganhou o seletor
"Emitido por", e o papel sai com a logo escolhida.

**A regra é estreita de propósito: só a LOGO muda.** O prestador (nome, CNPJ, endereço), o rodapé,
as cores, o fluxo, quem assina, a assinatura (SafeID/A1), o QR, a publicação do PDF e o
Salvar/WhatsApp são os mesmos. Nenhum arquivo de `Assinatura/`, `SafeID/` ou
`PublicacaoDocumentoService` foi tocado.

## O que entra

| Peça | O que faz |
|---|---|
| `EmissorDocumento` (+ `EmissorDocumentoInfo`) | `SemDor`, `MaterYang` e o sentinela `Desconhecido` da leitura tolerante |
| `DocumentoClinico.EmitidoPor` | coluna **aditiva e anulável** (`varchar(20)`); nulo = SemDor |
| Migration `EmitidoPorNoDocumento` | uma coluna nova em `DocumentosClinicos`, nada mais |
| `MarcaSemDor.LogoDe` e a geometria (`AlturaDaFaixa`, `AlturaMaterYang`, `SubidaMaterYang`) | a logo e onde ela entra no cabeçalho |
| `Recursos/Marca/logo-mater-yang.png` | a versão FORTE pedida pelo dono (contorno engrossado, rosa #CE2C74, verde-água #0C707A, fundo transparente, 1111×900) |
| `DocumentosClinicosPdfService` | receita, atestado, laudo, declaração, pedido de exame |
| `ReceituarioControleEspecialPdf` | o receituário: a logo cabe na MESMA caixa do modelo ITI |
| `RascunhoDeDocumento.EmitidoPor` | o seletor da folha (`DocumentoForm`), que é a mesma nas quatro portas e no portal |
| `UltimoEmissorDoProfissionalAsync` | o padrão lembra a última escolha de quem emite |

**Fica SemDor:** relatórios internos, guia TISS, repasse, financeiro, a prescrição interna de infusão
(não é entregue ao paciente) e as portas que não perguntam — o tablet, o chat, os montados do
prontuário (relatório de evolução, anamnese) e os termos. Todos gravam nulo, que é SemDor.

## Onde a logo entra (A4, em pt)

O papel da Mater Yang é **idêntico** ao da SemDor e só a logo muda (decisão do dono, com a
referência em `Shared/Clinica/mater-yang/mockup-final/`):

- a logo da SemDor ocupa x 42,5–172,5 e y 42,5–82,9 (130 de largura);
- a da Mater Yang fica em x 42,5, com **72 de altura** (≈88,9 de largura, pela proporção) e a
  **base em y 88**; o topo sobe para a margem de cima (y 16);
- a FAIXA reservada no cabeçalho é a mesma da SemDor, então **nenhum outro elemento se mexe**.
  O teste compara o conteúdo das duas folhas operador a operador (texto, posições, fios, fundos,
  QR) tirando só o bloco que desenha a logo — e reprova quando qualquer coisa se desloca.

As versões anteriores (o PNG original recortado em 80×65, que "nem aparecia", e a de 45 mm que
empurrava o cabeçalho) foram descartadas. No receituário de controle especial a caixa da logo é a
do modelo ITI (144×46) e não muda: a Mater Yang cabe nela pela proporção.

## Gravada no documento

A escolha vai para `EmitidoPor` no ato da emissão (`DocumentoClinicoService.Copiar`, a mesma cópia
da emissão e da prévia). A reimpressão de documento sem assinatura regenera com a logo gravada; a do
assinado devolve os bytes guardados, que já têm a logo. A nova versão do laudo herda a logo do que
ela substitui (e a pessoa pode trocar).

## 🧑‍💻 UX

- Um seletor de duas opções ("Emitido por · SemDor | Mater Yang") na linha do "Emitindo como", no
  topo da folha. SemDor vem marcada; depois, a última escolha de quem emite.
- Nenhum passo a mais para quem emite SemDor; um clique para a Mater Yang.
- Em 390 px o seletor vai para a linha de baixo, inteiro, sem empurrar o botão principal.
- O marcado usa a ação da casa (`--wa-acao`), não o acento azul-marinho.

## 🛠️ DX

- A regra mora na Application e no domínio: `EmissorDocumentoInfo` (rótulo, o que se grava),
  `MarcaSemDor.LogoDe` (a logo) e `RascunhoDeDocumento` (padrão, lembrança, nova versão).
- Testes: `EmitidoPorMaterYangTests` (16). Provam a logo certa em cada papel, que o RESTO do papel
  é igual (mesmas páginas, o mesmo texto na mesma ordem, as mesmas imagens além da logo), a
  assinatura conferida e íntegra, a reimpressão com os mesmos bytes, a prévia e a lembrança.
  `TraducaoNoNpgsqlTests` cobre a consulta nova.
- Enum gravado como texto com `ConversorEnumTolerante`: uma marca nova gravada por um app mais
  novo não derruba a leitura dos outros.

## 🤝 CX

- **Migration aditiva.** A publicação pede os apps antes do portal: um app antigo emite sem a
  escolha (SemDor) e reimprime um documento Mater Yang não assinado com a logo da SemDor.
- O papel continua sendo da SemDor (mesmo CNPJ e endereço) com a marca do setor: nada muda na
  validade, na assinatura nem no QR.
- O nome do prestador ("Clínica SemDor", do cadastro) continua impresso logo abaixo da logo da
  Mater Yang, como no mockup do dono: o papel é idêntico ao da SemDor e só a logo muda.

## Exemplos (dados fictícios)

`Shared/Clinica/mater-yang/exemplos/` (PDFs das duas versões de cada papel) e
`Shared/Clinica/mater-yang/fotos-qa/` (o formulário em 1366 e 390, e o topo de cada PDF).

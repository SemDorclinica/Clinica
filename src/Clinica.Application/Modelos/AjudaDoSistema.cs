using Clinica.Domain.Entities;

namespace Clinica.Application.Modelos;

/// <summary>Uma pergunta da Ajuda: o texto e se ela já vem aberta.</summary>
public sealed record PerguntaDaAjuda(string Pergunta, string Resposta, bool Aberta = false);

/// <summary>
/// O conteúdo da tela Ajuda e suporte (homologação R2, dez/2026 — R1-D10, R6-D2, R6-D3).
///
/// A tela mostrava a TODOS as mesmas perguntas: a recepção lia sobre baixa de guia, glosa e
/// planilha de Excel, que não são do posto dela, e o "Quando algo der errado" mandava procurar
/// um arquivo erros-ano-mês.txt numa pasta do computador — que não existe para quem usa a gestão
/// no navegador. Regras:
/// - Cada pergunta só aparece para quem tem a permissão do assunto (o mesmo bit que libera a tela
///   de que ela fala). Sem a permissão, a resposta seria sobre um botão que a pessoa não vê.
/// - Toda resposta cita o caminho do botão COMO ESTÁ NA TELA (o "Fechar agenda…" que não existia
///   com esse nome foi o R6-D2).
/// - No navegador, "quando algo der errado" é anotar a hora e mandar a foto da tela; o arquivo de
///   registro só é citado no aplicativo do computador, onde ele existe.
/// </summary>
public static class AjudaDoSistema
{
    public const string PerguntaFecharAgenda = "Como fechar a agenda para férias ou feriado?";
    public const string PerguntaPagamentoDoConvenio = "Como registro o pagamento de um convênio?";

    public static IReadOnlyList<PerguntaDaAjuda> Perguntas(Permissao efetivas)
    {
        bool Tem(Permissao p) => (efetivas & p) == p;
        bool TemAlgum(Permissao p) => (efetivas & p) != 0;
        var lista = new List<PerguntaDaAjuda>
        {
            new("Por que um número aparece como “—” em vez de zero?",
                "O traço quer dizer “não medido”: o número não pôde ser calculado naquele período — um dia sem horário concluído não tem taxa de falta, por exemplo. Zero e “não medido” são coisas diferentes, e o sistema nunca troca um pelo outro. Se o traço vier com “não foi possível conferir”, foi a leitura que falhou: use Atualizar.",
                Aberta: true),
            new("Não encontro um item de menu que deveria existir",
                "O menu só mostra o que o seu acesso alcança: a tela que exige uma permissão que o seu usuário não tem não aparece, e o endereço dela também não abre (aparece o aviso “Esta tela não é do seu perfil”). Quem libera é a direção da clínica, na tela de Acessos — uma permissão pode ser dada a uma pessoa só, sem mudar a dos colegas. Para achar uma tela, use também a busca do topo (Ctrl K; no aplicativo, Ctrl+F também abre)."),
        };
        if (Tem(Permissao.EditarAgenda))
            lista.Add(new(PerguntaFecharAgenda,
                "Em Agenda › Grade, clique em “Mais ações” e escolha “Fechar a agenda (férias, feriado, folga)…” — o mesmo item está em Agenda › Visão geral › “Mais ações”. Sem profissional escolhido, fecha a clínica inteira (feriado); escolhendo um profissional, só a agenda dele (férias, folga). Fechar não desmarca ninguém: quem já estava marcado no período aparece numa lista para a recepção remarcar, e a agenda passa a avisar quem tentar marcar ali."));
        if (Tem(Permissao.VerAgenda | Permissao.EditarAgenda | Permissao.VerFichaPaciente))
            lista.Add(new("Onde vejo os pedidos da enfermagem?",
                "O pedido que a enfermagem envia aparece no Início, no quadro “O que resolver no balcão” (clique nele para abrir), e na tela Relacionamento › Pedidos da enfermagem, onde ele é tratado. No aplicativo instalado, ele também chega ao sino do topo."));
        // Homologação 21/12/2026 (2ª rodada): as duas perguntas falavam de "dar baixa na guia" e de "Controle de
        // glosas" — o caminho de quando havia faturista. A clínica não baixa guia (decisão de 18/12/2026): o pagamento do
        // convênio se registra pelo MÊS em Demonstrativos, e o que veio a menos aparece ali. Só para quem vê aquela tela.
        if (Tem(Permissao.VerFinanceiro))
        {
            lista.Add(new(PerguntaPagamentoDoConvenio,
                "Em Gestão › Convênios › Demonstrativos, escolha o mês e clique em “Registrar pagamento” (ou em “Registrar”, na linha do convênio). Informe o convênio, o valor que entrou, a data do crédito e, se quiser, a referência — o número do demonstrativo ou do depósito. Não há guia para dar entrada: o pagamento vale para o mês, e a tela o compara com o que os atendimentos de convênio daquele mês valiam pela tabela de preço."));
            lista.Add(new("O convênio pagou menos (glosa). Onde eu vejo?",
                "Na mesma tela, Demonstrativos: cada convênio tem o Previsto (os atendimentos do mês pela tabela), o Recebido e a Diferença. Quando o pagamento fica abaixo do previsto, a situação do convênio passa a “Abaixo do previsto” e o quadro do alto soma a diferença do mês. A setinha no fim da linha abre os pagamentos registrados e os atendimentos, um a um, com o valor pela tabela — é ali que se acha o que veio a menos (a glosa). “Sem preço para comparar” quer dizer que falta o preço do procedimento em Convênios › Preços e prazos."));
        }
        if (TemAlgum(Permissao.VerFinanceiro | Permissao.VerFaturamento | Permissao.VerIndicadores))
            lista.Add(new("Como exportar dados para o Excel?",
                "As telas com o botão “Exportar” geram planilha CSV pronta para o Excel em português — ela abre com as colunas separadas e a acentuação certa. Número sem base de cálculo sai como “—” na planilha, igual à tela."));
        lista.Add(new("O sistema recusou uma ação. Onde vejo o porquê?",
            "A recusa aparece escrita perto do botão que a causou, e sempre diz o motivo — botão apagado também está dizendo que falta algo (permissão, paciente escolhido, campo obrigatório). Passe o mouse sobre ele para ler o motivo."));
        return lista;
    }

    /// <summary>Os parágrafos de "Quando algo der errado": no navegador não há pasta de registros para procurar.</summary>
    public static IReadOnlyList<string> QuandoDerErrado(bool noNavegador)
    {
        const string falha = "Falha nunca aparece como sucesso: quando uma leitura não pôde ser feita, a tela mostra “não foi possível conferir” em vez de zeros. Se aparecer esse aviso, use Atualizar; se continuar, é problema de conexão ou defeito — nunca “não há nada”.";
        return noNavegador
            ? [falha, "Para relatar um problema: anote a hora em que aconteceu e o que estava fazendo, tire uma foto da tela (print) com a mensagem que apareceu e mande para a direção da clínica. A hora é o que permite achar o registro do erro no servidor."]
            : [falha, "Para relatar um problema técnico: anote a hora em que aconteceu e o que estava sendo feito, e tire uma foto da tela. O aplicativo do computador guarda um registro técnico em arquivos mensais (erros-ano-mês.txt) na pasta “logs”, ao lado de onde ele está instalado — e, quando não pode gravar ali, em ClinicaSemDor\\logs dentro da pasta do usuário (AppData). É esse arquivo que diz a causa exata."];
    }
}

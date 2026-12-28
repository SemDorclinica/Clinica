namespace Clinica.Application.Modelos;

/// <summary>
/// O que a JANELA DO HORÁRIO afirma na troca entre convênio e particular de uma sessão já
/// atendida (nov/2026). Os textos moram aqui, com teste, porque são eles que dizem à
/// recepção o que acontece com a COBRANÇA antes do clique. Sem guia desde dez/2026.
/// </summary>
public static class HorarioDaAgendaNaTela
{
    public static string RotuloDaTroca(bool jaEhParticular)
        => jaEhParticular ? "Foi pelo convênio…" : "Foi particular…";

    public static string DicaDaTroca(bool jaEhParticular)
        => jaEhParticular
            ? "Desfaz a marca de particular: o atendimento volta a ser registrado para o convênio"
            : "A sessão foi particular: o convênio não é cobrado e a cobrança fica para o caixa";

    public static string TituloDaTroca(bool paraParticular)
        => paraParticular ? "Este atendimento foi particular?" : "Este atendimento foi pelo convênio?";

    public static string PerguntaDaTroca(string paciente, bool paraParticular)
        => paraParticular
            ? $"O atendimento de {paciente} passa a ser PARTICULAR: o convênio não é mais cobrado "
              + "(nada é apagado) e a sessão entra na conciliação dos particulares, para ser "
              + "cobrada no caixa. O convênio da ficha não muda. Se o Faturamento já tratou o atendimento, a troca é recusada."
            : $"O atendimento de {paciente} volta a ser pelo CONVÊNIO da ficha: ele é registrado de "
              + "novo para a data da sessão. O que já foi recebido no caixa não é desfeito: confira.";

    public static string TrocaFeita(bool paraParticular)
        => paraParticular
            ? "Atendimento marcado como particular."
            : "Atendimento devolvido ao convênio.";
}

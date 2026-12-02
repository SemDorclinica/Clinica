using Velopack;

namespace Clinica.Financeiro;

/// <summary>
/// Ponto de entrada. O Velopack precisa rodar seus hooks (instalação/atualização)
/// antes de qualquer UI subir — por isso o Main é customizado, como no faturamento.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Sem a instalação automática do Velopack na partida: ela aplica, a CADA abertura, o
        // pacote já baixado e reinicia o app — inclusive um que já falhou (o laço de out/2026).
        // Quem instala é o AtualizadorSuite, só ao fechar e com a trava (TravaDeAtualizacao).
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
